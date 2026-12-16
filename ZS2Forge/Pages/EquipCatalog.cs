using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>装备母版描述里的一行，带游戏原生的文字颜色</summary>
    public sealed class EquipLine
    {
        public string Text { get; init; } = "";
        public Brush Brush { get; init; } = ActorRow.FgBrush;
    }

    /// <summary>
    /// 装备母版（模板）的一条，字段直接对应 data\equip-catalog.json。
    /// 母版 id 从 1 起，武器在 $dataWeapons、防具在 $dataArmors，两张表 id 段重叠，
    /// 所以 Kind 必须跟着走，光有 Id 定位不到东西。
    /// </summary>
    public sealed class EquipEntry
    {
        public string Kind { get; init; } = "w";
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Quality { get; init; } = "";
        public Brush QualityBrush { get; init; } = ActorRow.FgBrush;
        public int IconIndex { get; init; }
        public string Type { get; init; } = "";
        public int Level { get; init; }
        /// <summary>八项基础参数：物攻/魔攻/物防/魔防/治疗/速度/命中/闪避（顺序由游戏定义）</summary>
        public int[] Params { get; init; } = new int[8];
        /// <summary>母版基础强化槽</summary>
        public int Slots { get; init; }
        /// <summary>强化槽上限 = 基础 + 浮动。绝大多数是 9，全库最大 15（3 件装备超过 9）</summary>
        public int SlotMax { get; init; }
        public int Price { get; init; }
        public List<EquipLine> Lines { get; init; } = new();

        public bool IsWeapon => Kind == "w";
        public string KindText => IsWeapon ? "武器" : "防具";
        /// <summary>母版里有一批部位是空的（游戏内部用），显示成破折号</summary>
        public string TypeText => Type.Length > 0 ? Type : "—";
        public string LevelText => Level > 0 ? Level.ToString(CultureInfo.InvariantCulture) : "—";
    }

    /// <summary>
    /// 装备目录：读 data\equip-catalog.json。
    /// 和技能目录不同，装备不做「同效合并」—— 每件母版的数值都可能不同，全是独立条目。
    /// </summary>
    public static class EquipCatalog
    {
        private static List<EquipEntry>? _items;
        private static string _error = "";
        private static int _skipped;

        public static IReadOnlyList<EquipEntry> Items => _items ??= Load();
        public static string Error => _error;

        /// <summary>被剔除的内部占位条数（怪物/NPC 拿来挂装备位的假武器）</summary>
        public static int SkippedCount => _skipped;

        private static string Path_ =>
            Path.Combine(AppContext.BaseDirectory, "data", "equip-catalog.json");

        public static void Reload()
        {
            _items = null;
            _error = "";
            _skipped = 0;
        }

        /// <summary>
        /// 目录文件不存在时自动跑一次导出脚本。
        /// 文件已存在（静态数据，不随存档变）就直接返回，不打扰游戏。
        /// </summary>
        public static async Task EnsureAsync()
        {
            if (File.Exists(Path_) || !App.Host.Connected) return;
            try
            {
                await ZS2Forge.ScriptRunner.RunAsync("equip-export.js", "{}");
                _items = null;
                _error = "";
            }
            catch (Exception ex)
            {
                _error = "自动生成装备目录失败：" + ex.Message;
            }
        }

        private static List<EquipEntry> Load()
        {
            var result = new List<EquipEntry>(2100);
            _skipped = 0;
            try
            {
                if (!File.Exists(Path_))
                {
                    _error = "缺少 data\\equip-catalog.json，先在游戏控制台跑 script equip-export";
                    return result;
                }

                using var doc = JsonDocument.Parse(File.ReadAllText(Path_));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var p = new int[8];
                    if (el.TryGetProperty("p", out var pa) && pa.ValueKind == JsonValueKind.Array)
                    {
                        int i = 0;
                        foreach (var n in pa.EnumerateArray())
                        {
                            if (i >= 8) break;
                            p[i++] = n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var v) ? v : 0;
                        }
                    }

                    var e = new EquipEntry
                    {
                        Kind = Str(el, "k") is { Length: > 0 } k ? k : "w",
                        Id = Int(el, "id"),
                        Name = Str(el, "n"),
                        Quality = Str(el, "q"),
                        QualityBrush = SkillCatalog.BrushOf(Str(el, "qc")),
                        IconIndex = Int(el, "ic"),
                        Type = Str(el, "ty"),
                        Level = Int(el, "lv"),
                        Params = p,
                        Slots = Int(el, "sl"),
                        SlotMax = Int(el, "sm"),
                        Price = Int(el, "pr"),
                    };

                    if (el.TryGetProperty("ln", out var ln) && ln.ValueKind == JsonValueKind.Array)
                        foreach (var row in ln.EnumerateArray())
                            e.Lines.Add(new EquipLine
                            {
                                Text = Str(row, "t"),
                                Brush = SkillCatalog.BrushOf(Str(row, "c"))
                            });

                    // 内部占位：怪物/NPC 拿来挂装备位的「假武器」（魔王、士兵、母鸡…），
                    // 以及天赋树插件拿装备当载体的 11 条流派（战争领主、剑术大师…）。
                    // 部位空/部位=天赋树、没等级需求、没价格，玩家拿不到。
                    // 真货（如亚伯的特制巨剑）有等级需求和价格，会留下。
                    if (e.Kind == "w" && (e.Type.Length == 0 || e.Type == "天赋树")
                        && (e.Price == 0 || e.Level == 0))
                    {
                        _skipped++;
                        continue;
                    }

                    result.Add(e);
                }
            }
            catch (Exception ex)
            {
                _error = "读装备目录失败：" + ex.Message;
            }
            return result;
        }

        private static string Str(JsonElement el, string key) =>
            el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static int Int(JsonElement el, string key)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(key, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
            if (v.ValueKind == JsonValueKind.String &&
                int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) return m;
            return 0;
        }
    }
}
