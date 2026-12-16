using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ZS2Forge.Bridge
{
    // ================================================================
    // BridgeHost = 工具进程里的那个"游戏通信服务器"
    // 以前用的 Kestrel + ASP.NET Core，为了一个 WebSocket 端点拖进来
    // 56 个程序集、依赖注入、配置、日志全套，不值。
    // 现在换成 HttpListener（走 Windows 的 HTTP.sys）+ AcceptWebSocketAsync，
    // 对外行为一模一样：/bridge/{key} 升级成 WebSocket，/status 和 /cmd 照旧。
    // ================================================================
    public sealed class BridgeHost : IAsyncDisposable
    {
        private HttpListener? _listener;
        private CancellationTokenSource? _loopCts;
        private Task? _loopTask;

        // 当前连上来的那一个游戏桥（同一时间只会有一个游戏进程连进来）
        private WebSocket? _game;

        // 等回包的人的登记表：键是命令 id，值是那个人在等的 future
        private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pending = new();

        // WebSocket 不允许两个线程同时 SendAsync，用它把发送串起来
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        // 命令序号，用来生成唯一 id（c1、c2、c3...）
        private int _seq;

        // ---- 对外配置 ----
        public int Port { get; init; } = 47412;

        // 界面层订阅它，把日志显示到窗口
        public event Action<string>? OnLog;

        public bool Connected => _game is { State: WebSocketState.Open };

        private void Log(string s) => OnLog?.Invoke(s);

        // ============================================================
        // 启动服务器
        // ============================================================
        public Task StartAsync()
        {
            var prefix = $"http://127.0.0.1:{Port}/";

            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);

            try
            {
                listener.Start();
            }
            catch (HttpListenerException ex)
            {
                // 端口被别的程序占了，或者 URL 没注册权限（错误码 5）
                throw new Exception(
                    $"HTTP 监听失败（{prefix}，错误码 {ex.ErrorCode}）：{ex.Message}\r\n" +
                    $"如果是权限问题，用管理员命令行执行一次：\r\n" +
                    $"netsh http add urlacl url={prefix} user=Everyone", ex);
            }

            _listener = listener;
            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => AcceptLoopAsync(listener, _loopCts.Token));

            Log($"[host] 已监听 {prefix}");
            return Task.CompletedTask;
        }

        // ============================================================
        // 收请求的循环：每来一个就丢到线程池，自己接着等下一个
        // ============================================================
        private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch (HttpListenerException)
                {
                    break;   // 监听被 Stop / Close 掉了，正常退出
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    Log("[!] 接受请求失败: " + ex.Message);
                    continue;
                }

                _ = Task.Run(() => HandleRequestAsync(ctx));
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx)
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            try
            {
                if (path.StartsWith("/bridge/", StringComparison.OrdinalIgnoreCase))
                {
                    await OnSocketAsync(ctx);
                    return;
                }

                if (path == "/status")
                {
                    await WriteAsync(ctx, 200, "application/json; charset=utf-8",
                        "{\"connected\":" + (Connected ? "true" : "false") + ",\"port\":" + Port + "}");
                    return;
                }

                if (path == "/cmd")
                {
                    var type = ctx.Request.QueryString["type"] ?? "";
                    var args = ctx.Request.QueryString["args"] ?? "{}";
                    await WriteAsync(ctx, 200, "text/plain; charset=utf-8",
                        await SendCommandAsync(type, args));
                    return;
                }

                await WriteAsync(ctx, 404, "text/plain; charset=utf-8", "not found");
            }
            catch (Exception ex)
            {
                Log("[!] 请求处理失败: " + ex.Message);
                try { ctx.Response.Abort(); } catch { }
            }
        }

        private static async Task WriteAsync(HttpListenerContext ctx, int code, string contentType, string body)
        {
            var res = ctx.Response;
            var bytes = Encoding.UTF8.GetBytes(body);
            res.StatusCode = code;
            res.ContentType = contentType;
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
            res.OutputStream.Close();
        }

        // ============================================================
        // 桥连进来时执行（相当于 WebSocket 的 onOpen + onMessage 循环）
        // ============================================================
        private async Task OnSocketAsync(HttpListenerContext ctx)
        {
            // 不是 WebSocket 握手（比如有人用浏览器直接访问）就回 400
            if (!ctx.Request.IsWebSocketRequest)
            {
                await WriteAsync(ctx, 400, "text/plain; charset=utf-8", "不是 WebSocket 握手");
                return;
            }

            WebSocket ws;
            try
            {
                // 不指定子协议，30 秒由服务端发一次 ping（浏览器的 WebSocket 会自动回 pong）
                var wsc = await ctx.AcceptWebSocketAsync(null, TimeSpan.FromSeconds(30));
                ws = wsc.WebSocket;
            }
            catch (Exception ex)
            {
                Log("[!] 升级 WebSocket 失败: " + ex.Message);
                return;
            }

            // 新连接顶掉旧连接：页面重载会重连，旧的那条可能还没死
            var previous = Interlocked.Exchange(ref _game, ws);
            if (previous is { State: WebSocketState.Open })
            {
                Log("[!] 替换掉旧连接");
                try { await previous.CloseAsync(WebSocketCloseStatus.NormalClosure, "replaced", default); } catch { }
            }
            Log("[+] 桥已连接");

            // 复用缓冲区，别每条消息都 new
            var buffer = new byte[128 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var text = await ReceiveTextAsync(ws, buffer);
                    // null 表示对端发了 Close 帧
                    if (text is null) break;
                    HandleMessage(text);
                }
            }
            catch (Exception ex)
            {
                Log("[!] 接收异常: " + ex.Message);
            }
            finally
            {
                if (_game == ws) _game = null;
                try { ws.Dispose(); } catch { }
                Log("[-] 桥已断开");
            }
        }

        // ============================================================
        // 收一条完整文本消息
        // 一条消息可能被拆成多个帧，要攒到 EndOfMessage
        // ============================================================
        private static async Task<string?> ReceiveTextAsync(WebSocket ws, byte[] buffer)
        {
            using var ms = new MemoryStream();
            while (true)
            {
                var seg = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), default);

                if (seg.MessageType == WebSocketMessageType.Close) return null;

                ms.Write(buffer, 0, seg.Count);

                if (seg.EndOfMessage) break;

                if (ms.Length > 8 * 1024 * 1024) throw new InvalidOperationException("帧过大");
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        // ============================================================
        // 处理桥发来的一帧 JSON
        // ============================================================
        private void HandleMessage(string text)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); } catch { return; }

            using (doc)
            {
                var root = doc.RootElement;

                if (!root.TryGetProperty("t", out var tEl)) return;

                switch (tEl.GetString())
                {
                    case "hello":
                        Log("[+] 握手: " + text);
                        break;
                    case "ping":
                        // 协议心跳，回 pong
                        _ = SendRawAsync("{\"t\":\"pong\"}");
                        break;
                    case "result":
                        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                        var ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();

                        string body;
                        if (ok)
                        {
                            body = "[ok] " + (root.TryGetProperty("payload", out var p) ? p.GetRawText() : "null");
                        }
                        else
                        {
                            body = "[fail] " + (root.TryGetProperty("error", out var e) ? e.GetRawText() : "?");
                            if (root.TryGetProperty("detail", out var d)) body += " / " + d.GetRawText();
                        }

                        // 找到在等这条命令的人，把结果塞给他
                        if (_pending.TryRemove(id, out var tcs)) tcs.TrySetResult(body);
                        break;
                }
            }
        }

        // ============================================================
        // 发一条命令给游戏，然后等它的回包
        // ============================================================
        public async Task<string> SendCommandAsync(string type, string argsJson, bool quiet = false)
        {
            if (_game is not { State: WebSocketState.Open }) return "(桥未连接)";

            // args 必须是合法 JSON：整帧是拼字符串拼出来的，args 坏掉 → 整帧 parse 失败
            if (string.IsNullOrWhiteSpace(argsJson)) argsJson = "{}";
            try
            {
                using var _ = JsonDocument.Parse(argsJson);
            }
            catch { return "(args 不是合法 JSON：" + argsJson + ")"; }

            var id = "c" + Interlocked.Increment(ref _seq);

            // 先建一个"空的 future"登记到表里，等回包到了再 SetResult
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;

            await SendRawAsync($"{{\"t\":\"cmd\",\"id\":\"{id}\",\"type\":\"{type}\",\"args\":{argsJson}}}");

            // 15 秒等不到就放弃
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var body = await tcs.Task.WaitAsync(cts.Token);
                if (!quiet) Log($"[<-] {id} {body}");
                return body;
            }
            catch (OperationCanceledException)
            {
                _pending.TryRemove(id, out _);
                return "(超时 15s)";
            }
        }

        // ============================================================
        // 底层发送：所有 WebSocket 写入都从这里过，用信号量串行化
        // ============================================================
        private async Task SendRawAsync(string text)
        {
            var ws = _game;
            if (ws is null || ws.State != WebSocketState.Open) return;

            var bytes = Encoding.UTF8.GetBytes(text);

            await _sendLock.WaitAsync();
            try
            {
                await ws.SendAsync(new ArraySegment<byte>(bytes),
                    WebSocketMessageType.Text,   // 文本帧
                    true,                        // 这条消息到此结束
                    default);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        // ============================================================
        // 程序退出时清理
        // ============================================================
        public async ValueTask DisposeAsync()
        {
            try
            {
                var ws = _game;
                if (ws is { State: WebSocketState.Open })
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "app exit", default);
            }
            catch { }

            try { _loopCts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
            _listener = null;

            if (_loopTask is not null)
            {
                try { await Task.WhenAny(_loopTask, Task.Delay(2000)); } catch { }
            }
        }
    }
}
