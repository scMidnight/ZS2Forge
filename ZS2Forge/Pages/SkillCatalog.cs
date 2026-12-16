using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>技能目录里的一条，字段直接对应 data\skill-catalog.json</summary>
    public sealed class SkillEntry
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int StypeId { get; set; }
        public string Stype { get; set; } = "";
        /// <summary>描述首行，如「战技(二阶)」</summary>
        public string Tier { get; set; } = "";
        public string Quality { get; set; } = "";
        public Brush QualityBrush { get; set; } = ActorRow.DimBrush;
        public int Cd { get; set; }
        public int Mp { get; set; }
        public int Tp { get; set; }
        public int Hp { get; set; }
        public int IconIndex { get; set; }
        public string Desc { get; set; } = "";
        public List<string> Lines { get; set; } = new();
        /// <summary>同效副本数（游戏给不同职业各复制一份，效果完全一样）</summary>
        public int Copies { get; set; } = 1;

        /// <summary>哪些角色可以通过学习路线拿到它（导出时从角色 note 的 LearnSkillA/B 算好）</summary>
        public List<string> By { get; set; } = new();

        public string Cost =>
            Mp > 0 ? $"MP {Mp}" : Tp > 0 ? $"TP {Tp}" : Hp > 0 ? $"HP {Hp}" : "";
        public string CdText => Cd > 0 ? $"CD {Cd}" : "";
        public string RightText
        {
            get
            {
                var parts = new List<string>(2);
                if (CdText.Length > 0) parts.Add(CdText);
                if (Cost.Length > 0) parts.Add(Cost);
                return string.Join("  ", parts);
            }
        }
        public string Detail => Lines.Count > 0 ? string.Join("\n", Lines) : Desc;
        public string CopyText => Copies > 1 ? $"×{Copies}" : "";

        /// <summary>搜索命中：id（可带 #）/ 名字 / 效果行 / 简介</summary>
        public bool Match(string q)
        {
            var s = q.TrimStart('#').Trim();
            if (s.Length > 0 && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num)
                && num == Id) return true;
            if (Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (Desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var l in Lines)
                if (l.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }

    /// <summary>
    /// 技能目录：读 data\skill-catalog.json，加载时把「同效副本」合并成一条。
    /// 合并口径 = 名称 + 阶位 + 品质 + 全部效果行都相同。
    /// </summary>
    public static class SkillCatalog
    {
        private static List<SkillEntry>? _items;
        private static string _error = "";
        private static int _skipped;

        public static IReadOnlyList<SkillEntry> Items => _items ??= Load();
        public static string Error => _error;

        /// <summary>被剔除的空壳条数（无阶位、无简介、无效果、无图标的占位记录）</summary>
        public static int SkippedCount => _skipped;

        private static string Path_ =>
            Path.Combine(AppContext.BaseDirectory, "data", "skill-catalog.json");

        public static void Reload()
        {
            _items = null;
            _error = "";
        }

        /// <summary>
        /// 目录文件不存在时自动跑一次导出脚本（静态数据，跟着游戏版本走）。
        /// 文件已经存在就直接返回，不打扰游戏。
        /// </summary>
        public static async Task EnsureAsync()
        {
            if (File.Exists(Path_) || !App.Host.Connected) return;
            try
            {
                await ZS2Forge.ScriptRunner.RunAsync("skill-export.js", "{}");
                _items = null;
                _error = "";
            }
            catch (Exception ex)
            {
                _error = "自动生成技能目录失败：" + ex.Message;
            }
        }

        private static List<SkillEntry> Load()
        {
            var result = new List<SkillEntry>();
            try
            {
                if (!File.Exists(Path_))
                {
                    _error = "缺少 data\\skill-catalog.json，先在游戏控制台跑 script skill-export";
                    return result;
                }

                using var doc = JsonDocument.Parse(File.ReadAllText(Path_));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

                // 先按原顺序收全部条目
                var raw = new List<SkillEntry>();
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var e = new SkillEntry
                    {
                        Id = Int(el, "id"),
                        Name = Str(el, "n"),
                        StypeId = Int(el, "t"),
                        Stype = Str(el, "tn"),
                        Tier = Str(el, "d"),
                        Quality = Str(el, "q"),
                        QualityBrush = BrushOf(Str(el, "qc")),
                        Cd = Int(el, "cd"),
                        Mp = Int(el, "mp"),
                        Tp = Int(el, "tp"),
                        Hp = Int(el, "hp"),
                        IconIndex = Int(el, "ic"),
                        Desc = Str(el, "ds")
                    };
                    if (el.TryGetProperty("ln", out var ln) && ln.ValueKind == JsonValueKind.Array)
                        foreach (var s in ln.EnumerateArray())
                            if (s.ValueKind == JsonValueKind.String) e.Lines.Add(s.GetString() ?? "");

                    if (el.TryGetProperty("by", out var by) && by.ValueKind == JsonValueKind.Array)
                        foreach (var s in by.EnumerateArray())
                            if (s.ValueKind == JsonValueKind.String) e.By.Add(s.GetString() ?? "");

                    // 空壳记录：没有简介、也没有任何效果行。
                    // 这些是游戏里给敌人/BOSS 内部用的占位技能（居合 22、二连斩 23…），
                    // 界面上加进去只会是一行空白，直接不展示。图标有没有都不影响判断。
                    if (e.Desc.Length == 0 && e.Lines.Count == 0)
                    {
                        _skipped++;
                        continue;
                    }

                    raw.Add(e);
                }

                // 合并：名称 + 品质 + 全部效果行 + CD 相同就算同一份（阶位文字不算，
                // 因为游戏里同一技能常有一份写成「魔法(一阶)」、另一份只写「魔法」，
                // 效果完全一样）。相同签名只留第一条，也就是 id 最小的那条。
                var index = new Dictionary<string, SkillEntry>(StringComparer.Ordinal);
                foreach (var e in raw)
                {
                    var sig = e.Name + "\u0001" + e.Quality + "\u0001" + e.Cd + "\u0001" + string.Join("\u0002", e.Lines);
                    if (index.TryGetValue(sig, out var first))
                    {
                        first.Copies++;
                        // 副本可能分别属于不同角色的学习路线，名字要并起来
                        foreach (var who in e.By)
                            if (!first.By.Contains(who)) first.By.Add(who);
                        continue;
                    }
                    index[sig] = e;
                    result.Add(e);
                }
            }
            catch (Exception ex)
            {
                _error = "读技能目录失败：" + ex.Message;
            }
            return result;
        }

        private static string Str(JsonElement el, string key) =>
            el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static int Int(JsonElement el, string key)
        {
            if (!el.TryGetProperty(key, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
            if (v.ValueKind == JsonValueKind.String &&
                int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) return m;
            return 0;
        }

        /// <summary>把 "rgba(57,185,255,1)" 这类颜色解析成画刷</summary>
        public static Brush BrushOf(string rgba)
        {
            try
            {
                var s = (rgba ?? "").Trim();
                if (s.Length == 0) return ActorRow.DimBrush;
                var open = s.IndexOf('(');
                if (open < 0) return ActorRow.DimBrush;
                var inner = s.Substring(open + 1).TrimEnd(')');
                var p = inner.Split(',');
                if (p.Length < 3) return ActorRow.DimBrush;
                byte C(int i) => (byte)Math.Clamp(
                    (int)Math.Round(double.Parse(p[i].Trim(), CultureInfo.InvariantCulture)), 0, 255);
                var b = new SolidColorBrush(Color.FromRgb(C(0), C(1), C(2)));
                b.Freeze();
                return b;
            }
            catch
            {
                return ActorRow.DimBrush;
            }
        }
    }
}
