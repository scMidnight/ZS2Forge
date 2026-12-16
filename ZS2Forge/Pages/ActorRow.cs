using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 角色页的一行。整表重建，不做逐行通知。
    /// 四种状态：参战 / 在队未参战 / 仓库 / 未拥有。
    /// </summary>
    public sealed class ActorRow
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Nickname { get; init; } = "";
        public int Level { get; init; }
        public string LevelText => "Lv" + Level;

        /// <summary>品质号，对应 QualityTable 的索引</summary>
        public int Quality { get; init; }
        public string QualityText { get; init; } = "";
        public Brush QualityBrush { get; init; } = QualityTable.BrushOf(0);

        /// <summary>HP 显示文本：已拥有是 "1543 / 1543"，未拥有是 "— / —"</summary>
        public string HpText { get; init; } = "— / —";

        public int Hp { get; init; }
        public int Mhp { get; init; }
        public int Mp { get; init; }
        public int Mmp { get; init; }

        public bool Owned { get; init; }
        public bool InTeam { get; init; }
        public bool Battling { get; init; }
        public bool InSave { get; init; }

        /// <summary>状态符号：● 参战 / ◐ 在队未参战 / ○ 仓库 / · 未拥有</summary>
        public string Dot { get; init; } = "·";
        public Brush DotBrush { get; init; } = DimBrush;
        public Brush NameBrush { get; init; } = DimBrush;

        /// <summary>详情区的状态文字</summary>
        public string StateText =>
            Battling ? "角色列表 · 参战中" :
            InTeam ? "角色列表 · 未参战" :
            InSave ? "仓库中" :
            "未拥有";

        // 四种状态的颜色，静态复用
        public static readonly Brush GreenBrush = Frozen(0x4C, 0xC3, 0x8A);
        public static readonly Brush AmberBrush = Frozen(0xE0, 0xB3, 0x4C);
        public static readonly Brush GrayBrush = Frozen(0x8A, 0x8A, 0xA0);
        public static readonly Brush DimBrush = Frozen(0x45, 0x45, 0x5C);
        public static readonly Brush FgBrush = Frozen(0xD6, 0xD6, 0xE2);
        public static readonly Brush AccentBrush = Frozen(0x6D, 0x8B, 0xFF);

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }
    }
}
