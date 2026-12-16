using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZS2Forge.Pages
{
    public partial class SavePanel : UserControl
    {
        /// <summary>MainWindow 构造时把自己的 AppendLog / Tip 塞进来。</summary>
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        /// <summary>确认弹窗，由 MainWindow 提供（工具风格的自绘弹窗），返回 true 表示确定。</summary>
        public Func<string, string, Task<bool>>? Confirm { get; set; }

        private bool _loaded;
        private bool _busy;

        public SavePanel()
        {
            InitializeComponent();
        }

        private void SavePanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadSlotsAsync();
        }

        /// <summary>
        /// 桥连上后由 MainWindow 的定时轮询调一次。
        /// 启动时桥往往还没连，那时加载会空手而归，靠这个补上。
        /// </summary>
        public void OnConnected()
        {
            if (!_loaded) _ = LoadSlotsAsync();
        }

        private async Task LoadSlotsAsync()
        {
            if (_busy || !App.Host.Connected) return;

            try
            {
                var p = await CallAsync("save.slots", "{}");
                if (!p.TryGetProperty("slots", out var arr)) return;

                // 记住当前选中的槽，刷新后还选它
                var keepId = SlotBox.SelectedItem is SaveSlot cur ? cur.Id : 1;

                var list = new List<SaveSlot>();
                foreach (var el in arr.EnumerateArray())
                {
                    list.Add(new SaveSlot
                    {
                        Id = el.GetProperty("id").GetInt32(),
                        Exists = el.TryGetProperty("exists", out var ex) && ex.GetBoolean(),
                        Playtime = el.TryGetProperty("playtime", out var pt) ? pt.GetString() ?? "" : "",
                        Time = el.TryGetProperty("time", out var tm) ? tm.GetInt64() : 0
                    });
                }

                SlotBox.ItemsSource = list;
                SlotBox.SelectedItem = list.Find(s => s.Id == keepId)
                    ?? (list.Count > 0 ? list[0] : null);

                _loaded = true;
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 取槽位失败：" + ex.Message);
            }
        }

        private SaveSlot? Selected => SlotBox.SelectedItem as SaveSlot;

        private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

        private async void Load_Click(object sender, RoutedEventArgs e) => await LoadAsync();

        private async Task SaveAsync()
        {
            var slot = Selected;
            if (slot is null) { Tip?.Invoke("先选一个槽", Tone.Warn); return; }

            // 覆盖已有档要问一声
            if (slot.Exists)
            {
                var ok = await AskAsync("覆盖确认",
                    $"槽 {slot.Id} 已经有存档：\n{slot.Display}\n\n覆盖它吗？");
                if (!ok) return;
            }

            if (_busy) return;
            _busy = true;
            try
            {
                await CallAsync("save.game", $"{{\"slot\":{slot.Id}}}");
                Log?.Invoke($"[操作] 存档 → 槽 {slot.Id}");

                // 等场景真的走完「菜单 → 存档界面 → 回到地图」，再报成功
                var left = false;
                var end = await WaitSceneAsync(x =>
                {
                    if (x != "Scene_Map") left = true;
                    return left && x == "Scene_Map";
                });
                if (left && end == "Scene_Map") Tip?.Invoke($"已存入槽 {slot.Id}", Tone.Ok);
                else
                {
                    Log?.Invoke($"[!] 存档没有完成，当前场景：{end}");
                    Tip?.Invoke("存档未完成", Tone.Bad);
                }
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 存档失败：" + ex.Message);
                Tip?.Invoke("存档失败", Tone.Bad);
            }
            finally { _busy = false; }

            await LoadSlotsAsync();   // 槽位信息变了，刷新下拉
        }

        private async Task LoadAsync()
        {
            var slot = Selected;
            if (slot is null) { Tip?.Invoke("先选一个槽", Tone.Warn); return; }
            if (!slot.Exists) { Tip?.Invoke($"槽 {slot.Id} 是空的", Tone.Warn); return; }

            var ok = await AskAsync("读档确认",
                $"读档会丢掉当前没保存的进度。\n\n读槽 {slot.Id}：\n{slot.Display}");
            if (!ok) return;

            if (_busy) return;
            _busy = true;
            try
            {
                await CallAsync("load.game", $"{{\"slot\":{slot.Id}}}");
                Log?.Invoke($"[操作] 读档 ← 槽 {slot.Id}");

                // 等场景真的进到地图再报成功（不写死等待秒数）
                var end = await WaitSceneAsync(x => x == "Scene_Map");
                if (end == "Scene_Map")
                {
                    Log?.Invoke($"[操作] 已进入游戏 ← 槽 {slot.Id}");
                    Tip?.Invoke($"已读槽 {slot.Id}", Tone.Ok);
                }
                else
                {
                    Log?.Invoke($"[!] 读档没有完成，当前场景：{end}");
                    Tip?.Invoke("读档未完成", Tone.Bad);
                }
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 读档失败：" + ex.Message);
                Tip?.Invoke("读档失败", Tone.Bad);
            }
            finally { _busy = false; }
        }

        /// <summary>
        /// 等游戏进入某个状态：每 150ms 用 ping 看一次当前场景，最多等 15 秒。
        /// 返回最后看到的场景名（超时时调用方据此判断失败）。
        /// </summary>
        private static async Task<string> WaitSceneAsync(Func<string, bool> done, int timeoutMs = 15000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var scene = "";
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    var p = await CallAsync("ping", "{}");
                    scene = p.TryGetProperty("scene", out var s) ? s.GetString() ?? "" : "";
                    if (done(scene)) return scene;
                }
                catch { }
                await Task.Delay(150);
            }
            return scene;
        }

        /// <summary>有自绘弹窗就用它，没有才退回系统弹窗。</summary>
        private async Task<bool> AskAsync(string title, string message)
        {
            if (Confirm is not null) return await Confirm(title, message);

            var r = MessageBox.Show(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            return r == MessageBoxResult.OK;
        }

        private static async Task<JsonElement> CallAsync(string type, string argsJson)
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }
    }
}
