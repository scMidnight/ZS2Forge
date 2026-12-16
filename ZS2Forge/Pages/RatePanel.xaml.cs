using System;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    public partial class RatePanel : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        private bool _on;
        private bool _busy;
        private bool _synced;

        public RatePanel()
        {
            InitializeComponent();
        }

        private void RatePanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible) _ = SyncAsync();
        }

        /// <summary>桥连上后由 MainWindow 调一次。</summary>
        public void OnConnected()
        {
            if (!_synced) _ = SyncAsync();
        }

        private async Task SyncAsync()
        {
            if (_busy || !App.Host.Connected) return;

            try
            {
                var p = await CallAsync("cheat.rate", "{}");

                _on = p.TryGetProperty("on", out var v) && v.GetBoolean();
                if (p.TryGetProperty("exp", out var e1)) ExpInput.Text = e1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);
                if (p.TryGetProperty("gold", out var g1)) GoldInput.Text = g1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);
                if (p.TryGetProperty("drop", out var d1)) DropInput.Text = d1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);

                _synced = true;
                ApplyState();
            }
            catch
            {
                // 查询失败不打扰，下次可见再试
            }
        }

        private static bool TryParseRate(string s, out double d)
        {
            d = 0;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                return false;
            if (v < 1 || v > 100) return false;
            d = v;
            return true;
        }

        /// <summary>掉落单独卡 1~10，留空当 1，省得没填就报错。</summary>
        private static bool TryParseDrop(string s, out double d)
        {
            d = 1;
            if (string.IsNullOrWhiteSpace(s)) return true;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                return false;
            if (v < 1 || v > 10) return false;
            d = v;
            return true;
        }

        /// <summary>读两个输入框的值下发。返回实际状态，失败就 false。</summary>
        private async Task<bool> ApplyAsync(bool on)
        {
            if (!TryParseRate(ExpInput.Text, out var exp) || !TryParseRate(GoldInput.Text, out var gold))
            {
                Tip?.Invoke("倍率填 1~100 的数字", Tone.Bad);
                return false;
            }
            if (!TryParseDrop(DropInput.Text, out var drop))
            {
                Tip?.Invoke("掉落倍率填 1~10", Tone.Bad);
                return false;
            }

            _busy = true;
            try
            {
                var expStr = exp.ToString("R", CultureInfo.InvariantCulture);
                var goldStr = gold.ToString("R", CultureInfo.InvariantCulture);
                var dropStr = drop.ToString("R", CultureInfo.InvariantCulture);
                var args = "{\"exp\":" + expStr + ",\"gold\":" + goldStr + ",\"drop\":" + dropStr + ",\"on\":" + (on ? "true" : "false") + "}";

                var p = await CallAsync("cheat.rate", args);

                _on = p.TryGetProperty("on", out var v) && v.GetBoolean();
                if (p.TryGetProperty("exp", out var e1)) ExpInput.Text = e1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);
                if (p.TryGetProperty("gold", out var g1)) GoldInput.Text = g1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);
                if (p.TryGetProperty("drop", out var d1)) DropInput.Text = d1.GetDouble().ToString("0.##", CultureInfo.InvariantCulture);

                ApplyState();
                return true;
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 设置倍率失败：" + ex.Message);
                Tip?.Invoke("设置失败", Tone.Bad);
                return false;
            }
            finally
            {
                _busy = false;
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

            var target = !_on;

            // 关掉就把三个倍率都复位成 1，省得下次开的时候还沿用上次的旧数字
            if (!target)
            {
                ExpInput.Text = "1";
                GoldInput.Text = "1";
                DropInput.Text = "1";
            }

            if (await ApplyAsync(target))
            {
                Log?.Invoke($"[操作] 倍率 {(target ? "开" : "关")}（经验×{ExpInput.Text} 金钱×{GoldInput.Text} 掉落×{DropInput.Text}）");
                Tip?.Invoke($"倍率：{(target ? "开" : "关")}", Tone.Ok);
            }
        }

        /// <summary>已经开着的时候改数字，失去焦点就立刻重发，不用再点一次开关。</summary>
        private async void Value_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!_on || _busy) return;
            await ApplyAsync(true);
        }

        private void ApplyState()
        {
            RateBtn.Content = _on ? "● 启用" : "○ 启用";
            RateBtn.Background = new SolidColorBrush(_on
                ? Paint.SwitchOn
                : Paint.SwitchOff);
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
