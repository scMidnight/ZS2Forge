using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Windows.Media.Animation;
using System.Threading.Tasks;

namespace ZS2Forge
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // Win11 圆角：DWM 属性 33，枚举值 2 = 圆角
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwcpRound = 2;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                int pref = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref pref, sizeof(int));
            }
            catch
            {
                // Win10 上这个属性不存在，忽略即可
            }
        }

        private static readonly string CfgPath = Path.Combine(
            AppContext.BaseDirectory, "settings");

        private static readonly string BridgeDir = Path.Combine(AppContext.BaseDirectory, "page-bridge");
        private readonly DispatcherTimer _pollTimer;

        // 防止上一次还没回来又发一次
        private bool _polling;

        private long _gold;

        // 名望存在变量 98。等级和上限不是存档里的，是拿 nine 档阈值现算的
        private const int FameVarId = 98;
        private static readonly long[] FameCaps = { 500, 1500, 3000, 5000, 7500, 12000, 15000, 20000, 30000 };
        private long _fame = -1;
        private bool _fameSynced;

        // 招募点是变量表里 99 号那条。没进过招募界面时它是 null，按 0 算
        private const int RecruitVarId = 99;
        private long _recruit = -1;
        private bool _recruitSynced;

        // 每次连接后，角色页是否已经自动拉过一次；只做一次，其余靠手动刷新
        private bool _actorSynced;
        private bool _stampChecked;

        private string _gamePath = "";
        public MainWindow()
        {
            InitializeComponent();

            // 所有服务端日志都进控制台
            App.Host.OnLog += OnHostLog;

            // 物品页在自己文件里，够不着这里的 AppendLog，把委托交给它
            ItemPageView.Log = AppendLog;
            ItemPageView.Tip = Tip;
            // 图标集全局共用，页面和列表行都从 GameIcons 取
            Pages.GameIcons.GameExeProvider = () => _gamePath;

            MapPageView.Log = AppendLog;
            MapPageView.Tip = Tip;

            SwitchPageView.Log = AppendLog;
            SwitchPageView.Tip = Tip;

            VariablePageView.Log = AppendLog;
            VariablePageView.Tip = Tip;

            ActorPageView.Log = AppendLog;
            ActorPageView.Tip = Tip;
            ActorPageView.GetGameExe = () => _gamePath;

            BabyPageView.Log = AppendLog;
            BabyPageView.Tip = Tip;
            BabyPageView.GetGameExe = () => _gamePath;

            CheatPanelView.Log = AppendLog;
            CheatPanelView.Tip = Tip;

            RatePanelView.Log = AppendLog;
            RatePanelView.Tip = Tip;

            LoadGamePath();

            // 每 3 秒刷新一次状态
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _pollTimer.Tick += async (s, e) => await RefreshStatusAsync();
            _pollTimer.Start();

            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer.Stop();
                Toast.BeginAnimation(UIElement.OpacityProperty,
        new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
            };

            Loaded += async (s, e) => await RefreshStatusAsync();
        }

        // ===== 日志 =====
        private void OnHostLog(string line)
        {
            Dispatcher.BeginInvoke(new Action(() => AppendLog(line)));
        }

        private int _logCount;

        private void AppendLog(string line)
        {
            // 纯追加，不动前面已有内容
            LogList.AppendText(line + Environment.NewLine);
            _logCount++;
            if (_logCount >= 100)
            {
                _logCount = 0;
                LogList.Clear();
            }
            LogList.ScrollToEnd();
        }

        // ===== 状态栏：定时 ping =====
        private async Task RefreshStatusAsync()
        {
            // 上一次还在等回包，跳过这一拍
            if (_polling) return;
            _polling = true;
            try
            {
                if (!App.Host.Connected)
                {
                    StatusDot.Fill = new SolidColorBrush(Paint.Idle);
                    StatusText.Text = "未连接";
                    SceneText.Text = "—";
                    _actorSynced = false;   // 游戏关了/重开，下次进地图重新补拉一次
                    _stampChecked = false;  // 数据体检也重来
                    _fameSynced = false;    // 名望也要重新读
                    _recruitSynced = false; // 招募点跟名望一趟读，一起作废
                    return;
                }

                // quiet: true → 心跳回包不写日志，避免每 3 秒刷屏
                var p = await CallAsync("ping");
                var scene = p.TryGetProperty("scene", out var s) ? s.GetString() : null;
                var ready = p.TryGetProperty("ready", out var r) && r.GetBoolean();
                var gold = p.TryGetProperty("gold", out var g) ? g.GetInt64() : -1;

                var mapId = p.TryGetProperty("mapId", out var mid) ? mid.GetInt32() : -1;
                var mapName = p.TryGetProperty("mapName", out var mn) ? mn.GetString() ?? "" : "";
                var px = p.TryGetProperty("px", out var pxe) ? pxe.GetInt32() : -1;
                var py = p.TryGetProperty("py", out var pye) ? pye.GetInt32() : -1;

                StatusDot.Fill = new SolidColorBrush(Paint.Ok);
                StatusText.Text = "已连接";
                SceneText.Text = ready && mapName.Length > 0 
                    ? (string.IsNullOrEmpty(scene) ? "—" : scene) + " " + mapName
                    : (string.IsNullOrEmpty(scene) ? "—" : scene);

                if (ready && gold >= 0)
                {
                    _gold = gold;
                    GoldText.Text = gold.ToString();
                }

                // 名望跟金币一样每 3 秒跟着心跳带回来
                // 老桥的 ping 没这个字段，才退回变量表读一次
                var fame = p.TryGetProperty("fame", out var fe) ? (long)Math.Round(fe.GetDouble()) : -1;

                if (ready && fame >= 0)
                {
                    if (fame != _fame)
                    {
                        _fame = fame;
                        UpdateFameUi();
                    }
                }

                // 招募点也走心跳。这个数是游戏里花钱花点数会变的，
                // 只在连上那一趟读一次的话，抽完卡界面还显示老数字
                var recruit = p.TryGetProperty("recruit", out var re) ? (long)Math.Round(re.GetDouble()) : -1;

                if (ready && recruit >= 0 && recruit != _recruit)
                {
                    _recruit = recruit;
                    UpdateRecruitUi();
                }

                // 名望、招募点都有 ping 兜着了。只有老桥不给这俩字段时才回变量表补一趟
                var needFame = ready && fame < 0 && !_fameSynced;
                var needRecruit = ready && recruit < 0 && !_recruitSynced;

                if (needFame || needRecruit)
                {
                    if (needFame) _fameSynced = true;
                    if (needRecruit) _recruitSynced = true;
                    _ = RefreshFameAsync();
                }

                if (ready && mapId > 0)
                {
                    MapPageView.OnPing(mapId, mapName, px, py);
                }

                // 桥刚连上时常用页已经可见过了，它的首次加载会落空，这里补一次
                if (ready)
                {
                    // 每次连接后只在第一次进地图时补拉一次角色页，其余交给手动刷新
                    if (!_actorSynced && scene == "Scene_Map")
                    {
                        _actorSynced = true;
                        _ = ReloadActorAfterEnterAsync();
                    }

                    // 数据表体检：模式和上次不一样就把三张目录重导一遍
                    if (!_stampChecked && scene == "Scene_Map")
                    {
                        _stampChecked = true;
                        _ = CheckCatalogFreshnessAsync();
                    }

                    CheatPanelView.OnConnected();
                    RatePanelView.OnConnected();
                    _ = EnsureCachesAsync();   // 图片缓存缺失就向游戏要一份

                    // 冷却剩多久，跟心跳一起刷
                    await RefreshCdAsync();
                }
            }
            catch
            {
                StatusDot.Fill = new SolidColorBrush(Paint.Warn);
                StatusText.Text = "异常";
            }
            finally
            {
                _polling = false;
            }
        }

        // ========== 图片缓存：缺什么就要什么 ==========
        private bool _cacheChecked;
        private int _cacheTries;

        /// <summary>
        /// 刚进入可操作状态时，游戏可能还在进图流程里，角色数据是半成品。
        /// 等一小会儿再拉一次，避免角色页停在"有名单但状态是旧的"。
        /// </summary>
        private async Task ReloadActorAfterEnterAsync()
        {
            await Task.Delay(1200);
            try
            {
                await ActorPageView.ReloadAsync();
                AppendLog("[角色] 进图后自动刷新");
                await BabyPageView.ReloadAsync();
                AppendLog("[宝宝] 进图后自动刷新");
            }
            catch (Exception ex)
            {
                AppendLog("[角色] 进图后自动刷新失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 数据表体检：拿桥上各表的有效条目数，和本地存的比。
        /// 对不上就说明换了模式或换了版本，三张目录得重导。
        /// </summary>
        private async Task CheckCatalogFreshnessAsync()
        {
            try
            {
                var p = await CallAsync("data.stamp");

                var now = new Dictionary<string, int>();
                foreach (var prop in p.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number)
                        now[prop.Name] = prop.Value.GetInt32();
                }
                if (now.Count == 0) return;

                var old = ZS2Forge.Pages.DataStamp.Load();
                if (old != null && ZS2Forge.Pages.DataStamp.Same(old, now)) return;

                var desc = string.Join(" ", now.Select(kv => kv.Key + "=" + kv.Value));
                AppendLog("[数据] 目录和当前模式对不上（" + desc + "），开始重导…");

                await ScriptRunner.RunAsync("equip-export.js", "{}");
                await ScriptRunner.RunAsync("skill-export.js", "{}");
                await ScriptRunner.RunAsync("talent-export.js", "{}");

                ZS2Forge.Pages.DataStamp.Save(now);
                AppendLog("[数据] 三张目录重导完成");
            }
            catch (Exception ex)
            {
                AppendLog("[数据] 数据体检失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 新版游戏图片是加密的，只有游戏自己能解。所以本地缓存的规则是：
        /// 有就直接用，没有就调桥让它解密导一份出来，然后等文件落盘。
        /// </summary>
        private async Task EnsureCachesAsync()
        {
            if (_cacheChecked) return;
            _cacheChecked = true;

            var dataDir = Path.Combine(AppContext.BaseDirectory, "data");
            var iconCache = Path.Combine(dataDir, "IconSet.dec.png");
            var faceDir = Path.Combine(dataDir, "img", "faces");

            try
            {
                if (!File.Exists(iconCache))
                {
                    AppendLog("[缓存] 本地没有图集，向游戏索取…");
                    await CallAsync("icon.dump", new { path = iconCache });
                }

                var have = 0;
                try { have = Directory.GetFiles(faceDir, "*.png").Length; } catch { }
                if (have < 10)
                {
                    AppendLog("[缓存] 本地没有头像，向游戏索取…");
                    await CallAsync("img.dumpDir", new { src = "img/faces", dst = faceDir });
                }

                // 窗口皮肤（文字色板用）
                var skinCache = Path.Combine(dataDir, "img", "system", "Window.png");
                if (!File.Exists(skinCache))
                {
                    AppendLog("[缓存] 本地没有窗口皮肤，向游戏索取…");
                    Directory.CreateDirectory(Path.GetDirectoryName(skinCache)!);
                    await CallAsync("img.dump", new { src = "img/system/Window.png", dst = skinCache });
                }

                // 文字色板走图片取样（MvPalette 自己读 Window.png），不再向游戏要

            }
            catch (Exception ex)
            {
                _cacheTries++;
                AppendLog($"[缓存] 索取失败（第 {_cacheTries} 次，游戏要先进到地图）：" + ex.Message);
                if (_cacheTries < 3) _cacheChecked = false;   // 只重试几次，别每 3 秒刷屏
                return;
            }

            // 等文件真的落盘再刷新界面
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 120000)
            {
                var faces = 0;
                try { faces = Directory.GetFiles(faceDir, "*.png").Length; } catch { }
                var skin = Path.Combine(dataDir, "img", "system", "Window.png");
                if (File.Exists(iconCache) && faces >= 10 && File.Exists(skin)) break;
                await Task.Delay(500);
            }

            Pages.GameIcons.Invalidate();
            Pages.MvPalette.Reset();
            AppendLog("[缓存] 图片缓存就绪，刷新角色页");
            await ActorPageView.ReloadAsync();
        }

        // ========== 万能调用 ==========
        private async Task<JsonElement> CallAsync(string type, object? args = null)
        {
            var argsJson = args == null ? "{}" : JsonSerializer.Serialize(args);
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] "))
                throw new Exception(text);

            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }

        // 浮层停留 2 秒后自动淡出
        private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2) };
        private void Tip(string msg, Tone tone = Tone.Info)
        {
            ToastText.Text = msg;
            Toast.BorderBrush = new SolidColorBrush(tone switch
            {
                Tone.Ok => Paint.Ok,
                Tone.Warn => Paint.Warn,
                Tone.Bad => Paint.Bad,
                _ => Paint.AccentColor
            });
            // 从当前透明度渐变到 1，150ms
            Toast.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ========== 游戏启动 ==========
        private void LoadGamePath()
        {
            try
            {
                if (File.Exists(CfgPath))
                {
                    _gamePath = File.ReadAllText(CfgPath).Trim();
                    GamePathText.Text = _gamePath;
                }
            }
            catch
            { }
        }

        private void PickGame_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择游戏主程序",
                Filter = "可执行文件 (*.exe)|*.exe"
            };

            if (dlg.ShowDialog() == true)
            {
                _gamePath = dlg.FileName;
                GamePathText.Text = _gamePath;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CfgPath)!);
                    File.WriteAllText(CfgPath, _gamePath);
                } catch { }

                AppendLog($"[操作] 游戏路径 = {_gamePath}");
                Tip("已记住游戏路径", Tone.Ok);
            }
        }

        private void LaunchGame_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_gamePath) || !File.Exists(_gamePath))
            {
                Tip("先选择游戏主程序", Tone.Warn);
                return;
            }

            try
            {
                File.Delete(Path.Combine(AppContext.BaseDirectory, "js-log", "probe.log"));
            } catch { }

            try
            {
                var psi = new ProcessStartInfo(_gamePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(_gamePath)!,
                    Arguments = $"--load-extension=\"{BridgeDir}\"",
                    UseShellExecute = false
                };

                psi.Environment["ZS2FORGE_LOG_DIR"] = Path.Combine(AppContext.BaseDirectory, "js-log");

                Process.Start(psi);
                AppendLog($"[操作] 启动游戏 {Path.GetFileName(_gamePath)}");
                Tip("游戏已启动，等待连接…");
            }
            catch (Exception ex)
            {
                AppendLog("[!] 启动失败：" + ex.Message);
                Tip("启动失败", Tone.Bad);
            }
        }

        // ========== 金币 ==========
        private async void GoldSet_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(GoldInput.Text, out var v) || v < 0) { Tip("数字不对", Tone.Bad); return; }
            await SetGoldAsync(v);
        }
        private async void GoldAdd_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(GoldInput.Text, out var v) || v <= 0) { Tip("数字不对", Tone.Bad); return; }
            await SetGoldAsync(_gold + v);
        }
        private async Task SetGoldAsync(long value)
        {
            var before = _gold;
            try
            {
                var p = await CallAsync("gold.set", new { value = value });
                _gold = p.GetProperty("gold").GetInt64();
                GoldText.Text = _gold.ToString();

                AppendLog($"[操作] 金币 {before} → {_gold}");
                Tip($"金币 = {_gold}", Tone.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("[!] 金币设置失败：" + ex.Message);
                Tip("失败", Tone.Bad);
            }
        }

        // ========== 名望（变量 98）==========
        private async void FameSet_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(FameInput.Text.Trim(), out var v) || v < 0) { Tip("数字不对", Tone.Bad); return; }
            await SetFameAsync(v);
        }

        private async void FameAdd_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(FameInput.Text.Trim(), out var v) || v <= 0) { Tip("数字不对", Tone.Bad); return; }
            if (_fame < 0) { Tip("名望还没读到", Tone.Bad); return; }
            await SetFameAsync(_fame + v);
        }

        /// <summary>
        /// 连上游戏后从变量表里捞一次名望(98)和招募点(99)。
        /// var.list 一回就把整张表搬回来了，顺手一起解，别为两条数发两趟。
        /// </summary>
        private async Task RefreshFameAsync()
        {
            try
            {
                var p = await CallAsync("var.list");
                if (!p.TryGetProperty("entries", out var arr)) return;

                bool gotFame = false, gotRecruit = false;

                foreach (var el in arr.EnumerateArray())
                {
                    if (!el.TryGetProperty("id", out var idEl)) continue;
                    var id = idEl.GetInt32();

                    // value 有可能是 null（这局还没写过这条变量），直接 GetDouble 会抛
                    long val = 0;
                    if (el.TryGetProperty("value", out var vEl) && vEl.ValueKind == JsonValueKind.Number)
                        val = (long)Math.Round(vEl.GetDouble());

                    if (id == FameVarId) { _fame = val; gotFame = true; }
                    else if (id == RecruitVarId) { _recruit = val; gotRecruit = true; }
                }

                if (gotFame)
                {
                    UpdateFameUi();
                    AppendLog($"[名望] 当前 {_fame}");
                }
                else
                {
                    AppendLog("[名望] 变量表里没找到 98");
                }

                if (gotRecruit)
                {
                    _recruitSynced = true;
                    UpdateRecruitUi();
                    AppendLog($"[招募点] 当前 {_recruit}");
                }
                else
                {
                    AppendLog("[招募点] 变量表里没找到 99");
                }
            }
            catch (Exception ex)
            {
                AppendLog("[名望] 读取失败：" + ex.Message);
            }
        }

        private async Task SetFameAsync(long value)
        {
            if (value < 0) value = 0;

            var before = _fame;
            try
            {
                var p = await CallAsync("var.set", new { id = FameVarId, value = value });
                _fame = (long)Math.Round(p.GetProperty("value").GetDouble());
                UpdateFameUi();

                AppendLog($"[操作] 名望 {before} → {_fame}");
                Tip($"名望 = {_fame}", Tone.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("[!] 名望设置失败：" + ex.Message);
                Tip("失败", Tone.Bad);
            }
        }

        // ========== 招募点（变量 99）==========
        private async void RecruitSet_Click(object sender, RoutedEventArgs e)
        {
            if (!long.TryParse(RecruitInput.Text.Trim(), out var v) || v < 0) { Tip("数字不对", Tone.Bad); return; }
            await SetRecruitAsync(v);
        }

        private void UpdateRecruitUi()
        {
            RecruitText.Text = _recruit < 0 ? "—" : _recruit.ToString();
        }

        private async Task SetRecruitAsync(long value)
        {
            if (value < 0) value = 0;

            var before = _recruit;
            try
            {
                var p = await CallAsync("var.set", new { id = RecruitVarId, value = value });

                long now = 0;
                if (p.TryGetProperty("value", out var vEl) && vEl.ValueKind == JsonValueKind.Number)
                    now = (long)Math.Round(vEl.GetDouble());
                _recruit = now;
                UpdateRecruitUi();

                AppendLog($"[操作] 招募点 {before} → {_recruit}");
                Tip($"招募点 = {_recruit}", Tone.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("[!] 招募点设置失败：" + ex.Message);
                Tip("失败", Tone.Bad);
            }
        }

        /// <summary>按九档阈值算等级：第一个大于当前值的档就是这一级，下限取上一档。</summary>
        private static void FameInfo(long value, out int lv, out long floor, out long cap)
        {
            for (int i = 0; i < FameCaps.Length; i++)
            {
                if (value < FameCaps[i])
                {
                    lv = i + 1;
                    floor = i == 0 ? 0 : FameCaps[i - 1];
                    cap = FameCaps[i];
                    return;
                }
            }
            // 顶到最后一档，就当满级
            lv = FameCaps.Length;
            floor = FameCaps[FameCaps.Length - 1];
            cap = floor;
        }

        private void UpdateFameUi()
        {
            if (_fame < 0)
            {
                FameText.Text = "—";
                FameLevelText.Text = "";
                return;
            }

            FameText.Text = _fame.ToString();
            FameInfo(_fame, out var lv, out var floor, out var cap);
            FameLevelText.Text = _fame >= FameCaps[FameCaps.Length - 1]
                ? $"{lv} 级 · 满"
                : $"{lv} 级 · {_fame - floor}/{cap}";
        }

        // ========== 全队恢复 ==========
        private async void RecoverAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var p = await CallAsync("party.recover");
                var n = p.GetProperty("count").GetInt32();

                AppendLog($"[操作] 全队恢复 {n} 人");
                Tip($"已恢复 {n} 人", Tone.Ok);
            }
            catch (Exception ex)
            {
                AppendLog("[!] 全队恢复失败：" + ex.Message);
                Tip("失败", Tone.Bad);
            }
        }

        /// <summary>宝宝压血：只把可抓的怪压到 1 血。点一次压一次，不是开关。</summary>
        private async void WeakenBaby_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var p = await CallAsync("cheat.weaken");
                var n = p.GetProperty("count").GetInt32();

                if (n > 0)
                {
                    AppendLog($"[作弊] 宝宝压血：{n} 只 HP → 1");
                    Tip($"已压血 {n} 只宝宝", Tone.Ok);
                }
                else
                {
                    AppendLog("[作弊] 宝宝压血：场上没有可抓的宝宝");
                    Tip("没有可压的宝宝", Tone.Warn);
                }
            }
            catch (Exception ex)
            {
                AppendLog("[!] 宝宝压血失败：" + ex.Message);
                Tip("宝宝压血失败", Tone.Bad);
            }
        }

        /// <summary>全体压血：场上所有活着的怪都压到 1 血，不分能不能抓。</summary>
        private async void WeakenAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var p = await CallAsync("cheat.weakenall");
                var n = p.GetProperty("count").GetInt32();

                if (n > 0)
                {
                    AppendLog($"[作弊] 全体压血：{n} 只 HP → 1");
                    Tip($"已压血 {n} 只", Tone.Ok);
                }
                else
                {
                    AppendLog("[作弊] 全体压血：场上没有活着的怪");
                    Tip("没有可压的怪", Tone.Warn);
                }
            }
            catch (Exception ex)
            {
                AppendLog("[!] 全体压血失败：" + ex.Message);
                Tip("全体压血失败", Tone.Bad);
            }
        }

        // 一键把招募类冷却全清掉：三处私有计时 + _EventTime 十项一起归零
        private async void ClearCd_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var p = await CallAsync("cd.clear");
                var b = p.GetProperty("before");

                // 清之前哪些还在冷却，挑出来写日志，全 0 的就别提了
                var names = new List<string>();
                if (b.TryGetProperty("events", out var evs))
                {
                    foreach (var el in evs.EnumerateArray())
                    {
                        var name = el[0].GetString() ?? "";
                        var left = el[1].GetInt64();
                        if (left > 0) names.Add(name);
                    }
                }

                var cleared = 0;
                foreach (var key in new[] { "pt", "pt2", "jg" })
                {
                    if (b.TryGetProperty(key, out var v) && v.GetInt64() > 0) cleared++;
                }

                if (names.Count == 0 && cleared == 0)
                {
                    AppendLog("[操作] 清冷却：本来就没有在冷却的");
                    Tip("没有在冷却的", Tone.Warn);
                }
                else
                {
                    var text = names.Count > 0 ? string.Join("、", names) : "";
                    AppendLog($"[操作] 清冷却：{(text.Length > 0 ? text + " " : "")}{cleared} 处招募计时归零");
                    Tip("冷却已清", Tone.Ok);
                }

                await RefreshCdAsync();
            }
            catch (Exception ex)
            {
                AppendLog("[!] 清冷却失败：" + ex.Message);
                Tip("清冷却失败", Tone.Bad);
            }
        }

        // 冷却剩多久：只显示最远的那一项，多了跟个 +N，鼠标悬停看全部
        private async Task RefreshCdAsync()
        {
            try
            {
                var p = await CallAsync("cd.list");
                var items = new List<(string Name, double Sec)>();

                // 三处私有计时 + _EventTime 十项，帧按 60 一秒钟算
                foreach (var key in new[] { "privateCd", "events" })
                {
                    if (!p.TryGetProperty(key, out var arr)) continue;

                    foreach (var el in arr.EnumerateArray())
                    {
                        var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        var frames = el.TryGetProperty("frames", out var f) ? f.GetDouble() : 0;
                        if (name.Length > 0 && frames > 0) items.Add((name, frames / 60.0));
                    }
                }

                if (items.Count == 0)
                {
                    CdText.Text = "";
                    CdText.ToolTip = null;
                    return;
                }

                var top = items.OrderByDescending(x => x.Sec).First();
                var mm = (int)(top.Sec / 60);
                var ss = (int)(top.Sec % 60);

                CdText.Text = items.Count > 1
                    ? $"{top.Name} {mm}:{ss:00} +{items.Count - 1}"
                    : $"{top.Name} {mm}:{ss:00}";

                CdText.ToolTip = string.Join("\n", items
                    .OrderByDescending(x => x.Sec)
                    .Select(x => $"{x.Name} {(int)(x.Sec / 60)}:{((int)(x.Sec % 60)):00}"));
            }
            catch
            {
                CdText.Text = "";
            }
        }

        // ========== 控制台输入 ==========
        private async void CmdSend_Click(object sender, RoutedEventArgs e) => await SendCmdAsync();

        private async void CmdInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await SendCmdAsync();
            }
        }

        private async Task SendCmdAsync()
        {
            var raw = CmdInput.Text.Trim();
            if (raw.Length == 0) return;

            // 第一个空格前是命令名，后面是 args
            var idx = raw.IndexOf(' ');
            var type = idx < 0 ? raw : raw.Substring(0, idx);
            var args = idx < 0 ? "{}" : raw.Substring(idx + 1).Trim();
            if (args.Length == 0) args = "{}";

            // script 是工具本地命令，不发给游戏桥
            if (type == "script")
            {
                CmdInput.Clear();

                if (!App.Host.Connected)
                {
                    AppendLog("[!] 桥未连接，命令没发出去");
                    return;
                }

                try
                {
                    var name = args.EndsWith(".js") ? args : args + ".js";
                    AppendLog($"[脚本] {name}");
                    var rs = await ScriptRunner.RunAsync(name, "{}");
                    AppendLog((rs.StartsWith("[ok] ") ? "[脚本] " : "[!] ") + rs);
                }
                catch (Exception ex)
                {
                    AppendLog("[!] 脚本失败：" + ex.Message);
                    Tip("脚本失败", Tone.Bad);
                }
                return;
            }

            // ---- 其它命令：照旧发给游戏桥 ----
            CmdInput.Clear();

            if (!App.Host.Connected)
            {
                AppendLog("[!] 桥未连接，命令没发出去");
                return;
            }

            AppendLog($"[->] {type} {args}");
            var r = await App.Host.SendCommandAsync(type, args);
            if (r.StartsWith("(")) AppendLog(r);
        }

        private void LogClear_Click(object sender, RoutedEventArgs e)
        {
            _logCount = 0;
            LogList.Clear();
        }

        // ===== 标题栏按钮 =====
        private TaskCompletionSource<bool>? _confirmTcs;

        /// <summary>工具风格确认弹窗，返回 true = 点了确定。</summary>
        public async Task<bool> ShowConfirmAsync(string title, string message)
        {
            ConfirmTitle.Text = title;
            ConfirmMessage.Text = message;

            var tcs = new TaskCompletionSource<bool>();
            _confirmTcs = tcs;
            ConfirmOverlay.Visibility = Visibility.Visible;

            try
            {
                return await tcs.Task;
            }
            finally
            {
                ConfirmOverlay.Visibility = Visibility.Collapsed;
                if (_confirmTcs == tcs) _confirmTcs = null;
            }
        }

        private void ConfirmOk_Click(object sender, RoutedEventArgs e) => _confirmTcs?.TrySetResult(true);

        private void ConfirmCancel_Click(object sender, RoutedEventArgs e) => _confirmTcs?.TrySetResult(false);

        private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}