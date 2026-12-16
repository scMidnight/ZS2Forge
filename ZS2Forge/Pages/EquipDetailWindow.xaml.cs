using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 装备详情（副本）弹窗：展示八项基础参数并可改，描述按行渲染（保留换行 + \c[n] 行内配色）。
    /// 数据走 equip.detail，写入走 equip.set；改完立刻生效（游戏没有缓存）。
    /// 角色详情装备 tab 双击槽位、模板弹窗双击行都可以复用它。
    /// </summary>
    public partial class EquipDetailWindow : Window
    {
        private readonly string _kind = "";
        private readonly int _id;
        private readonly Action<string>? _log;

        // 宝宝槽模式：宝宝身上穿的是独立副本实例，存在 _equips 里，不能拿去 $dataArmors 查表
        private readonly bool _bbMode;
        private readonly int _bbActorId;
        private readonly int _bbSlot;
        private readonly TextBox[] _boxes = new TextBox[EquipParams.Count];
        private int[] _orig = new int[EquipParams.Count];
        private int _slotOrig;
        private int _slotMax;
        private bool _busy;

        // 改完数字先攒着，120 毫秒内没有新动作为止，再一次性写进去
        private readonly DispatcherTimer _writeTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
        private bool _writeAgain;

        /// <summary>本次是否写入过（调用方可据此刷新界面）</summary>
        public bool Changed { get; private set; }

        public EquipDetailWindow(string kind, int id, Action<string>? log)
        {
            InitializeComponent();

            _kind = kind;
            _id = id;
            _log = log;

            BuildParamFields();

            _writeTimer.Tick += WriteTimer_Tick;
            PreviewKeyDown += OnKeyDown;
            Loaded += async (s, e) => await LoadAsync();
        }

        /// <summary>
        /// 宝宝身上某一个装备槽：按 actorId + slot 定位 _equips 里的副本实例。
        /// 只改数值，不换装；空槽直接由调用方挡住，别开窗。
        /// </summary>
        public EquipDetailWindow(int actorId, int slot, Action<string>? log)
        {
            InitializeComponent();

            _bbMode = true;
            _bbActorId = actorId;
            _bbSlot = slot;
            _log = log;

            BuildParamFields();

            _writeTimer.Tick += WriteTimer_Tick;
            PreviewKeyDown += OnKeyDown;
            Loaded += async (s, e) => await LoadAsync();
        }

        // ===== 界面搭建 =====

        // 展示顺序：同类成对排列（生命/魔法、物攻/魔攻、物防/魔防、速度/治疗）
        private static readonly int[] FieldOrder = { 0, 1, 2, 4, 3, 5, 6, 7 };

        private void BuildParamFields()
        {
            var zebra = Paint.Zebra2;
            zebra.Freeze();

            for (int slot = 0; slot < FieldOrder.Length; slot++)
            {
                var i = FieldOrder[slot];

                // 一行：名称  −  [数值]  ＋   （和角色属性页的属性行同构）
                var row = new Border
                {
                    Height = 26,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(0, 0, 0, 1),
                    Background = slot % 2 == 1 ? zebra : Brushes.Transparent
                };

                var cell = new Grid();
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                cell.Children.Add(new TextBlock
                {
                    Text = EquipParams.NameOf(i),
                    FontSize = 13,
                    Foreground = Paint.TextSoft,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var minus = new Button
                {
                    Content = "−",
                    Style = (Style)FindResource("MiniBtn"),
                    Tag = i,
                    Margin = new Thickness(0, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                minus.Click += ParamMinus_Click;
                Grid.SetColumn(minus, 1);
                cell.Children.Add(minus);

                var box = new TextBox
                {
                    Style = (Style)FindResource("ParamBox"),
                    Width = 56,
                    Height = 22,
                    Margin = new Thickness(4, 0, 4, 0),
                    Padding = new Thickness(4, 0, 4, 0),
                    FontSize = 12,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Right,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Background = Paint.FieldBg,
                    Foreground = Paint.FieldFg,
                    CaretBrush = Paint.FieldFg,
                    BorderBrush = Paint.FieldBorder,
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(box, 2);
                box.KeyDown += ParamBox_KeyDown;
                box.LostFocus += ParamBox_LostFocus;
                _boxes[i] = box;
                cell.Children.Add(box);

                var plus = new Button
                {
                    Content = "+",
                    Style = (Style)FindResource("MiniBtn"),
                    Tag = i,
                    VerticalAlignment = VerticalAlignment.Center
                };
                plus.Click += ParamPlus_Click;
                Grid.SetColumn(plus, 3);
                cell.Children.Add(plus);

                row.Child = cell;
                ParamsGrid.Children.Add(row);
            }
        }

        // 单格加减：改完框里的数直接排一次写入，不用再点按钮
        private void ParamMinus_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button b || b.Tag is not int i || i < 0 || i >= _boxes.Length) return;
            var v = int.TryParse((_boxes[i].Text ?? "").Trim(), out var n) ? n : 0;
            _boxes[i].Text = Math.Max(0, v - 1).ToString(CultureInfo.InvariantCulture);
            ScheduleWrite();
        }

        private void ParamPlus_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button b || b.Tag is not int i || i < 0 || i >= _boxes.Length) return;
            var v = int.TryParse((_boxes[i].Text ?? "").Trim(), out var n) ? n : 0;
            _boxes[i].Text = (v + 1).ToString(CultureInfo.InvariantCulture);
            ScheduleWrite();
        }

        // 框里手打的数：回车或者点到别处（失焦）就写
        private void ParamBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            ScheduleWrite();
        }

        private void ParamBox_LostFocus(object sender, RoutedEventArgs e) => ScheduleWrite();

        // ===== 读取 =====

        private async Task LoadAsync()
        {
            try
            {
                var p = _bbMode
                    ? await CallAsync("bb.equip.detail", $"{{\"id\":{_bbActorId},\"slot\":{_bbSlot}}}")
                    : await CallAsync("equip.detail", $"{{\"kind\":\"{_kind}\",\"id\":{_id}}}");

                var name = Str(p, "name");
                NameText.Text = name;
                NameText.Foreground = SkillCatalog.BrushOf(Str(p, "qc"));

                var q = Str(p, "q");
                var ty = Str(p, "ty");
                var lv = Int(p, "lv");
                var sl = Int(p, "sl");
                var sm = Int(p, "sm");
                var pr = Int(p, "pr");
                var b = Int(p, "b");

                var itemId = Int(p, "id");
                var meta = new List<string> { _bbMode ? $"槽 {_bbSlot + 1} · #{itemId}" : "#" + _id };
                if (q.Length > 0) meta.Add(q);
                if (ty.Length > 0) meta.Add(ty);
                if (lv > 0) meta.Add("等级 " + lv);
                if (sm > 0) meta.Add($"槽 {sl}/{sm}");
                if (pr > 0) meta.Add("价格 " + pr);
                if (b > 0) meta.Add("母版 #" + b);
                MetaText.Text = string.Join("  ·  ", meta);

                var ic = Int(p, "ic");
                IconImage.Source = GameIcons.Get(ic);

                if (p.TryGetProperty("p", out var pa) && pa.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var n in pa.EnumerateArray())
                    {
                        if (i >= EquipParams.Count) break;
                        _orig[i] = n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var v) ? v : 0;
                        _boxes[i].Text = _orig[i].ToString(CultureInfo.InvariantCulture);
                        i++;
                    }
                }

                RenderLines(p);

                _slotOrig = sl;
                // 不再按母版上限卡，想加多少加多少；真炸了自己负责
                _slotMax = int.MaxValue;
                SlotBox.Text = _slotOrig.ToString(CultureInfo.InvariantCulture);
                UpdateSlotButtons();

                StatusText.Text = "";
            }
            catch (Exception ex)
            {
                StatusText.Text = "读取失败：" + ex.Message;
                _log?.Invoke("[!] 装备详情读取失败：" + ex.Message);
            }
        }

        /// <summary>描述逐行渲染：先把 \c[n] 拆出来换色，再清掉其他控制符</summary>
        private void RenderLines(JsonElement p)
        {
            DescText.Inlines.Clear();
            if (!p.TryGetProperty("lines", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

            bool first = true;
            foreach (var row in arr.EnumerateArray())
            {
                var raw = Str(row, "t");
                if (raw.Length == 0) continue;
                var baseBrush = SkillCatalog.BrushOf(Str(row, "c"));

                if (!first) DescText.Inlines.Add(new Run("\n") { Foreground = baseBrush });
                first = false;

                AppendColored(raw, baseBrush);
            }
        }

        private static readonly Regex ColorCode = new(@"\\[cC]\[(\d+)\]", RegexOptions.Compiled);
        private static readonly Regex CtrlCode =
            new(@"\\[A-Za-z]+\[[^\]]*\]|\\[{}\\|.$!<>^]", RegexOptions.Compiled);

        private void AppendColored(string raw, Brush baseBrush)
        {
            var text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
            int pos = 0;
            var cur = baseBrush;

            foreach (Match m in ColorCode.Matches(text))
            {
                if (m.Index > pos)
                    AddRun(CtrlCode.Replace(text.Substring(pos, m.Index - pos), ""), cur);

                if (int.TryParse(m.Groups[1].Value, out var n)) cur = MvPalette.Get(n);
                pos = m.Index + m.Length;
            }
            if (pos < text.Length)
                AddRun(CtrlCode.Replace(text.Substring(pos), ""), cur);
        }

        private void AddRun(string s, Brush brush)
        {
            if (s.Length == 0) return;
            DescText.Inlines.Add(new Run(s) { Foreground = brush });
        }

        // ===== 强化槽：0 ~ 上限自由调 =====

        private int SlotInput()
            => int.TryParse((SlotBox.Text ?? "").Trim(), out var v) ? v : _slotOrig;

        private void UpdateSlotButtons()
        {
            var v = SlotInput();
            SlotMinus.IsEnabled = v > 0;
            SlotPlus.IsEnabled = v < _slotMax;
        }

        private void SlotBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateSlotButtons();

        private void SlotBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            ScheduleWrite();
        }

        private void SlotBox_LostFocus(object sender, RoutedEventArgs e) => ScheduleWrite();

        private void SlotMinus_Click(object sender, RoutedEventArgs e)
        {
            var v = Math.Max(0, SlotInput() - 1);
            SlotBox.Text = v.ToString(CultureInfo.InvariantCulture);
            ScheduleWrite();
        }

        private void SlotPlus_Click(object sender, RoutedEventArgs e)
        {
            var v = Math.Min(int.MaxValue - 1, SlotInput() + 1);
            SlotBox.Text = v.ToString(CultureInfo.InvariantCulture);
            ScheduleWrite();
        }

        // ===== 写入 =====

        private void ScheduleWrite()
        {
            _writeTimer.Stop();
            _writeTimer.Start();
        }

        private async void WriteTimer_Tick(object? sender, EventArgs e)
        {
            _writeTimer.Stop();
            await WriteNowAsync();
        }

        private async Task WriteNowAsync()
        {
            // 上一笔还在路上，先记一笔"等会儿再来一次"
            if (_busy)
            {
                _writeAgain = true;
                return;
            }

            var vals = new int[EquipParams.Count];
            for (int i = 0; i < vals.Length; i++)
            {
                if (!int.TryParse((_boxes[i].Text ?? "").Trim(), out vals[i]) || vals[i] < 0)
                {
                    StatusText.Text = $"{EquipParams.NameOf(i)} 要填 0 或正整数";
                    return;
                }
            }

            // 强化槽：填多少写多少，不再夹上限
            var slotWant = Math.Max(0, SlotInput());
            SlotBox.Text = slotWant.ToString(CultureInfo.InvariantCulture);

            _busy = true;
            try
            {
                var json = "[" + string.Join(",", vals) + "]";
                var p = _bbMode
                    ? await CallAsync("bb.equip.set",
                        $"{{\"id\":{_bbActorId},\"slot\":{_bbSlot},\"params\":{json},\"slots\":{slotWant}}}")
                    : await CallAsync("equip.set",
                        $"{{\"kind\":\"{_kind}\",\"id\":{_id},\"params\":{json},\"slots\":{slotWant}}}");

                if (p.TryGetProperty("p", out var pa) && pa.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var n in pa.EnumerateArray())
                    {
                        if (i >= vals.Length) break;
                        var real = n.TryGetInt32(out var v) ? v : vals[i];
                        _orig[i] = real;
                        _boxes[i].Text = real.ToString(CultureInfo.InvariantCulture);
                        i++;
                    }
                }

                if (p.TryGetProperty("sl", out var slEl) && slEl.TryGetInt32(out var slReal))
                {
                    _slotOrig = slReal;
                    SlotBox.Text = slReal.ToString(CultureInfo.InvariantCulture);
                    UpdateSlotButtons();
                }

                Changed = true;
                StatusText.Text = "已保存（游戏里立刻生效，存档才会留下）";
                _log?.Invoke(_bbMode
                    ? $"[宝宝装备] 槽 {_bbSlot + 1} 参数改为 [{json.Trim('[', ']')}]，强化槽 {_slotOrig}"
                    : $"[装备] #{_id} 参数改为 [{json.Trim('[', ']')}]，强化槽 {_slotOrig}");
            }
            catch (Exception ex)
            {
                StatusText.Text = "写入失败：" + ex.Message;
                _log?.Invoke("[!] 改装备参数失败：" + ex.Message);
            }
            finally
            {
                _busy = false;
                if (_writeAgain)
                {
                    _writeAgain = false;
                    ScheduleWrite();
                }
            }
        }

        // ===== 杂项 =====

        private static async Task<JsonElement> CallAsync(string type, string argsJson)
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }

        private static string Str(JsonElement el, string key) =>
            el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";

        private static int Int(JsonElement el, string key)
            => el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
                && v.TryGetInt32(out var n) ? n : 0;

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) CloseSafely();
        }

        private void Head_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => CloseSafely();

        private void CloseSafely()
        {
            // 关窗前把攒着还没发的那笔补上，别让手输的值丢了
            if (_writeTimer.IsEnabled)
            {
                _writeTimer.Stop();
                _ = WriteNowAsync();
            }
            Close();
        }
    }
}
