using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Linq;

namespace ZS2Forge.Pages
{
    public partial class CheatPanel : UserControl
    {
        /// <summary>MainWindow 构造时把自己的 AppendLog / Tip 塞进来。</summary>
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        // 十个开关本来各写一套方法，其实差别就四样：按钮、命令、名字、回包字段
        private sealed class Sw
        {
            public Button Btn = null!;
            public string Cmd = "";
            public string Label = "";
            public string Prop = "";
            public bool On;
        }

        private readonly List<Sw> _switches = new();

        private bool _busy;
        private bool _synced;

        // 副本恐惧那一行：下拉里是「名字（当前值）」
        private bool _fearLoading;

        // 游戏速度 1~3 档，点 +/- 直接生效
        private int _speed = 1;
        private bool _speedBusy;

        private sealed class FearItem
        {
            public string Name { get; init; } = "";
            public int Value { get; init; }
            public string Label => Value >= 0 ? $"{Name}（{Value}）" : Name;
        }

        public CheatPanel()
        {
            InitializeComponent();

            AddSwitch(InvBtn, "cheat.invincible", "全队无敌", "invincible");
            AddSwitch(NoEncBtn, "cheat.noencounter", "不遇敌", "noEncounter");
            AddSwitch(OneHitBtn, "cheat.onehit", "一击必杀", "oneHit");
            AddSwitch(BestDropBtn, "cheat.bestdrop", "稀有掉落", "bestDrop");
            AddSwitch(NoMpBtn, "cheat.nomp", "免MP", "noMp");
            AddSwitch(NoTpBtn, "cheat.notp", "免TP", "noTp");
            AddSwitch(SpeedBtn, "cheat.speed", "移速×2", "speed");
            AddSwitch(ThroughBtn, "cheat.through", "穿墙", "through");
            AddSwitch(BabyAlwaysBtn, "cheat.babyalways", "宝宝必现", "babyAlways");
            AddSwitch(GoldBabyBtn, "cheat.goldbaby", "宝宝必金", "goldBaby");
            AddSwitch(MutateBabyBtn, "cheat.babymutate", "宝宝变异", "babyMutate");
            AddSwitch(GachaBtn, "cheat.gacha", "抽卡保底", "gachaFaithful");
        }

        private void AddSwitch(Button btn, string cmd, string label, string prop)
        {
            var sw = new Sw { Btn = btn, Cmd = cmd, Label = label, Prop = prop };

            // 点击时靠 Tag 找回这一条，省得一个按钮一个方法
            btn.Tag = sw;
            _switches.Add(sw);

            PaintSwitch(sw);
        }

        private void CheatPanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // 每次切回常用页都同步一次，游戏重启后状态会归零，界面得跟上
            if (IsVisible)
            {
                _ = SyncAsync();
                _ = LoadFearsAsync();
                _ = LoadSpeedAsync();
            }
        }

        /// <summary>桥连上后由 MainWindow 调一次。</summary>
        public void OnConnected()
        {
            if (!_synced) _ = SyncAsync();
            _ = LoadFearsAsync();
            _ = LoadSpeedAsync();
        }

        private async Task SyncAsync()
        {
            if (_busy || !App.Host.Connected) return;

            try
            {
                // 只查询，不传 on 就不改状态
                foreach (var sw in _switches)
                {
                    var p = await CallAsync(sw.Cmd, "{}");
                    sw.On = p.TryGetProperty(sw.Prop, out var v) && v.GetBoolean();
                    PaintSwitch(sw);
                }

                _synced = true;
            }
            catch
            {
                // 查询失败不打扰用户，下次可见还会再试
            }
        }

        private async void Toggle_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            if (!App.Host.Connected)
            {
                Tip?.Invoke("桥未连接", Tone.Bad);
                return;
            }

            if ((sender as FrameworkElement)?.Tag is not Sw sw) return;

