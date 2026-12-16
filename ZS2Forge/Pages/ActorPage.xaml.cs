using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    public partial class ActorPage : UserControl
    {
        /// <summary>MainWindow 构造时注入，页面自己够不着 AppendLog</summary>
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }
        /// <summary>返回游戏主程序路径，用来拼 www\img 找图</summary>
        public Func<string>? GetGameExe { get; set; }

        private List<ActorRow> _rows = new();
        private ICollectionView? _view;
        private bool _loaded;

        private int _leaderId;      // _actors[0]，存入仓库时要保护
        private int _freeSlots;     // 战位空槽数，上战按钮靠它判断

        // ---- 图片：图集解一次存着，之后只裁格子 ----
        private string? _gameRoot;
        private const int FaceSheetCap = 8;   // 头像整张最多留 8 张，一张解码 0.63MB
        private readonly Dictionary<string, BitmapSource?> _faceSheets = new();
        private readonly LinkedList<string> _faceLru = new();   // 越靠队尾越新，淘汰时从队头扔

        public ActorPage()
        {
            InitializeComponent();
        }

        private void ActorPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadAsync();
        }

        /// <summary>外部触发重新拉一次（例如图片缓存刚导好）。</summary>
        public Task ReloadAsync() => LoadAsync();

        private static async Task<JsonElement> CallAsync(string type, string argsJson = "{}")
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }

        private async Task LoadAsync()
        {
            if (!App.Host.Connected)
            {
                var msg = "[!] 桥未连接，角色名册取不到";
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
                return;
            }

            _loaded = true;

            try
            {
                var p = await CallAsync("actor.roster");
                if (!p.TryGetProperty("entries", out var arr)) return;

                var list = new List<ActorRow>(arr.GetArrayLength());
                int team = 0, save = 0;

                foreach (var el in arr.EnumerateArray())
                {
                    var id = el.GetProperty("id").GetInt32();
                    var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var nickname = el.TryGetProperty("nickname", out var nk) ? nk.GetString() ?? "" : "";
                    var quality = el.TryGetProperty("quality", out var q) ? q.GetInt32() : 0;
                    var level = el.TryGetProperty("level", out var lv) ? lv.GetInt32() : 1;
                    var owned = el.TryGetProperty("owned", out var o) && o.GetBoolean();
                    var inTeam = el.TryGetProperty("inTeam", out var t) && t.GetBoolean();
                    var battling = el.TryGetProperty("battling", out var b) && b.GetBoolean();
                    var inSave = el.TryGetProperty("inSave", out var s) && s.GetBoolean();
                    var hp = el.TryGetProperty("hp", out var hpEl) ? hpEl.GetInt32() : -1;
                    var mhp = el.TryGetProperty("mhp", out var mhpEl) ? mhpEl.GetInt32() : -1;
                    var mp = el.TryGetProperty("mp", out var mpEl) ? mpEl.GetInt32() : -1;
                    var mmp = el.TryGetProperty("mmp", out var mmpEl) ? mmpEl.GetInt32() : -1;

                    list.Add(new ActorRow
                    {
                        Id = id,
                        Name = name,
                        Nickname = nickname,
                        Quality = quality,
                        QualityText = QualityTable.NameOfActor(quality),
                        QualityBrush = QualityTable.BrushOf(quality),
                        Level = level,
                        Hp = hp, Mhp = mhp, Mp = mp, Mmp = mmp,
                        HpText = owned ? $"{hp} / {mhp}" : "— / —",
                        Owned = owned, InTeam = inTeam, Battling = battling, InSave = inSave,
                        Dot = battling ? "●" : inTeam ? "◐" : inSave ? "○" : "·",
                        DotBrush = battling ? ActorRow.GreenBrush
                                 : inTeam ? ActorRow.AmberBrush
                                 : inSave ? ActorRow.GrayBrush
                                 : ActorRow.DimBrush,
                        NameBrush = owned ? ActorRow.FgBrush : ActorRow.DimBrush
                    });

                    if (inTeam) team++;
                    if (inSave) save++;
                }

                _leaderId = p.TryGetProperty("leaderId", out var ld) ? ld.GetInt32() : 0;
                _freeSlots = p.TryGetProperty("freeSlots", out var fs) ? fs.GetInt32() : 0;
                var total = p.TryGetProperty("total", out var tt) ? tt.GetInt32() : list.Count;

                // 记住当前选中的人，重拉后尽量选回去
                var keepId = (ActorList.SelectedItem as ActorRow)?.Id ?? 0;

                _rows = list;
                _view = CollectionViewSource.GetDefaultView(_rows);
                ActorList.ItemsSource = _view;
                ApplyFilter();
                StatText.Text = $"{team}队 · {save}仓 · {total}总";
                Log?.Invoke($"[角色] 载入 {list.Count} 条");

                if (keepId > 0)
                {
                    var hit = _rows.FirstOrDefault(r => r.Id == keepId);
                    if (hit != null)
                    {
                        ActorList.SelectedItem = hit;
                        UpdateDetail(hit);
                    }
                    else UpdateDetail(null);
                }
                else UpdateDetail(null);
            }
            catch (Exception ex)
            {
                var msg = "[!] 取角色名册失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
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
                    var row = (ActorRow)o;
                    return row.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || row.Id.ToString().Contains(q);
                });
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Clear();

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            // 游戏路径可能改过，图片缓存全部重来
            _gameRoot = null;
            _faceSheets.Clear();
            _faceLru.Clear();
            _ = LoadAsync();
        }

        private void ActorList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDetail(ActorList.SelectedItem as ActorRow);
        }

        private void UpdateDetail(ActorRow? r)
        {
            if (r is null)
            {
                DetailTitle.Text = "选择一行查看详情";
                DetailBtn.Visibility = Visibility.Collapsed;
                ActionRow.Visibility = Visibility.Collapsed;
                HpRow.Visibility = Visibility.Collapsed;
                MpRow.Visibility = Visibility.Collapsed;
                return;
            }

            DetailTitle.Text = $"{r.Name} · Lv{r.Level} · {r.StateText}";
            DetailBtn.Visibility = r.Owned ? Visibility.Visible : Visibility.Collapsed;

            HpRow.Visibility = r.Owned ? Visibility.Visible : Visibility.Collapsed;
            MpRow.Visibility = r.Owned ? Visibility.Visible : Visibility.Collapsed;
            if (r.Owned)
            {
                HpInput.Text = r.Hp.ToString();
                HpMaxText.Text = "/ " + r.Mhp;
                MpInput.Text = r.Mp.ToString();
                MpMaxText.Text = "/ " + r.Mmp;
            }

            if (!r.Owned)
            {
                ActionRow.Visibility = Visibility.Collapsed;
                return;
            }
            ActionRow.Visibility = Visibility.Visible;

            // 上战 / 下战：只给角色列表里的人
            if (r.InTeam)
            {
                BattleBtn.Visibility = Visibility.Visible;
                BattleBtn.Content = r.Battling ? "下战" : "上战";
                BattleBtn.IsEnabled = r.Battling || _freeSlots > 0;
            }
            else BattleBtn.Visibility = Visibility.Collapsed;

            // 存入仓库：在队才行，领队灰掉
            StoreBtn.Visibility = r.InTeam ? Visibility.Visible : Visibility.Collapsed;
            StoreBtn.IsEnabled = r.InTeam && r.Id != _leaderId;

            // 取出：只有仓库里的人
            TakeBtn.Visibility = r.InSave ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void BattleToggle_Click(object sender, RoutedEventArgs e)
        {
            if (ActorList.SelectedItem is not ActorRow r) return;
            await RunAsync(r.Battling ? "party.down" : "party.up", r);
        }

        private async void Store_Click(object sender, RoutedEventArgs e)
        {
            if (ActorList.SelectedItem is not ActorRow r) return;
            await RunAsync("party.store", r);
        }

        private async void Take_Click(object sender, RoutedEventArgs e)
        {
            if (ActorList.SelectedItem is not ActorRow r) return;
            await RunAsync("party.take", r);
        }

        private async Task RunAsync(string cmd, ActorRow r)
        {
            try
            {
                await CallAsync(cmd, $"{{\"id\":{r.Id}}}");
                Log?.Invoke($"[操作] {r.Name} → {cmd}");
                await LoadAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 操作失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        private async void ApplyHp_Click(object sender, RoutedEventArgs e) => await ApplyHpAsync();

        private async Task ApplyHpAsync()
        {
            if (ActorList.SelectedItem is not ActorRow r)
            {
                Tip?.Invoke("先在上面选一行", Tone.Warn);
                return;
            }
            if (!int.TryParse(HpInput.Text.Trim(), out var v) || v < 0)
            {
                Tip?.Invoke("HP 要填 0 或正整数", Tone.Warn);
                return;
            }
            try
            {
                await CallAsync("actor.hp.set", $"{{\"id\":{r.Id},\"value\":{v}}}");
                Log?.Invoke($"[操作] {r.Name} HP → {v}");
                await LoadAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 改 HP 失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        private async void ApplyMp_Click(object sender, RoutedEventArgs e) => await ApplyMpAsync();

        private async Task ApplyMpAsync()
        {
            if (ActorList.SelectedItem is not ActorRow r)
            {
                Tip?.Invoke("先在上面选一行", Tone.Warn);
                return;
            }
            if (!int.TryParse(MpInput.Text.Trim(), out var v) || v < 0)
            {
                Tip?.Invoke("MP 要填 0 或正整数", Tone.Warn);
                return;
            }
            try
            {
                await CallAsync("actor.mp.set", $"{{\"id\":{r.Id},\"value\":{v}}}");
                Log?.Invoke($"[操作] {r.Name} MP → {v}");
                await LoadAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 改 MP 失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        // ========== 详情窗口 ==========

        private async void ShowDetail_Click(object sender, RoutedEventArgs e)
        {
            if (ActorList.SelectedItem is not ActorRow r)
            {
                Tip?.Invoke("先在上面选一行", Tone.Warn);
                return;
            }
            if (!r.Owned)
            {
                Tip?.Invoke("还没拥有的角色没有档案", Tone.Warn);
                return;
            }

            DetailBtn.IsEnabled = false;
            try
            {
                var d = await CallAsync("actor.detail", $"{{\"id\":{r.Id}}}");
                var win = new ActorDetailWindow { Owner = Window.GetWindow(this) };
                win.IconLoader = GetIcon;
                // 添加技能：走桥的 actor.skill.add，返回真正新增的条数
                win.AddSkillsAsync = async ids =>
                {
                    var args = "{\"id\":" + r.Id + ",\"ids\":[" + string.Join(",", ids) + "]}";
                    var res = await CallAsync("actor.skill.add", args);
                    return res.TryGetProperty("added", out var addedEl) && addedEl.ValueKind == JsonValueKind.Array
                        ? addedEl.GetArrayLength() : 0;
                };
                // 移除技能：走桥的 actor.skill.remove，返回真正从 _skills 里删掉的条数
                win.RemoveSkillAsync = async sid =>
                {
                    var args = "{\"id\":" + r.Id + ",\"ids\":[" + sid + "]}";
                    var res = await CallAsync("actor.skill.remove", args);
                    return res.TryGetProperty("removed", out var remEl) && remEl.ValueKind == JsonValueKind.Array
                        ? remEl.GetArrayLength() : 0;
                };
                // 加完重拉详情，技能列表立刻刷新
                win.ReloadAsync = async () =>
                {
                    var d2 = await CallAsync("actor.detail", $"{{\"id\":{r.Id}}}");
                    FillDetail(win, r, d2);
                };
                FillDetail(win, r, d);
                win.ShowDialog();
            }
            catch (Exception ex)
            {
                var msg = "[!] 取详情失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
            finally
            {
                DetailBtn.IsEnabled = true;
            }
        }

        private void FillDetail(ActorDetailWindow win, ActorRow r, JsonElement d)
        {
            // 宽松取值：字段类型万一变了也不要整块炸掉
            string S(string key)
            {
                if (!d.TryGetProperty(key, out var v)) return "";
                if (v.ValueKind == JsonValueKind.Null) return "";
                return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
            }

            int I(string key)
            {
                if (!d.TryGetProperty(key, out var v)) return 0;
                if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
                if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var n)) return n;
                return 0;
            }

            var name = S("name");
            var classId = I("classId");
            var level = I("level");
            var exp = I("exp");
            var nextExp = I("nextExp");
            var tp = I("tp");
            var mtp = I("mtp");

            List<int> IntList(string key)
            {
                var list = new List<int>();
                if (d.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in v.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.Number) list.Add(e.GetInt32());
                }
                return list;
            }

            var nickname = S("nickname");
            var quality = I("quality");
            var sp = I("sp");
            var learned = IntList("learned");
            var routeA = IntList("learSaveA");
            var routeB = IntList("learSaveB");

            // 学习路线原文（note 里的 LearnSkillA/B）：逗号分阶、空格分同阶候选，
            // 解析成 id 集合后可以给技能目录标「这个角色能学」
            var learnableIds = new HashSet<int>();
            void CollectLearn(string s)
            {
                if (string.IsNullOrEmpty(s)) return;
                foreach (System.Text.RegularExpressions.Match m
                         in System.Text.RegularExpressions.Regex.Matches(s, @"\d+"))
                    if (int.TryParse(m.Value, out var v)) learnableIds.Add(v);
            }
            CollectLearn(S("learnA"));
            CollectLearn(S("learnB"));

            // ---- 基础属性 ----
            // 版式照抄游戏状态面板：两列交错，行序为「物理攻击|命中率」「物理防御|闪避率」…
            // 8 项主属性值来自 params（索引 2~7 对应 攻击/物防/魔攻/魔防/速度/治疗效果），
            // 其余是 Game_Actor 上的 getter（缩写原名，见文件头注释）。
            var paramRows = new List<ParamRow>(18);
            var pv = new double[8];
            if (d.TryGetProperty("params", out var pa) && pa.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var el in pa.EnumerateArray())
                {
                    if (i >= pv.Length) break;
                    pv[i++] = el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
                }
            }
            string P(int idx) => pv[idx].ToString("0");

            // 扩展项来自 stats；桥没开（旧会话）时给 "—"，不能让整块属性空掉。
            JsonElement st = default;
            var hasStats = d.TryGetProperty("stats", out st) && st.ValueKind == JsonValueKind.Object;
            double Num(string k)
            {
                if (!hasStats || !st.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.Number) return 0;
                return v.GetDouble();
            }
            string Pct(string k)
            {
                if (!hasStats || !st.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.Number) return "—";
                return (v.GetDouble() * 100).ToString("0.#") + "%";
            }

            // 工具写进去的增量（游戏原生恒 0），有值就在行名后面标 +N
            var plusArr = new int[8];
            if (d.TryGetProperty("paramPlus", out var pls) && pls.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var el in pls.EnumerateArray())
                {
                    if (i >= plusArr.Length) break;
                    plusArr[i++] = el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0;
                }
            }
            // 工具写进去的增量：只显示台账里属于我们的份额，游戏自己写的不算
            var store = ParamEditStore.Load();
            string PlusOf(int idx)
            {
                var e = store.Get(r.Id, idx);
                if (e is null || e.OurDelta == 0) return "";
                var txt = e.OurDelta > 0 ? "+" + e.OurDelta : e.OurDelta.ToString();
                // 带星号 = 台账预期和游戏真实值不符，说明游戏也动过这一项
                return e.Conflict(plusArr[idx]) ? txt + "*" : txt;
            }

            // 可改的 6 项带上 param 下标；命中/暴击这类百分比没有可写增量槽，保持只读
            ParamRow NumRow(string name, int idx) => new ParamRow
            {
                Name = name,
                Value = P(idx),
                Index = idx,
                PlusText = PlusOf(idx)
            };

            // 生命/魔法放第一行成对出现；加的是成对的两项，后面 9 行的配对顺序不受影响
            paramRows.Add(NumRow("生命值", 0));
            paramRows.Add(NumRow("魔法值", 1));
            paramRows.Add(NumRow("物理攻击", 2));
            paramRows.Add(new ParamRow { Name = "命中率",   Value = Pct("hit") });
            paramRows.Add(NumRow("物理防御", 3));
            paramRows.Add(new ParamRow { Name = "闪避率",   Value = Pct("eva") });
            paramRows.Add(NumRow("魔法攻击", 4));
            paramRows.Add(new ParamRow { Name = "暴击率",   Value = Pct("cri") });
            paramRows.Add(NumRow("魔法防御", 5));
            paramRows.Add(new ParamRow { Name = "暴击回避", Value = Pct("cev") });
            paramRows.Add(NumRow("治疗效果", 7));
            paramRows.Add(new ParamRow { Name = "魔法回避", Value = Pct("mev") });
            paramRows.Add(NumRow("速度", 6));
            paramRows.Add(new ParamRow { Name = "魔法反射", Value = Pct("mrf") });
            paramRows.Add(new ParamRow { Name = "攻击次数", Value = (Num("cnt") + 1).ToString("0") });
            paramRows.Add(new ParamRow { Name = "物理反击", Value = "—" });
            paramRows.Add(new ParamRow { Name = "粉碎打击", Value = Pct("FSDJ") });
            paramRows.Add(new ParamRow { Name = "暴击伤害", Value = Pct("criD") });
            paramRows.Add(new ParamRow { Name = "格挡率",   Value = Pct("dang") });
            paramRows.Add(new ParamRow { Name = "最终伤害", Value = Pct("fdr") });

            // ---- 装备 ----
            var equipRows = new List<EquipRow>();
            var equipZebra = Paint.Zebra;
            equipZebra.Freeze();
            if (d.TryGetProperty("equips", out var ea) && ea.ValueKind == JsonValueKind.Array)
            {
                var ei = 0;
                foreach (var el in ea.EnumerateArray())
                {
                    var slotIdx = el.TryGetProperty("slot", out var s) ? s.GetInt32() : 0;
                    var typeName = el.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                        ? t.GetString() ?? "" : "";
                    var itemName = el.TryGetProperty("name", out var n2) && n2.ValueKind == JsonValueKind.String
                        ? n2.GetString() ?? "" : "";
                    var qc = el.TryGetProperty("qc", out var qcEl) && qcEl.ValueKind == JsonValueKind.String
                        ? qcEl.GetString() ?? "" : "";
                    var hasItem = itemName.Length > 0;
                    equipRows.Add(new EquipRow
                    {
                        Slot = typeName.Length > 0 ? typeName : $"槽位 {slotIdx}",
                        Item = hasItem ? itemName : "空",
                        Id = el.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
                            ? idEl.GetInt32() : 0,
                        Kind = el.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String
                            ? kindEl.GetString() ?? "" : "",
                        IconIndex = ResolveEquipIcon(
                            el.TryGetProperty("kind", out var kindForIcon) && kindForIcon.ValueKind == JsonValueKind.String
                                ? kindForIcon.GetString() ?? "" : "",
                            itemName,
                            el.TryGetProperty("ic", out var icEl) && icEl.ValueKind == JsonValueKind.Number
                                ? icEl.GetInt32() : -1),
                        ItemBrush = hasItem
                            ? (qc.Length > 0 ? SkillCatalog.BrushOf(qc) : ActorRow.FgBrush)
                            : ActorRow.DimBrush,
                        Shade = ei / 2 % 2 == 1 ? equipZebra : Brushes.Transparent
                    });
                    ei++;
                }
            }

            // ---- 技能：按来源分组 ----
            // 路线徽章：主动线第几阶 / 特性线第几阶，阶数用圆圈数字
            var routeBadge = new Dictionary<int, string>();
            var rings = "①②③④⑤⑥";
            for (int t = 0; t < routeA.Count; t++)
                if (routeA[t] > 0) routeBadge[routeA[t]] = "主动" + (t < rings.Length ? rings[t].ToString() : (t + 1).ToString());
            for (int t = 0; t < routeB.Count; t++)
                if (routeB[t] > 0) routeBadge[routeB[t]] = "特性" + (t < rings.Length ? rings[t].ToString() : (t + 1).ToString());

            var learnedSet = new HashSet<int>(learned);
            var ownIds = new HashSet<int>();          // 身上现有的全部技能 id（含职业给的）
            var routeGroup = new List<SkillRow>();
            var bookGroup = new List<SkillRow>();
            var traitGroup = new List<SkillRow>();
            var classGroup = new List<SkillRow>();
            var equipGroup = new List<SkillRow>();
            var stateGroup = new List<SkillRow>();
            var auraGroup = new List<SkillRow>();

            // 只有路线徽章上色，其余用类型名配暗色，靠分组标题区分来源，避免一行五颜六色
            var badgeRoute = Paint.Accent;
            badgeRoute.Freeze();

            if (d.TryGetProperty("skills", out var sa) && sa.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in sa.EnumerateArray())
                {
                    var sid = el.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                    var sname = el.TryGetProperty("name", out var sn) && sn.ValueKind == JsonValueKind.String
                        ? sn.GetString() ?? "" : "";
                    var mp = el.TryGetProperty("mp", out var mpEl) ? mpEl.GetInt32() : 0;
                    var tpCost = el.TryGetProperty("tp", out var tpEl) ? tpEl.GetInt32() : 0;
                    var icon = el.TryGetProperty("icon", out var icEl) ? icEl.GetInt32() : -1;
                    var desc = el.TryGetProperty("desc", out var de) && de.ValueKind == JsonValueKind.String
                        ? de.GetString() ?? "" : "";
                    var stype = el.TryGetProperty("stype", out var stEl) && stEl.ValueKind == JsonValueKind.String
                        ? stEl.GetString() ?? "" : "";
                    // 来源由桥标好：own / actorTrait / classTrait / classLearn / equip / state
                    var from = el.TryGetProperty("from", out var fromEl) && fromEl.ValueKind == JsonValueKind.String
                        ? fromEl.GetString() ?? "" : "";

                    var cost = mp > 0 ? $"MP {mp}" : tpCost > 0 ? $"TP {tpCost}" : "";
                    ownIds.Add(sid);

                    var isOwn = from == "own" || (from.Length == 0 && learnedSet.Contains(sid));
                    var row = new SkillRow
                    {
                        Id = sid,
                        Name = sname,
                        Cost = cost,
                        Desc = desc,
                        Icon = GetIcon(icon),
                        Badge = stype,
                        BadgeBrush = ActorRow.DimBrush,
                        // 只有记在 _skills 里的能移除；光环 2452 是常驻，不给按钮
                        CanRemove = isOwn && sid != 2452
                    };

                    if (sid == 2452)
                    {
                        row.Badge = "常驻";
                        auraGroup.Add(row);
                    }
                    else if (isOwn)
                    {
                        if (routeBadge.TryGetValue(sid, out var rb))
                        {
                            row.Badge = rb;
                            row.BadgeBrush = badgeRoute;
                            routeGroup.Add(row);
                        }
                        else
                        {
                            bookGroup.Add(row);
                        }
                    }
                    else if (from == "actorTrait") traitGroup.Add(row);
                    else if (from == "classTrait" || from == "classLearn") classGroup.Add(row);
                    else if (from == "state") stateGroup.Add(row);
                    else equipGroup.Add(row);   // equip，或旧桥没给 from 时兜底
                }
            }

            var skillGroups = new List<SkillGroup>();
            if (routeGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "学习路线", Items = routeGroup });
            if (bookGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "技能书", Items = bookGroup });
            if (traitGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "角色特质", Items = traitGroup });
            if (classGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "职业", Items = classGroup });
            if (equipGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "装备", Items = equipGroup });
            if (stateGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "状态", Items = stateGroup });
            if (auraGroup.Count > 0) skillGroups.Add(new SkillGroup { Title = "常驻", Items = auraGroup });

            // 组内隔行淡底：按每组自己的序号算，组与组之间不会错位
            var skillZebra = Paint.Zebra;
            skillZebra.Freeze();
            foreach (var g in skillGroups)
                for (var i = 0; i < g.Items.Count; i++)
                    g.Items[i].Shade = i % 2 == 1 ? skillZebra : Brushes.Transparent;

            // ---- 头像 ----
            var faceName = S("faceName");
            var faceIndex = I("faceIndex");
            var face = GetFace(faceName, faceIndex);

            // ---- 头部 ----
            var ratio = nextExp > 0 ? (double)exp / nextExp : 0;

            // 斑马纹：属性是两列 UniformGrid，两项算一行，隔行涂一层极淡底色
            var zebra = Paint.Zebra;
            zebra.Freeze();
            for (var i = 0; i < paramRows.Count; i++)
                if (i / 2 % 2 == 1) paramRows[i].Shade = zebra;

            win.FillHeader(name.Length > 0 ? name : r.Name, quality, nickname,
                           level, exp, nextExp, tp, mtp, ratio, face);

            win.FillAttributes(paramRows);
            win.FillEquips(equipRows);
            win.FillSkills(skillGroups);
            win.OwnedSkillIds = ownIds;
            win.LearnableSkillIds = learnableIds;

            // 天赋点加减：走桥的 actor.sp.set（只改 _stsSp，不碰节点）
            win.Log = msg => Log?.Invoke(msg);
            win.SetSpAsync = async (int v) =>
            {
                var res = await CallAsync("actor.sp.set", $"{{\"id\":{r.Id},\"value\":{v}}}");
                return res.TryGetProperty("sp", out var spEl) && spEl.ValueKind == JsonValueKind.Number
                    ? spEl.GetInt32() : v;
            };
            // 基础属性加减：走桥的 actor.param.set（只挪 _paramPlus，不动游戏自己的加成）
            win.SetParamAsync = async (int idx, int v) =>
            {
                var res = await CallAsync("actor.param.set",
                    $"{{\"id\":{r.Id},\"index\":{idx},\"value\":{v}}}");
                int G(string k)
                {
                    return res.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.Number
                        ? e.GetInt32() : 0;
                }
                var value = G("value");
                var plusBefore = G("plusBefore");
                var plusAfter = G("plus");

                // 台账：记下工具这份增量，便于以后算「我们还剩多少」和被游戏改动时的冲突
                var s2 = ParamEditStore.Load();
                s2.RecordWrite(r.Id, idx, plusBefore, plusAfter);
                s2.Save();
                var entry = s2.Get(r.Id, idx);
                return (value, entry?.OurDelta ?? plusAfter);
            };

            // 还原：逐项核对真实值再写回，不盲扣
            win.ResetParamsAsync = async () =>
            {
                var result = new ParamResetResult();
                var s3 = ParamEditStore.Load();
                foreach (var kv in new List<KeyValuePair<int, ParamEditStore.Entry>>(s3.Of(r.Id)))
                {
                    var idx = kv.Key;
                    var e = kv.Value;

                    var get = await CallAsync("actor.param.plus.get",
                        $"{{\"id\":{r.Id},\"index\":{idx}}}");
                    int G(string k)
                    {
                        return get.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number
                            ? el.GetInt32() : 0;
                    }
                    var actual = G("plus");

                    int target;
                    if (actual == e.Expect)
                    {
                        target = e.BasePlus;                 // 中间没人动过：整项回到基线
                    }
                    else if (actual > e.Expect)
                    {
                        target = actual - e.OurDelta;        // 游戏也加过：只扣我们的份额
                        result.Conflicts++;
                    }
                    else
                    {
                        target = actual;                     // 游戏清过或读了旧档：我们的份额已不存在
                        result.Conflicts++;
                    }

                    var set = await CallAsync("actor.param.plus.set",
                        $"{{\"id\":{r.Id},\"index\":{idx},\"value\":{target}}}");
                    int S(string k)
                    {
                        return set.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number
                            ? el.GetInt32() : target;
                    }
                    var left = S("plus");
                    var value = S("value");

                    s3.RecordReset(r.Id, idx, left);
                    result.Count++;
                    result.Values.Add((idx, value));
                }
                s3.Save();
                return result;
            };

            win.FillSp(sp);
            win.MarkToolEdits(store.Of(r.Id).Any(x => x.Value.OurDelta != 0));
        }

        // ========== 图片取用 ==========

        private string GameRoot()
        {
            if (_gameRoot is null)
            {
                var exe = GetGameExe?.Invoke() ?? "";
                _gameRoot = exe.Length > 0 ? Path.GetDirectoryName(exe) ?? "" : "";
            }
            return _gameRoot;
        }

        /// <summary>头像：图集尺寸不统一，按「144px 一格」反推列数行数</summary>
        private BitmapSource? GetFace(string faceName, int faceIndex)
        {
            if (faceName.Length == 0 || faceIndex < 0) return null;

            BitmapSource? sheet = _faceSheets.TryGetValue(faceName, out var hit) ? hit : null;
            if (sheet is not null)
            {
                // 命中就把这张挪到队尾，淘汰时先扔最久没碰的
                _faceLru.Remove(faceName);
                _faceLru.AddLast(faceName);
            }
            else
            {
                // 新版游戏里的 .png 是加密的，直接读解不出来；
                // 桥会把解密后的头像导到本地缓存 data\img\faces\xxx.png，优先读这份
                var cached = Path.Combine(AppContext.BaseDirectory, "data", "img", "faces", faceName + ".png");
                if (File.Exists(cached)) sheet = RpgmvpImage.Load(cached);

                // 老版本回退：游戏目录里的 .rpgmvp
                if (sheet is null)
                {
                    var root = GameRoot();
                    if (root.Length > 0)
                        sheet = RpgmvpImage.Load(Path.Combine(root, "www", "img", "faces", faceName + ".rpgmvp"));
                }

                if (sheet is not null) RememberFace(faceName, sheet);   // 失败不缓存，导出完成后还能重试
            }
            if (sheet is null) return null;

            // 多数图集是 576×288（4 列 2 行）；也有一批是 144×144 单张
            var cols = Math.Max(1, (int)Math.Round(sheet.PixelWidth / 144.0));
            var rows = Math.Max(1, (int)Math.Round(sheet.PixelHeight / 144.0));
            if (cols == 1 && rows == 1) return sheet;

            var col = faceIndex % cols;
            var row = faceIndex / cols;
            if (row >= rows)
            {
                col = 0;   // 索引越界就退回第一格，别显示成碎片
                row = 0;
            }

            var cw = sheet.PixelWidth / cols;
            var ch = sheet.PixelHeight / rows;
            return RpgmvpImage.Crop(sheet, col, row, cw, ch) ?? sheet;
        }

        /// <summary>
        /// 记一张头像整图，超过 8 张就把最久没用的踢掉。
        /// 85 张全留是 53MB，实际一屏能看到的没几张，淘汰掉的重开时重读本地 png 就行。
        /// </summary>
        private void RememberFace(string key, BitmapSource sheet)
        {
            _faceSheets[key] = sheet;
            _faceLru.Remove(key);
            _faceLru.AddLast(key);
            while (_faceLru.Count > FaceSheetCap)
            {
                var old = _faceLru.First!.Value;
                _faceLru.RemoveFirst();
                _faceSheets.Remove(old);
            }
        }

        /// <summary>
        /// 装备图标：优先用桥给的 iconIndex；桥没给（旧版 probe.js / 空槽）时，
        /// 退回本地母版目录按「种类 + 名字」找同一件母版的图标，保证列表里一定有图。
        /// </summary>
        private static int ResolveEquipIcon(string kind, string name, int ic)
        {
            if (ic >= 0) return ic;
            if (kind.Length == 0 || name.Length == 0) return -1;

            foreach (var e in EquipCatalog.Items)
                if (e.Kind == kind && e.Name == name) return e.IconIndex;
            return -1;
        }

        /// <summary>图标：www\img\system\IconSet.rpgmvp，16 列，每格 32×32</summary>
        private BitmapSource? GetIcon(int iconIndex) => GameIcons.Get(iconIndex);
    }
}
