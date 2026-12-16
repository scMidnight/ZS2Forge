using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ZS2Forge.Pages
{
    public partial class SwitchPage : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        private List<SwitchRow> _switches = new();
        private ICollectionView? _view;
        private bool _loaded;
        private bool _loading;

        public SwitchPage()
        {
            InitializeComponent();
        }

        private void SwitchPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;
            try
            {
                if (!App.Host.Connected)
                {
                    var msg = "[!] 桥未连接，开关表取不到";
                    Log?.Invoke(msg);
                    Tip?.Invoke(msg, Tone.Bad);
                    return;
                }

                try
                {
                    var p = await CallAsync("switch.list");
                    if (!p.TryGetProperty("entries", out var arr)) return;

                    var list = new List<SwitchRow>(arr.GetArrayLength());
                    foreach (var el in arr.EnumerateArray())
                    {
                        list.Add(new SwitchRow
                        {
                            Id = el.GetProperty("id").GetInt32(),
                            Name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                            Value = el.TryGetProperty("value", out var v) && v.GetBoolean()
                        });
                    }

                    _switches = list;
                    _view = CollectionViewSource.GetDefaultView(_switches);
                    SwitchList.ItemsSource = _view;
                    _loaded = true;
                    Log?.Invoke($"[开关] 载入 {list.Count} 条");
                    ApplyFilter();
                }
                catch (Exception ex)
                {
                    var msg = "[!] 取开关表失败：" + ex.Message;
                    Log?.Invoke(msg);
                    Tip?.Invoke(msg, Tone.Bad);
                }
            }
            finally
            {
                _loading = false;
            }
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClearBtn.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (_view is null) return;
            var q = Search.Text.Trim();
            _view.Filter = q.Length == 0
                ? null
                : new Predicate<object>(o =>
                {
                    var r = (SwitchRow)o;
                    if (r.NameText.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
                    return int.TryParse(q, out var num) && r.Id == num;
                });
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Clear();

        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

        private void SwitchList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SwitchList.SelectedItem is SwitchRow r)
            {
                SelText.Text = $"已选：{r.Id} {r.NameText}  当前 {r.ValueText}";
                ToggleBtn.Content = r.Value ? "设为 OFF" : "设为 ON";
                ToggleBtn.IsEnabled = true;
            }
            else
            {
                SelText.Text = "选择一行后切换";
                ToggleBtn.Content = "设为 ON";
                ToggleBtn.IsEnabled = false;
            }
        }

        private async void Toggle_Click(object sender, RoutedEventArgs e)
        {
            if (SwitchList.SelectedItem is not SwitchRow row) return;

            var target = !row.Value;
            var body = "{\"id\":" + row.Id + ",\"on\":" + (target ? "true" : "false") + "}";

            try
            {
                var p = await CallAsync("switch.set", body);
                var real = p.TryGetProperty("value", out var v) && v.GetBoolean();

                row.Value = real;
                SelText.Text = $"已选：{row.Id} {row.NameText}  当前 {row.ValueText}";
                ToggleBtn.Content = real ? "设为 OFF" : "设为 ON";
                Log?.Invoke($"[操作] 开关 {row.Id} {row.NameText} → {(real ? "ON" : "OFF")}");
            }
            catch (Exception ex)
            {
                var msg = "[!] 改开关失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        private static async Task<JsonElement> CallAsync(string type, string argsJson = "{}")
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }
    }
}
