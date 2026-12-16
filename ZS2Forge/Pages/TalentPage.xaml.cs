using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 天赋页（第一版：只读）。树和节点来自 data\talent-tree.json，
    /// 角色已加点数来自桥的 talent.state，两边拼起来显示。
    /// </summary>
    public partial class TalentPage : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        // ---- 静态数据（从 json 读一次） ----
        private sealed class NodeDef
        {
            public int Id;
            public string Name = "";
            public int Position;
            /// <summary>同一层里的列号，游戏按它排左右（可能不连续，中间的空位是留给连线的）</summary>
            public int DiffX;
            public int MaxCount = 1;
            public string Required = "";
            public int Parent;
            public int NeedCount;
            public int Quality;
            public string Effect = "";
            /// <summary>treeCount 形如 "244-20"：树 ID - 需要在该树累计投入的点数</summary>
            public int NeedTreeId;
            public int NeedTreePoints;
        }

        private sealed class TreeDef
        {
            public int Id;
            public string Name = "";
            public int WeightType;
            public List<int> NodeIds = new();
        }

        private readonly Dictionary<int, NodeDef> _nodes = new();
        private readonly List<TreeDef> _trees = new();

        // ---- 显示用行模型 ----
        private sealed class TreeRow
        {
            public int Id { get; init; }
            public string Name { get; init; } = "";
            public string CountText { get; init; } = "";
            public bool Enabled { get; init; }
            public Brush NameBrush { get; init; } = Brushes.White;
            public double RowOpacity => Enabled ? 1.0 : 0.4;
            public override string ToString() => Name;
        }

        private sealed class NodeRow
        {
            public int Id { get; init; }
            public string Name { get; init; } = "";
            public string ReqText { get; init; } = "";
            public string LevelText { get; init; } = "";
            public Brush LevelBrush { get; init; } = Brushes.Gray;
            public Brush NameBrush { get; init; } = Brushes.White;
        }

        private sealed class LayerRow
        {
            public string Title { get; init; } = "";
            public List<NodeRow> Nodes { get; init; } = new();
        }

        private sealed class ActorOption
        {
            public int Id { get; init; }
            public string Text { get; init; } = "";
            public override string ToString() => Text;
        }

        private bool _treesLoaded;
        private bool _busy;

        public TalentPage()
        {
            InitializeComponent();
        }

        private void TalentPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_treesLoaded) _ = LoadAllAsync();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadAllAsync();

        // =====================================================================
        // 载入
        // =====================================================================

        private async Task LoadAllAsync()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                if (!_treesLoaded) LoadTreeFile();
                if (!App.Host.Connected)
                {
                    SpText.Text = "—";
                    TreeHint.Text = "桥未连接";
                    return;
                }
                await LoadActorsAsync();
                await LoadStateAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 天赋读取失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
            finally
            {
                _busy = false;
            }
        }

        private void LoadTreeFile()
        {
            _nodes.Clear();
            _trees.Clear();

            var path = Path.Combine(AppContext.BaseDirectory, "data", "talent-tree.json");
            if (!File.Exists(path))
            {
                TreeHint.Text = "缺少 data\\talent-tree.json";
                Tip?.Invoke("找不到天赋树数据文件", Tone.Bad);
                return;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;

            if (root.TryGetProperty("nodes", out var nodesEl))
            {
                foreach (var p in nodesEl.EnumerateObject())
                {
                    if (!int.TryParse(p.Name, out var id)) continue;
                    var n = p.Value;

                    var def = new NodeDef
                    {
                        Id = id,
                        Name = Str(n, "name"),
                        Position = Int(n, "position"),
                        DiffX = Int(n, "diffX"),
                        MaxCount = Math.Max(1, Int(n, "maxCount")),
                        Required = Str(n, "required"),
                        Parent = Int(n, "parent"),
                        NeedCount = Int(n, "needCount")
                    };

                    if (n.TryGetProperty("meta", out var meta) || n.TryGetProperty("Meta", out meta))
                    {
                        if (meta.ValueKind == JsonValueKind.Object &&
                            meta.TryGetProperty("quality", out var q) &&
                            int.TryParse(q.ToString(), out var qi))
                            def.Quality = qi;
                    }

                    def.Effect = ReadEffect(n);
                    ParseTreeCount(n, def);
                    _nodes[id] = def;
                }
            }

            if (root.TryGetProperty("trees", out var treesEl))
            {
                foreach (var t in treesEl.EnumerateArray())
                {
                    var def = new TreeDef
                    {
                        Id = Int(t, "id"),
                        Name = Str(t, "name"),
                        WeightType = Int(t, "weightType")
                    };
                    if (t.TryGetProperty("nodeIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
                        foreach (var e in ids.EnumerateArray())
                            if (e.TryGetInt32(out var nid)) def.NodeIds.Add(nid);
                    _trees.Add(def);
                }
            }

            // 只留真正能显示的节点：有层号、有名字
            var rows = new List<TreeRow>();
            foreach (var t in _trees)
            {
                var real = t.NodeIds
                    .Where(id => _nodes.TryGetValue(id, out var d) && d.Position >= 1 && d.Name.Length > 0)
                    .Distinct()
                    .Count();

                rows.Add(new TreeRow
                {
                    Id = t.Id,
                    Name = t.WeightType > 0 ? t.Name : t.Name + "（未启用）",
                    CountText = real.ToString(),
                    Enabled = t.WeightType > 0,
                    NameBrush = t.WeightType > 0 ? Brush("Fg") : Brush("FgDim")
                });
            }

            TreeList.ItemsSource = rows;
            TreeList.SelectedIndex = rows.FindIndex(r => r.Enabled);
            _treesLoaded = true;
            Log?.Invoke($"[天赋] 载入 {rows.Count} 棵树 / {_nodes.Count} 个节点");
        }

        /// <summary>
        /// "244-20" → 树 244、需 20 点。这个数和 parent 是两条独立条件，都得满足才能点。
        /// </summary>
        private static void ParseTreeCount(JsonElement node, NodeDef def)
        {
            var s = Str(node, "treeCount");
            if (s.Length == 0) return;
            var parts = s.Split('-');
            if (parts.Length != 2) return;
            if (int.TryParse(parts[0].Trim(), out var tid)) def.NeedTreeId = tid;
            if (int.TryParse(parts[1].Trim(), out var pts)) def.NeedTreePoints = pts;
        }

        /// <summary>
        /// descParams 里每段是 [文字, 字号, 颜色, 加粗, ...]，挑出「效果」那段当摘要。
        /// 原文带 \c[1] 这种颜色符，显示前要剥掉。
        /// </summary>
        private static string ReadEffect(JsonElement node)
        {
            if (!node.TryGetProperty("descParams", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return "";

            foreach (var seg in arr.EnumerateArray())
            {
                if (seg.ValueKind != JsonValueKind.Array || seg.GetArrayLength() == 0) continue;
                var text = seg[0].ToString();
                if (text.IndexOf("效果", StringComparison.Ordinal) < 0) continue;

                text = Regex.Replace(text, @"^\\c\[\d+\]", "");
                text = Regex.Replace(text, @"^效果\s*[:：]\s*", "");
                text = text.Replace("\n", " ").Trim();
                if (text.Length > 80) text = text.Substring(0, 80) + "…";
                return text;
            }
            return "";
        }

        private async Task LoadActorsAsync()
        {
            var p = await CallAsync("actor.roster");
            if (!p.TryGetProperty("entries", out var arr)) return;

            var cur = (ActorBox.SelectedItem as ActorOption)?.Id ?? 0;
            var list = new List<ActorOption>();
            foreach (var el in arr.EnumerateArray())
            {
                if (!el.TryGetProperty("owned", out var o) || !o.GetBoolean()) continue;
                var id = el.GetProperty("id").GetInt32();
                var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var lv = el.TryGetProperty("level", out var l) ? l.GetInt32() : 0;
                list.Add(new ActorOption { Id = id, Text = $"{name}  Lv{lv}" });
            }

            ActorBox.ItemsSource = list;
            var pick = list.FirstOrDefault(a => a.Id == cur) ?? list.FirstOrDefault();
            ActorBox.SelectedItem = pick;
            if (pick is null) TreeHint.Text = "没有可查看的角色";
        }

        private async Task LoadStateAsync()
        {
            if (ActorBox.SelectedItem is not ActorOption opt)
            {
                SpText.Text = "—";
                return;
            }

            var p = await CallAsync("talent.state", $"{{\"id\":{opt.Id}}}");

            var sp = p.TryGetProperty("sp", out var s) ? s.GetInt32() : 0;
            SpText.Text = sp.ToString();

            _counts.Clear();
            if (p.TryGetProperty("counts", out var c) && c.ValueKind == JsonValueKind.Object)
                foreach (var kv in c.EnumerateObject())
                    if (int.TryParse(kv.Name, out var id))
                        _counts[id] = kv.Value.TryGetInt32(out var v) ? v : 0;

            RebuildLayers();
        }

        // =====================================================================
        // 显示
        // =====================================================================

        private readonly Dictionary<int, int> _counts = new();

        private void RebuildLayers()
        {
            if (TreeList.SelectedItem is not TreeRow tr) return;

            var tree = _trees.FirstOrDefault(t => t.Id == tr.Id);
            if (tree is null) return;

            var defs = tree.NodeIds
                .Select(id => _nodes.TryGetValue(id, out var d) ? d : null)
                .Where(d => d is not null && d.Position >= 1 && d.Name.Length > 0)
                .Select(d => d!)
                .GroupBy(d => d.Id)
                .Select(g => g.First())
                .ToList();

            // 本树已投入点数：所有节点等级之和，决定「本树 N 点」那条条件满没满
            var invested = defs.Sum(d => _counts.TryGetValue(d.Id, out var v) ? v : 0);

            TreeHint.Text = tree.WeightType > 0
                ? $"{tree.Name} · {defs.Count} 个节点 · 已投入 {invested} 点"
                : $"{tree.Name} · 未启用（游戏里学不到）";

            var layers = new List<LayerRow>();
            foreach (var grp in defs.GroupBy(d => d.Position).OrderBy(g => g.Key))
            {
                var rows = new List<NodeRow>();
                // 同层按 diffX（游戏里的列号）排，没有列号的退到最后，再按 ID 兜底
                foreach (var d in grp.OrderBy(x => x.DiffX > 0 ? x.DiffX : 999).ThenBy(x => x.Id))
                {
                    var lv = _counts.TryGetValue(d.Id, out var v) ? v : 0;
                    rows.Add(new NodeRow
                    {
                        Id = d.Id,
                        Name = d.Name,
                        LevelText = $"{lv}/{d.MaxCount}",
                        LevelBrush = lv > 0 ? Brush("Accent") : Brush("FgDim"),
                        NameBrush = d.Quality > 0 ? QualityTable.BrushOf(d.Quality) : Brush("Fg"),
                        ReqText = BuildReqText(d)
                    });
                }
                layers.Add(new LayerRow { Title = $"第 {grp.Key} 层", Nodes = rows });
            }

            LayerList.ItemsSource = layers;
        }

        private string BuildReqText(NodeDef d)
        {
            var parts = new List<string>();

            if (d.Parent > 0 && _nodes.TryGetValue(d.Parent, out var parent))
                parts.Add($"需 {parent.Name} {d.NeedCount} 级");
            else if (d.Required.Length > 0)
                parts.Add("需 " + d.Required);

            if (d.NeedTreePoints > 0)
                parts.Add($"本树 {d.NeedTreePoints} 点");

            if (d.Effect.Length > 0) parts.Add(d.Effect);

            return parts.Count > 0 ? string.Join("  ·  ", parts) : "无前置";
        }

        private void TreeList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RebuildLayers();

        private async void ActorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsVisible || ActorBox.SelectedItem is null) return;
            if (_busy) return;
            try { await LoadStateAsync(); }
            catch (Exception ex) { Tip?.Invoke("[!] " + ex.Message, Tone.Bad); }
        }

        // =====================================================================
        // 工具
        // =====================================================================

        private static string Str(JsonElement o, string key)
            => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static int Int(JsonElement o, string key)
        {
            if (!o.TryGetProperty(key, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
            return 0;
        }

        private static Brush Brush(string key)
            => (Brush)Application.Current.Resources[key];

        private static async Task<JsonElement> CallAsync(string type, string argsJson = "{}")
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }
    }
}
