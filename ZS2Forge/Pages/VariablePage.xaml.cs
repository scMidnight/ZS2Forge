using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ZS2Forge.Pages
{
    public partial class VariablePage : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        private List<VariableRow> _vars = new();
        private ICollectionView? _view;
        private bool _loaded;
        private bool _loading;

        public VariablePage()
        {
            InitializeComponent();
        }

        private void VariablePage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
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
                    var msg = "[!] 桥未连接，变量表取不到";
                    Log?.Invoke(msg);
                    Tip?.Invoke(msg, Tone.Bad);
                    return;
                }

                try
                {
                    var p = await CallAsync("var.list");
                    if (!p.TryGetProperty("entries", out var arr)) return;

                    var list = new List<VariableRow>(arr.GetArrayLength());
                    foreach (var el in arr.EnumerateArray())
                    {
                        list.Add(new VariableRow
                        {
                            Id = el.GetProperty("id").GetInt32(),
                            Name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                            Value = el.TryGetProperty("value", out var v) ? ReadScalar(v) : 0
                        });
                    }

                    _vars = list;
                    _view = CollectionViewSource.GetDefaultView(_vars);
                    VarList.ItemsSource = _view;
                    _loaded = true;
                    Log?.Invoke($"[变量] 载入 {list.Count} 条");
                    ApplyFilter();
                }
                catch (Exception ex)
                {
                    var msg = "[!] 取变量表失败：" + ex.Message;
                    Log?.Invoke(msg);
                    Tip?.Invoke(msg, Tone.Bad);
                }
            }
            finally
            {
                _loading = false;
            }
        }

        /// <summary>JSON 那个值可能是数字、字符串或布尔，统一转成 object 放着。</summary>
        private static object ReadScalar(JsonElement v)
        {
            switch (v.ValueKind)
            {
                case JsonValueKind.Number:
                    return v.TryGetInt64(out var l) ? l : v.GetDouble();
                case JsonValueKind.String:
                    return v.GetString() ?? "";
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return 0;
            }
        }

        /// <summary>把用户输入的文本变成 JSON 里的数字字面量；不是数字就返回 null。</summary>
        private static string? ToJsonNumber(string s)
        {
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                return l.ToString(CultureInfo.InvariantCulture);
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return d.ToString("R", CultureInfo.InvariantCulture);
            return null;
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
                    var r = (VariableRow)o;
                    if (r.NameText.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
                    return int.TryParse(q, out var num) && r.Id == num;
                });
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Clear();

        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

        private void VarList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (VarList.SelectedItem is VariableRow r)
            {
                SelText.Text = $"已选：{r.Id} {r.NameText}";
                ValueInput.Text = r.ValueText == "(空)" ? "" : r.ValueText;
                ValueInput.IsEnabled = true;
                SetBtn.IsEnabled = true;
            }
            else
            {
                SelText.Text = "选择一行后输入新值（变量常被剧情当计数器，谨慎改）";
                ValueInput.Text = "";
                ValueInput.IsEnabled = false;
                SetBtn.IsEnabled = false;
            }
        }

        private async void Set_Click(object sender, RoutedEventArgs e)
        {
            if (VarList.SelectedItem is not VariableRow row) return;

            var raw = ValueInput.Text.Trim();
            if (raw.Length == 0)
            {
                Tip?.Invoke("值不能为空", Tone.Bad);
                return;
            }

            // 数字原样发（不能加引号），其它文本才当字符串，加转义
            var num = ToJsonNumber(raw);
            var body = num != null
                ? "{\"id\":" + row.Id + ",\"value\":" + num + "}"
                : "{\"id\":" + row.Id + ",\"value\":\"" + JsonEncodedText.Encode(raw) + "\"}";

            try
            {
                var p = await CallAsync("var.set", body);
                var real = p.TryGetProperty("value", out var v) ? ReadScalar(v) : row.Value;

                row.Value = real;
                SelText.Text = $"已选：{row.Id} {row.NameText}";
                ValueInput.Text = row.ValueText == "(空)" ? "" : row.ValueText;
                Log?.Invoke($"[操作] 变量 {row.Id} {row.NameText} → {row.ValueText}");
            }
            catch (Exception ex)
            {
                var msg = "[!] 改变量失败：" + ex.Message;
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
