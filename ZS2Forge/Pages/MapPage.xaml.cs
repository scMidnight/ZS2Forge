using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    public partial class MapPage : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        private List<EventRow> _events = new();
        private ICollectionView? _view;

        // 事件名大多是 EV001 这种占位，作者习惯在正文里用 <名字> 打标签
        // 桥只把显示文字的原文搬过来，怎么用在这儿决定
        private static readonly Regex TagRx = new("<([^<>]{1,40})>", RegexOptions.Compiled);

        private static string TagName(string name, IEnumerable<string> texts)
        {
            foreach (var t in texts)
            {
                var m = TagRx.Match(t ?? "");
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            return name;
        }
        private bool _loaded;
        private int _lastMapId = -2;

        public MapPage()
        {
            InitializeComponent();
        }

        private void MapPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadAsync();
        }

        private bool _loading;

        /// <summary>
        /// 由 MainWindow 的 3 秒轮询驱动：坐标跟着走，换图了才重拉列表
        /// </summary>
        public void OnPing(int mapId, string mapName, int px, int py)
        {
            if (mapId <= 0) return;
            if (!IsVisible) return;   // 没切到本页就不用管

            MapNameText.Text = $"当前位置：{(mapName.Length > 0 ? mapName : "未知")} (id：{mapId})";
            PosText.Text = $"坐标：{px},{py}";

            if (mapId != _lastMapId && !_loading) _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;
            try
            {
                if (!App.Host.Connected)
                {
                    var msg = "[!] 桥未连接，地图表取不到";
                    Log?.Invoke(msg);
                    Tip?.Invoke(msg, Tone.Bad);
                    return;
                }

                try
                {
                    var p = await CallAsync("map.info");

                    var mapId = p.GetProperty("mapId").GetInt32();
                    var mapName = p.TryGetProperty("mapName", out var n) ? n.GetString() ?? "" : "";
                    var px = p.GetProperty("px").GetInt32();
                    var py = p.GetProperty("py").GetInt32();

                    MapNameText.Text = $"当前位置：{(mapName.Length > 0 ? mapName : "未知")} (id：{mapId})";
                    PosText.Text = $"坐标：{px},{py}";
                    MapIdInput.Text = mapId.ToString();
                    _lastMapId = mapId;

                    var list = new List<EventRow>();
                    if (p.TryGetProperty("events", out var arr))
                    {
                        foreach (var el in arr.EnumerateArray())
                        {
                            list.Add(new EventRow
                            {
                                Id = el.GetProperty("id").GetInt32(),
                                Name = TagName(
                                    el.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "",
                                    el.TryGetProperty("texts", out var tx)
                                        ? tx.EnumerateArray().Select(x => x.GetString() ?? "")
                                        : Enumerable.Empty<string>()),
                                Chara = el.TryGetProperty("chara", out var ch) ? ch.GetString() ?? "" : "",
                                X = el.GetProperty("x").GetInt32(),
                                Y = el.GetProperty("y").GetInt32(),
                                Trigger = el.TryGetProperty("trigger", out var tg) ? tg.GetInt32() : -1
                            });
                        }
                    }

                    _events = list;
                    _view = CollectionViewSource.GetDefaultView(_events);
                    EventList.ItemsSource = _view;
                    _loaded = true;
                    Log?.Invoke($"[地图] {mapName} ({mapId}) 共 {list.Count} 个可见事件");
                    ApplyFilter();
                }
                catch (Exception ex)
                {
                    var msg = "[!] 取地图信息失败：" + ex.Message;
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
                    var r = (EventRow)o;
                    return r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || r.Chara.Contains(q, StringComparison.OrdinalIgnoreCase);
                });
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Clear();

        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

        private void EventList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 选中就把坐标带到下面的跳转栏，「指令」不再用按钮，双击列表直接看
            if (EventList.SelectedItem is EventRow r)
            {
                XInput.Text = r.X.ToString();
                YInput.Text = r.Y.ToString();
            }
        }

        private async void Goto_Click(object sender, RoutedEventArgs e) => await GotoAsync();

        private async Task GotoAsync()
        {
            if (!int.TryParse(MapIdInput.Text.Trim(), out var mapId) || mapId <= 0)
            {
                Tip?.Invoke("地图编号要填正整数", Tone.Warn);
                return;
            }

            if (!int.TryParse(XInput.Text.Trim(), out var x) || x < 0 ||
                !int.TryParse(YInput.Text.Trim(), out var y) || y < 0)
            {
                Tip?.Invoke("X / Y 要填 0 或正整数", Tone.Warn);
                return;
            }

            try
            {
                var p = await CallAsync("map.goto", $"{{\"mapId\":{mapId},\"x\":{x},\"y\":{y}}}");
                var lx = p.TryGetProperty("landX", out var a) ? a.GetInt32() : x;
                var ly = p.TryGetProperty("landY", out var b) ? b.GetInt32() : y;
                Log?.Invoke($"[跳转] 预约到地图 {mapId}，落地 ({lx},{ly})");

                // reserveTransfer 只是预约，等它真的切完图再重拉一次
                await Task.Delay(1500);
                _loaded = false;
                await LoadAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 跳转失败：" + ex.Message;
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

        // ===== 指令详情 =====

        private int _detailEventId = -1;

        private void EventList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _ = OpenDetailAsync();

        private async Task OpenDetailAsync()
        {
            if (EventList.SelectedItem is not EventRow r) return;
            await ShowDetailAsync(r.Id);
        }

        private async Task ShowDetailAsync(int id)
        {
            if (!App.Host.Connected)
            {
                var msg = "[!] 桥未连接，指令取不到";
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
                return;
            }

            try
            {
                var p = await CallAsync("event.pages", $"{{\"id\":{id}}}");

                var name = p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

                // 列表和详情用同一套取名规则：正文里第一个 <名字> 优先
                var texts = new List<string>();
                if (p.TryGetProperty("pages", out var pgs))
                {
                    foreach (var pg0 in pgs.EnumerateArray())
                    {
                        if (!pg0.TryGetProperty("list", out var lst0)) continue;
                        foreach (var c0 in lst0.EnumerateArray())
                        {
                            if (!c0.TryGetProperty("code", out var code0) || code0.GetInt32() != 401) continue;
                            if (!c0.TryGetProperty("parameters", out var ps0)) continue;
                            var first = ps0.EnumerateArray().FirstOrDefault();
                            if (first.ValueKind == JsonValueKind.String) texts.Add(first.GetString() ?? "");
                        }
                    }
                }
                name = TagName(name, texts);
                var x = p.TryGetProperty("x", out var xe) ? xe.GetInt32() : -1;
                var y = p.TryGetProperty("y", out var ye) ? ye.GetInt32() : -1;

                DetailTitle.Text = $"{(name.Length > 0 ? name : "(未命名)")}  (id {id})  @ {x},{y}";
                _detailEventId = id;

                var lines = new List<CmdLine>();

                if (p.TryGetProperty("pages", out var pages))
                {
                    var pi = 0;
                    foreach (var pg in pages.EnumerateArray())
                    {
                        pi++;
                        var trigger = pg.TryGetProperty("trigger", out var tg) ? tg.GetInt64() : -1;
                        var cond = pg.TryGetProperty("cond", out var cd) ? cd : default;

                        lines.Add(EventCommand.Section(
                            $"第 {pi} 页  ·  {EventCommand.DescribeTrigger(trigger)}  ·  条件：{EventCommand.DescribeConditions(cond)}"));

                        if (pg.TryGetProperty("list", out var lst))
                        {
                            if (lst.GetArrayLength() == 0)
                            {
                                lines.Add(new CmdLine
                                {
                                    Text = "（这一页没有指令）",
                                    IndentMargin = new Thickness(0, 2, 0, 2)
                                });
                            }
                            else
                            {
                                foreach (var c in lst.EnumerateArray())
                                {
                                    var code = c.TryGetProperty("code", out var co) ? co.GetInt64() : -1;
                                    var indent = c.TryGetProperty("indent", out var ie) ? ie.GetInt32() : 0;
                                    var prm = c.TryGetProperty("params", out var pp) ? pp : default;
                                    lines.Add(EventCommand.Translate(code, prm, indent));
                                }
                            }
                        }
                    }
                }

                RenderDocument(lines);

                ListPane.Visibility = Visibility.Collapsed;
                DetailPane.Visibility = Visibility.Visible;

                Log?.Invoke($"[指令] 事件 {id} 共 {lines.Count} 行");
            }
            catch (Exception ex)
            {
                var msg = "[!] 取指令失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        /// <summary>
        /// 把指令清单灌进只读富文本框。缩进用前导空格表示（不是 Margin），
        /// 这样选中复制出去的时候缩进还在。
        /// </summary>
        private void RenderDocument(List<CmdLine> lines)
        {
            var dim = TryFindResource("FgDim") as Brush ?? Brushes.Gray;
            var fg = TryFindResource("Fg") as Brush ?? Brushes.White;
            var script = new SolidColorBrush(Color.FromRgb(0xE8, 0xB7, 0x5C));

            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                FontSize = 11.5
            };

            foreach (var l in lines)
            {
                var indent = (int)Math.Round(l.IndentMargin.Left / 14);
                var text = new string(' ', Math.Max(0, indent) * 2) + l.Text;

                var run = new Run(text)
                {
                    Foreground = l.IsScript ? script : (l.IsSection || l.IsPlain ? fg : dim)
                };
                if (l.IsSection) run.FontWeight = FontWeights.SemiBold;

                var p = new Paragraph { Margin = new Thickness(0, l.IndentMargin.Top, 0, l.IndentMargin.Bottom) };
                p.Inlines.Add(run);
                doc.Blocks.Add(p);
            }

            DetailBox.Document = doc;
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            DetailPane.Visibility = Visibility.Collapsed;
            ListPane.Visibility = Visibility.Visible;
            EventList.Focus();
        }

        private void DetailRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_detailEventId > 0) _ = ShowDetailAsync(_detailEventId);
        }

        private void NumberOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsDigit);
        }
    }
}
