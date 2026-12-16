using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 品质表，数据来自游戏内 itemquality 插件的 QualitiesName / QualitiesColor 两个参数。
    /// 索引与 $dataActors[].note 里的 &lt;Actorquality:N&gt;、物品 note 里的 &lt;quality:N&gt; 直接对应。
    /// 角色只会用到 0~6，物品会用到 0~12，所以表按 13 项建全，两边共用一张。
    /// </summary>
    public static class QualityTable
    {
        public sealed class Entry
        {
            public int Index { get; init; }
            public string Name { get; init; } = "";
            public Brush Brush { get; init; } = Brushes.Gray;
        }

        // 名称与色值严格照抄插件参数，不要手改；改错了就和游戏对不上
        private static readonly (string Name, byte R, byte G, byte B)[] Raw =
        {
            ("粗糙",     176, 176, 176),
            ("普通",     255, 255, 255),
            ("优秀",     128, 255,  28),
            ("精良",      57, 185, 255),
            ("史诗",     128, 100, 254),
            ("神器",     255,  40, 255),
            ("传说",     255, 128,   0),
            ("传承",     255, 255,   0),
            ("不朽",     250, 175,   0),
            ("传家宝",     0, 255, 255),
            ("传奇",     225,  25,  25),
            ("远古·不朽", 250, 175,   0),
            ("宝藏",       0, 255, 127),
        };

        private static readonly Entry[] Table = Build();

        /// <summary>
        /// 角色品质名，和物品那 13 档是两套东西。
        /// 已由游戏内实测确认：2=优秀 / 3=精良 / 4=史诗 / 5=神圣 / 6=不朽。
        /// 1 档只有三个剧情副本角色，游戏里看不到，按递推取「普通」。
        /// </summary>
        private static readonly string[] ActorNames =
        {
            "普通", "优秀", "精良", "史诗", "神圣", "不朽"
        };

        private static Entry[] Build()
        {
            var arr = new Entry[Raw.Length];
            for (int i = 0; i < Raw.Length; i++)
            {
                var (name, r, g, b) = Raw[i];
                var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
                brush.Freeze();
                arr[i] = new Entry { Index = i, Name = name, Brush = brush };
            }
            return arr;
        }

        public static int Count => Table.Length;

        /// <summary>越界一律退回 0 档（粗糙），不抛异常</summary>
        public static Entry Get(int index)
            => (index >= 0 && index < Table.Length) ? Table[index] : Table[0];

        public static string NameOf(int index) => Get(index).Name;
        public static Brush BrushOf(int index) => Get(index).Brush;

        /// <summary>角色品质名（6 档）。索引是 1 基，传 0 或越界退回「普通」</summary>
        public static string NameOfActor(int index)
        {
            var i = index - 1;
            return (i >= 0 && i < ActorNames.Length) ? ActorNames[i] : ActorNames[0];
        }
    }
}
