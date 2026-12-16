using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 宝宝详情：属性、核心技能、被动技能。
    /// 属性和技能都直接改游戏内存里的实例，改完立刻生效（界面要重开宝宝菜单才刷）。
    /// </summary>
    public partial class BabyDetailWindow : Window
    {
        // 实测 19 点没事，20 点（20.024）面板直接崩：被动图标画不出来、点数读回 0、_skills 被清空
        public const int SkillCap = 19;

        public Func<int, BitmapSource?>? IconLoader { get; set; }

        /// <summary>往主窗口日志里丢一行（可选），改宝宝装备数值时会用</summary>
        public Action<string>? Log { get; set; }

        public Func<List<int>, int, Task<int>>? AddSkillsAsync { get; set; }
        public Func<int, Task<int>>? RemoveSkillAsync { get; set; }
        public Func<Task<int>>? ClearSkillsAsync { get; set; }
        public Func<Task>? ReloadAsync { get; set; }
        /// <summary>由调用方注入：把这只宝宝所有工具改动还原回去，返回还原项数</summary>
        public Func<Task<int>>? ResetParamsAsync { get; set; }

        private int _actorId;
        private bool _busy;
        private int _points;      // 剩余可学点数，就是 BBLeranCount 的整数部分
        private int _skillCount;  // 已学被动数，改点数时刷新统计文案用

        public BabyDetailWindow()
        {
            InitializeComponent();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
        }

        // ---------------- 填充 --------------

        public void Fill(JsonElement d)
        {
            string S(string k)
            {
                if (!d.TryGetProperty(k, out var v) || v.ValueKind == JsonValueKind.Null) return "";
                return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
            }
            int I(string k)
            {
                if (!d.TryGetProperty(k, out var v)) return 0;
                if (v.ValueKind == JsonValueKind.Number) return (int)Math.Round(v.GetDouble());
                if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var n)) return (int)Math.Round(n);
                return 0;
            }
            _actorId = I("actorId");

            NameText.Text = S("name");
            GoldText.Visibility = d.TryGetProperty("gold", out var g) && g.ValueKind == JsonValueKind.True
                ? Visibility.Visible : Visibility.Collapsed;
            MutText.Visibility = d.TryGetProperty("mutate", out var mu) && mu.ValueKind == JsonValueKind.True
                ? Visibility.Visible : Visibility.Collapsed;

            var lv = I("level");
            SubText.Text = $"Lv{lv}   模板 #{I("tplId")}";
            var exp = I("exp");
            var next = I("nextExp");
            ExpText.Text = next > 0 ? $"{exp:N0} / {next:N0}" : "—";
            var ratio = next > 0 ? Math.Clamp((double)exp / next, 0, 1) : 0;
            ExpPct.Text = next > 0 ? (ratio * 100).ToString("0.#") + "%" : "";
            ExpFill.Width = new GridLength(ratio, GridUnitType.Star);
            ExpRest.Width = new GridLength(1 - ratio, GridUnitType.Star);

            // ---- 属性 ----
            // 只做 2~7：0/1 是最大HP、最大MP，宝宝的 mhp/mmp 恒为 1/0，不吃 _paramPlus，改了也没用
            var names = new[] { "物理攻击", "物理防御", "魔法攻击", "魔法防御", "速度", "治疗效果" };
            var values = new double[8];
            var plus = new double[8];
            if (d.TryGetProperty("params", out var pa) && pa.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var el in pa.EnumerateArray())
                {
                    if (i >= 8) break;
                    values[i++] = el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
                }
            }
            if (d.TryGetProperty("paramPlus", out var pp) && pp.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var el in pp.EnumerateArray())
                {
                    if (i >= 8) break;
                    plus[i++] = el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
                }
            }

            var rows = new List<ParamRow>(6);
            var shade = Paint.Zebra;
            shade.Freeze();
            var none = Brushes.Transparent;
            for (var i = 2; i < 8; i++)
            {
                var v = Math.Round(values[i]);
                rows.Add(new ParamRow
                {
                    Index = i,
                    Name = names[i - 2],
                    Value = ((int)v).ToString(),
                    Input = ((int)v).ToString(),
                    Shade = ((i - 2) / 2) % 2 == 1 ? shade : none
                });
            }
            ParamList.ItemsSource = rows;

            // 成长值不在 bb.detail 里，得多跑一趟让游戏把它吐出来
            _ = LoadGrowAsync();

            // ---- 装备 ----
            // 宝宝穿的是副本实例，槽里有啥就列啥；空槽也占一格，别让上下槽位错位
            var eqs = new List<BabyEquipRow>();
            if (d.TryGetProperty("equips", out var eqArr) && eqArr.ValueKind == JsonValueKind.Array)
            {
                var slotNo = 0;
                foreach (var el in eqArr.EnumerateArray())
                {
                    var typeName = el.TryGetProperty("type", out var tyEl) && tyEl.ValueKind == JsonValueKind.String
                        ? tyEl.GetString() ?? "" : "";
                    var itemName = el.TryGetProperty("name", out var nmEl) && nmEl.ValueKind == JsonValueKind.String
                        ? nmEl.GetString() ?? "" : "";
                    var qc = el.TryGetProperty("qc", out var qcEl) && qcEl.ValueKind == JsonValueKind.String
                        ? qcEl.GetString() ?? "" : "";
                    var iid = el.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
                        ? idEl.GetInt32() : 0;
                    var hasItem = iid > 0 && itemName.Length > 0;

                    eqs.Add(new BabyEquipRow
                    {
                        SlotIndex = slotNo,
                        Slot = typeName.Length > 0 ? typeName : $"槽位 {slotNo}",
                        Item = hasItem ? itemName : "空",
                        Id = hasItem ? iid : 0,
                        Kind = el.TryGetProperty("kind", out var kdEl) && kdEl.ValueKind == JsonValueKind.String
                            ? kdEl.GetString() ?? "" : "",
                        IconIndex = hasItem && el.TryGetProperty("ic", out var icEl) && icEl.ValueKind == JsonValueKind.Number
                            ? icEl.GetInt32() : -1,
                        ItemBrush = hasItem
                            ? (qc.Length > 0 ? SkillCatalog.BrushOf(qc) : ActorRow.FgBrush)
                            : ActorRow.DimBrush,
                        Shade = slotNo % 2 == 1 ? shade : none
                    });
                    slotNo++;
                }
            }
            EquipList.ItemsSource = eqs;
            EquipEmptyText.Visibility = eqs.Count(x => x.Id > 0) == 0 ? Visibility.Visible : Visibility.Collapsed;

            // ---- 核心技能 ----
            CoreList.Children.Clear();
            if (d.TryGetProperty("core", out var coreArr) && coreArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in coreArr.EnumerateArray())
                {
                    var box = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 0) };
                    var img = new Image
                    {
                        Width = 22, Height = 22,
                        Source = IconLoader?.Invoke(c.TryGetProperty("icon", out var ic) ? ic.GetInt32() : -1)
                    };
                    var label = new TextBlock
                    {
                        Text = c.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "",
                        FontSize = 12,
                        Foreground = Paint.TextTitle,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 0, 0)
                    };
                    var tag = new TextBlock
                    {
                        Text = c.TryGetProperty("desc", out var ds) ? (ds.GetString() ?? "").Split('/')[0] : "",
                        FontSize = 10,
                        Foreground = Paint.TextDim,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 0, 0)
                    };
                    box.Children.Add(img);
                    box.Children.Add(label);
                    box.Children.Add(tag);
                    CoreList.Children.Add(box);
                }
            }
            if (CoreList.Children.Count == 0)
                CoreList.Children.Add(new TextBlock
                {
                    Text = "—",
                    FontSize = 11,
                    Foreground = Paint.TextMute
                });

            // ---- 被动技能 ----
            var items = new List<SkillItem>();
            if (d.TryGetProperty("skills", out var skArr) && skArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in skArr.EnumerateArray())
                {
                    var note = s.TryGetProperty("note", out var nt) ? nt.GetString() ?? "" : "";
                    var eff = BbSkillText.Effect(note);
                    var ds = s.TryGetProperty("desc", out var d2) ? d2.GetString() ?? "" : "";
                    items.Add(new SkillItem
                    {
                        Id = s.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0,
                        Name = s.TryGetProperty("name", out var n2) ? n2.GetString() ?? "" : "",
                        Note = note,
                        // 效果优先：note 里那句「效果:xxx」才是真加成，description 全是通用废话
                        Desc = (eff.Length > 0 ? eff : ds).Replace(" / ", "\n"),
                        Icon = IconLoader?.Invoke(s.TryGetProperty("icon", out var ic2) ? ic2.GetInt32() : -1)
                    });
                }
            }
            SkillList.ItemsSource = items;
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var learn = I("learn");
            _skillCount = items.Count;
            _points = learn;
            PointText.Text = _points.ToString();
            UpdatePointButtons();
            UpdateSkillCountText();
            TipText.Text = d.TryGetProperty("bbdText", out var bt) && (bt.GetString() ?? "").Length > 0
                ? "BBBD：" + bt.GetString()
                : "";

            // 有没有我们改过的项：没有就灰掉还原按钮，旁边写「没有改动」
            var hasEdits = BbParamEditStore.Load().HasAny(_actorId);
            ParamResetBtn.IsEnabled = hasEdits && ResetParamsAsync is not null;
            ParamResetHint.Text = hasEdits ? "" : "没有改动";
        }

        // ---------------- 操作 --------------

        private void UpdateSkillCountText()
        {
            SkillCountText.Text = $"已学 {_skillCount} 个 · 剩余 {_points} 点";
        }

        private void UpdatePointButtons()
        {
            PointMinusBtn.IsEnabled = !_busy && _points > 0;
            PointPlusBtn.IsEnabled = !_busy && _points < SkillCap;
        }

        private async void PointMinus_Click(object sender, RoutedEventArgs e)
        {
            await ApplyPointAsync(_points - 1);
        }

        private async void PointPlus_Click(object sender, RoutedEventArgs e)
        {
            await ApplyPointAsync(_points + 1);
        }

        /// <summary>写点数：存值 = 点数 × 1.0012，只走 +/-，没有手输口子</summary>
        private async Task ApplyPointAsync(int v)
        {
            if (_busy) return;
            if (v < 0 || v > SkillCap) return;

            _busy = true;
            UpdatePointButtons();
            try
            {
                var text = await App.Host.SendCommandAsync("bb.point.set",
                    $"{{\"id\":{_actorId},\"point\":{v}}}", quiet: true);
                if (!text.StartsWith("[ok] ")) throw new Exception(text);

                _points = v;
                PointText.Text = _points.ToString();
                UpdateSkillCountText();
                TipText.Text = $"技能点 → {v}";
            }
            catch (Exception ex)
            {
                TipText.Text = "改技能点失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
                UpdatePointButtons();
            }
        }

        private async void ParamMinus_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not ParamRow r) return;
            if (!int.TryParse(r.Value, out var cur)) return;
            await ApplyParamValueAsync(r, cur - 1);
        }

        private async void ParamPlus_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not ParamRow r) return;
            if (!int.TryParse(r.Value, out var cur)) return;
            await ApplyParamValueAsync(r, cur + 1);
        }

        private async void ParamApply_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not ParamRow r) return;
            if (!int.TryParse(r.Input.Trim(), out var v) || v < 0)
            {
                TipText.Text = "要填 0 或正整数";
                return;
            }
            await ApplyParamValueAsync(r, v);
        }

        private async Task ApplyParamValueAsync(ParamRow r, int v)
        {
            if (v < 0) v = 0;
            if (!int.TryParse(r.Value, out var before)) before = 0;
            if (v == before) return;

            _busy = true;
            try
            {
                var text = await App.Host.SendCommandAsync("bb.param.set",
                    $"{{\"id\":{_actorId},\"index\":{r.Index},\"value\":{v}}}", quiet: true);
                if (!text.StartsWith("[ok] ")) throw new Exception(text);

                // 记账：before/after 都用游戏回读的 param 值，方便「还原改动」和判断冲突
                using (var doc = JsonDocument.Parse(text.Substring("[ok] ".Length)))
                {
                    var root = doc.RootElement;
                    var b = root.TryGetProperty("before", out var bEl) && bEl.ValueKind == JsonValueKind.Number
                        ? bEl.GetDouble() : before;
                    var af = root.TryGetProperty("value", out var aEl) && aEl.ValueKind == JsonValueKind.Number
                        ? aEl.GetDouble() : v;
                    var store = BbParamEditStore.Load();
                    store.RecordWrite(_actorId, r.Index, b, af);
                    store.Save();
                }

                TipText.Text = $"{r.Name} → {v}";
                if (ReloadAsync is not null) await ReloadAsync();
            }
            catch (Exception ex)
            {
                TipText.Text = "改属性失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        // ---------------- 成长值 --------------
        // 面板上属性后面那个黄括号，存的是实例上的 _BBLevelUp。
        // 它只在升级那一下参与计算，改完当前数值不会跟着动，这点得提前说清楚。

        // 下标是 _BBLevelUp 里的位置，0/1 是最大 HP/MP（宝宝恒为 0，不参与，不露）。
        // 6/7 这两项游戏是错开挂的：值读 param(6) 速度 / param(7) 治疗效率，
        // 成长却是 _BBLevelUp(7) → 速度、_BBLevelUp(6) → 治疗效率。照面板顺序摆。
        private static readonly (int Idx, string Name)[] GrowSlots =
        {
            (2, "物理攻击"),
            (3, "物理防御"),
            (4, "魔法攻击"),
            (5, "魔法防御"),
            (6, "治疗效率"),
            (7, "速度"),
        };

        private static string FmtGrow(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private async Task LoadGrowAsync()
        {
            if (_actorId <= 0)
            {
                GrowEmptyText.Text = "没读到宝宝 id";
                GrowEmptyText.Visibility = Visibility.Visible;
                return;
            }

            try
            {
                // console.eval 是 probe 里现成的命令，不用为此重启游戏
                var code = "(function(){var a=$gameActors._data[" + _actorId + "];"
                         + "if(!a||!a._BBLevelUp)return null;"
                         + "return JSON.stringify(a._BBLevelUp);})()";
                var text = await App.Host.SendCommandAsync("console.eval",
                    JsonSerializer.Serialize(new { code }), quiet: true);
                if (!text.StartsWith("[ok] ")) throw new Exception(text);

                double[]? lv = null;
                using (var outer = JsonDocument.Parse(text.Substring("[ok] ".Length)))
                {
                    if (outer.RootElement.TryGetProperty("value", out var vEl)
                        && vEl.ValueKind == JsonValueKind.String)
                    {
                        var raw = vEl.GetString();
                        if (!string.IsNullOrEmpty(raw) && raw != "null")
                        {
                            using var inner = JsonDocument.Parse(raw);
                            if (inner.RootElement.ValueKind == JsonValueKind.Array)
                            {
                                lv = new double[inner.RootElement.GetArrayLength()];
                                var i = 0;
                                foreach (var el in inner.RootElement.EnumerateArray())
                                    lv[i++] = el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
                            }
                        }
                    }
                }

                if (lv is null || lv.Length < 8)
                {
                    GrowEmptyText.Text = "游戏里没这个字段（不是宝宝？）";
                    GrowEmptyText.Visibility = Visibility.Visible;
                    return;
                }

                var rows = new List<GrowRow>(GrowSlots.Length);
                var shade = Paint.Zebra;
                shade.Freeze();
                var none = Brushes.Transparent;
                for (var i = 0; i < GrowSlots.Length; i++)
                {
                    var (idx, name) = GrowSlots[i];
                    var txt = FmtGrow(lv[idx]);
                    rows.Add(new GrowRow
                    {
                        Index = idx,
                        Name = name,
                        Value = txt,
                        Input = txt,
                        Shade = i / 2 % 2 == 1 ? shade : none
                    });
                }

                GrowList.ItemsSource = rows;
                GrowEmptyText.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                GrowEmptyText.Text = "读成长值失败：" + ex.Message;
                GrowEmptyText.Visibility = Visibility.Visible;
            }
        }

        private async void GrowMinus_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not GrowRow r) return;
            if (!double.TryParse(r.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cur)) return;
            await ApplyGrowValueAsync(r, cur - 0.1);
        }

        private async void GrowPlus_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not GrowRow r) return;
            if (!double.TryParse(r.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cur)) return;
            await ApplyGrowValueAsync(r, cur + 0.1);
        }

        private async void GrowApply_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not GrowRow r) return;
            if (!double.TryParse(r.Input.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0)
            {
                TipText.Text = "成长值要填 0 或正数";
                return;
            }
            await ApplyGrowValueAsync(r, v);
        }

        private async Task ApplyGrowValueAsync(GrowRow r, double v)
        {
            if (v < 0) v = 0;
            if (double.TryParse(r.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var before)
                && Math.Abs(v - before) < 0.0001) return;

            _busy = true;
            try
            {
                var lit = FmtGrow(v);
                var code = "(function(){var a=$gameActors._data[" + _actorId + "];"
                         + "if(!a||!a._BBLevelUp)throw new Error(\"这只没有 _BBLevelUp\");"
                         + "a._BBLevelUp[" + r.Index + "]=" + lit + ";"
                         + "return JSON.stringify(a._BBLevelUp);})()";
                var text = await App.Host.SendCommandAsync("console.eval",
                    JsonSerializer.Serialize(new { code }), quiet: true);
                if (!text.StartsWith("[ok] ")) throw new Exception(text);

                r.Value = lit;
                r.Input = lit;
                // 行对象是普通类、不做属性通知，直接重画列表
                GrowList.Items.Refresh();

                TipText.Text = $"{r.Name}成长 → {lit}（升级后才体现）";
            }
            catch (Exception ex)
            {
                TipText.Text = "改成长值失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        private async void ParamReset_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || ResetParamsAsync is null) return;

            _busy = true;
            ParamResetBtn.IsEnabled = false;
            try
            {
                var n = await ResetParamsAsync();
                ParamResetHint.Text = n > 0 ? "" : "没有改动";
                TipText.Text = n > 0 ? $"已还原 {n} 项" : "没有可还原的改动";
                if (ReloadAsync is not null) await ReloadAsync();
            }
            catch (Exception ex)
            {
                TipText.Text = "还原失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        private async void SkillDel_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || sender is not Button btn || btn.Tag is not SkillItem it) return;
            if (RemoveSkillAsync is null || ReloadAsync is null) return;

            _busy = true;
            try
            {
                var n = await RemoveSkillAsync(it.Id);
                TipText.Text = n > 0 ? $"已移除 {it.Name}" : "这个技能不在临时列表里";
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                TipText.Text = "移除失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        private async void SkillClear_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || ClearSkillsAsync is null || ReloadAsync is null) return;
            if (MessageBox.Show("清空后这只宝宝的被动技能全部清掉，空格子会退回。继续？",
                    "一键清空", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;

            _busy = true;
            try
            {
                var n = await ClearSkillsAsync();
                TipText.Text = $"已清空 {n} 个技能";
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                TipText.Text = "清空失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        // ---------------- 装备 --------------

        // 单击有装备的格子开详情；空槽不开窗，省得点出一堆报错
        private void EquipList_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount != 1) return;

            var row = FindEquipRow(e.OriginalSource as DependencyObject);
            if (row is null || row.Id <= 0) return;

            var win = new EquipDetailWindow(_actorId, row.SlotIndex, Log) { Owner = this };
            win.ShowDialog();

            // 改过数值就把整窗重拉一遍：装备加成会算进属性，属性行得跟着变
            if (win.Changed && ReloadAsync is not null) _ = ReloadAsync();
        }

        private static BabyEquipRow? FindEquipRow(DependencyObject? d)
        {
            while (d is not null)
            {
                if (d is FrameworkElement fe && fe.DataContext is BabyEquipRow r) return r;
                d = VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        private async void SkillAdd_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || AddSkillsAsync is null) return;

            try
            {
                var text = await App.Host.SendCommandAsync("bb.skill.pool", "{}", quiet: true);
                if (!text.StartsWith("[ok] ")) throw new Exception(text);
                using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
                var root = doc.RootElement;

                var pool = new List<BabySkillEntry>();
                var owned = new HashSet<int>();
                if (root.TryGetProperty("entries", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        pool.Add(new BabySkillEntry
                        {
                            Id = el.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0,
                            Name = el.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "",
                            Note = el.TryGetProperty("note", out var nEl) ? nEl.GetString() ?? "" : "",
                            IconIndex = el.TryGetProperty("icon", out var ic) ? ic.GetInt32() : -1
                        });
                    }
                }
                if (SkillList.ItemsSource is IEnumerable<SkillItem> cur)
                    foreach (var s in cur) owned.Add(s.Id);

                var picker = new BabySkillPickerWindow(pool, IconLoader, owned);
                // cap 传 0 = 不限制，加多少自己控制
                picker.AddAsync = ids => AddSkillsAsync(ids, 0);
                picker.Owner = this;
                picker.ShowDialog();

                if (picker.AnyAdded && ReloadAsync is not null) await ReloadAsync();
            }
            catch (Exception ex)
            {
                TipText.Text = "取技能池失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        // ---------------- 拖动 / 关闭 --------------

        private void Head_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        // ---------------- 行数据 --------------

        public sealed class BabyEquipRow
        {
            /// <summary>对应 _equips 的下标，开详情要用</summary>
            public int SlotIndex { get; init; }
            public string Slot { get; init; } = "";
            public string Item { get; init; } = "";
            /// <summary>副本 id（0 = 空槽）</summary>
            public int Id { get; init; }
            public string Kind { get; init; } = "";
            public int IconIndex { get; init; } = -1;
            public BitmapSource? Icon => GameIcons.Get(IconIndex);
            public Cursor Cursor => Id > 0 ? Cursors.Hand : Cursors.Arrow;
            public Brush ItemBrush { get; init; } = ActorRow.FgBrush;
            public Brush Shade { get; init; } = Brushes.Transparent;
        }

        public sealed class ParamRow
        {
            public int Index { get; init; }
            public string Name { get; init; } = "";
            public string Value { get; init; } = "";
            public string PlusText { get; init; } = "";
            public Brush Shade { get; init; } = Brushes.Transparent;
            public string Input { get; set; } = "";
        }

        /// <summary>成长值那一行。跟 ParamRow 长得一样，区别是写的是 _BBLevelUp 而不是 _paramPlus</summary>
        public sealed class GrowRow
        {
            public int Index { get; init; }
            public string Name { get; init; } = "";
            public string Value { get; set; } = "";
            public Brush Shade { get; init; } = Brushes.Transparent;
            public string Input { get; set; } = "";
        }

        public sealed class SkillItem
        {
            public int Id { get; init; }
            public string Name { get; init; } = "";
            public string Desc { get; init; } = "";
            /// <summary>原始 note，品质等派生字段都从它算</summary>
            public string Note { get; init; } = "";
            public int Quality => BbSkillText.Quality(Note);
            public string QualityText => BbSkillText.QualityText(Quality);
            public Brush QualityBrush => BbSkillText.QualityBrush(Quality);
            public Visibility QualityVisibility => BbSkillText.QualityVisible(Quality);
            public string IdText => "#" + Id;
            public BitmapSource? Icon { get; init; }
        }
    }
}