            _busy = true;
            try
            {
                var target = !sw.On;
                var args = target ? "{\"on\":true}" : "{\"on\":false}";
                var p = await CallAsync(sw.Cmd, args);

                // 以游戏返回的为准，不用本地猜
                sw.On = p.TryGetProperty(sw.Prop, out var v) && v.GetBoolean();
                PaintSwitch(sw);

                Log?.Invoke($"[作弊] {sw.Label} {(sw.On ? "开" : "关")}");
                Tip?.Invoke($"{sw.Label}：{(sw.On ? "开" : "关")}", Tone.Ok);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"[!] 切换{sw.Label}失败：" + ex.Message);
                Tip?.Invoke("切换失败", Tone.Bad);
            }
            finally
            {
                _busy = false;
            }
        }

        // 开是绿底实心点，关是灰底空心点
        private static void PaintSwitch(Sw sw)
        {
            sw.Btn.Content = (sw.On ? "● " : "○ ") + sw.Label;
            sw.Btn.Background = new SolidColorBrush(sw.On
                ? Paint.SwitchOn
                : Paint.SwitchOff);
        }

        // 下拉里的 21 个副本，值都是现读的，点刷新就重来一遍
        private async Task LoadFearsAsync()
        {
            if (_fearLoading || !App.Host.Connected) return;

            _fearLoading = true;
            try
            {
                var p = await CallAsync("fear.list", "{}");

                var list = new List<FearItem>();
                if (p.TryGetProperty("items", out var arr))
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        var val = el.TryGetProperty("value", out var v) ? (int)Math.Round(v.GetDouble()) : -1;
                        if (name.Length > 0) list.Add(new FearItem { Name = name, Value = val });
                    }
                }

                // 换完列表尽量保持原来选中的那个
                var keep = (FearCombo.SelectedItem as FearItem)?.Name;
                FearCombo.ItemsSource = list;
                FearCombo.SelectedItem = list.FirstOrDefault(x => x.Name == keep) ?? list.FirstOrDefault();
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 取副本列表失败：" + ex.Message);
            }
            finally
            {
                _fearLoading = false;
            }
        }

        private void FearCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 选中直接把当前值填进输入框，想改就改
            if (FearCombo.SelectedItem is FearItem it && it.Value >= 0)
                FearInput.Text = it.Value.ToString();
        }

        private async void FearRefresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadFearsAsync();
        }

        private async void FearSet_Click(object sender, RoutedEventArgs e)
        {
            if (FearCombo.SelectedItem is not FearItem it)
            {
                Tip?.Invoke("先选一个副本", Tone.Warn);
                return;
            }

            if (!int.TryParse(FearInput.Text.Trim(), out var v) || v < 0 || v > 30)
            {
                Tip?.Invoke("恐惧值填 0~30", Tone.Bad);
                return;
            }

            if (!App.Host.Connected)
            {
                Tip?.Invoke("桥未连接", Tone.Bad);
                return;
            }

            try
            {
                // 桥那边算差额调 addFear，负数一样能落，所以能精确设到任意值
                var args = "{\"name\":" + JsonSerializer.Serialize(it.Name) + ",\"value\":" + v + "}";
                var p = await CallAsync("fear.set", args);

                var before = p.TryGetProperty("before", out var b) ? (int)Math.Round(b.GetDouble()) : -1;
                var after = p.TryGetProperty("value", out var a) ? (int)Math.Round(a.GetDouble()) : -1;

                Log?.Invoke($"[操作] {it.Name} 恐惧 {before} → {after}");
                Tip?.Invoke($"{it.Name} 恐惧 = {after}", Tone.Ok);

                await LoadFearsAsync();
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 设置恐惧值失败：" + ex.Message);
                Tip?.Invoke("设置失败", Tone.Bad);
            }
        }

        private async Task LoadSpeedAsync()
        {
            if (_speedBusy || !App.Host.Connected) return;

            try
            {
                var p = await CallAsync("speed.rate", "{}");
                _speed = p.TryGetProperty("rate", out var v) ? (int)Math.Round(v.GetDouble()) : 1;
                PaintSpeed();
            }
            catch
            {
                // 还没进游戏就先放着，切页时会再读
            }
        }

        private async void SpeedMinus_Click(object sender, RoutedEventArgs e)
        {
            await SpeedStepAsync(-1);
        }

        private async void SpeedPlus_Click(object sender, RoutedEventArgs e)
        {
            await SpeedStepAsync(1);
        }

        private async Task SpeedStepAsync(int delta)
        {
            if (_speedBusy || !App.Host.Connected) return;

            var target = Math.Clamp(_speed + delta, 1, 3);
            if (target == _speed) return;

            _speedBusy = true;
            try
            {
                var p = await CallAsync("speed.rate", "{\"rate\":" + target + "}");
                _speed = p.TryGetProperty("rate", out var v) ? (int)Math.Round(v.GetDouble()) : target;
                PaintSpeed();

                Log?.Invoke($"[操作] 游戏速度 ×{_speed}");
                Tip?.Invoke(_speed > 1 ? $"速度 ×{_speed}" : "速度恢复 1 倍", Tone.Ok);
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 设置速度失败：" + ex.Message);
                Tip?.Invoke("设置失败", Tone.Bad);
            }
            finally
            {
                _speedBusy = false;
            }
        }

        // 到头就把对应的按钮灰掉，省得点了没反应
        private void PaintSpeed()
        {
            SpeedText.Text = "×" + _speed;
            SpeedMinusBtn.IsEnabled = _speed > 1;
            SpeedPlusBtn.IsEnabled = _speed < 3;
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
