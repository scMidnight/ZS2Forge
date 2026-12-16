using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 宝宝页的一行。整表重建，不逐行通知。
    /// 名册只列仓库里的宝宝，出战与否看 Out。
    /// </summary>
    public sealed class BabyRow
    {
        public int TplId { get; init; }
        public string Name { get; init; } = "";
        public bool Gold { get; init; }

        public bool Out { get; init; }
        public int ActorId { get; init; }
        public int InstCount { get; init; }
        /// <summary>同种第几只，从 1 数</summary>
        public int Seq { get; init; }

        /// <summary>同种多只时名字后面缀「2/3」，详情才分得清是哪一只</summary>
        public string NameText => InstCount > 1 && Seq > 0 ? $"{Name}  {Seq}/{InstCount}" : Name;

        public int Level { get; init; }
        public int Skills { get; init; }
        public int Learn { get; init; }
        public int BbdScore { get; init; }
        public string BbdText { get; init; } = "";

        public string LevelText => "Lv" + Level;
        public string SkillText => $"{Skills}技 · {Learn}点";

        /// <summary>第一列状态：出战 / 传出 / 没状态就给一道横线</summary>
        public string StateText => Out ? "出战" : Trans ? "传出" : "—";
        public string Dot => Out || Trans ? "●" : "○";
        public Brush DotBrush => Out ? GreenBrush : Trans ? AccentBrush : GrayBrush;
        public Brush NameBrush => FgBrush;

        public string GoldText => Gold ? "  金" : "";
        public Brush GoldBrush => Gold ? GoldBrushSt : DimBrush;

        /// <summary>变异（_battlerHue 非 0），名字后面挂一个标签</summary>
        public bool Mut { get; init; }
        public string MutText => Mut ? "  变异" : "";

        /// <summary>是否处于「传出」（挑战模式→自由模式的跨档继承位）</summary>
        public bool Trans { get; init; }

        public static readonly Brush GreenBrush = Frozen(0x4C, 0xC3, 0x8A);
        public static readonly Brush GrayBrush = Frozen(0x8A, 0x8A, 0xA0);
        public static readonly Brush DimBrush = Frozen(0x45, 0x45, 0x5C);
        public static readonly Brush FgBrush = Frozen(0xD6, 0xD6, 0xE2);
        public static readonly Brush GoldBrushSt = Frozen(0xE0, 0xB3, 0x4C);
        public static readonly Brush AccentBrush = Frozen(0x6D, 0x8B, 0xFF);

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }
    }
}
