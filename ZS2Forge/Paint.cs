using System.Windows.Media;

namespace ZS2Forge
{
    /// <summary>
    /// 代码里手搓控件时用的那几张刷子和几个颜色，集中放这儿。
    /// XAML 那边对应的色板在 Styles/Dark.xaml，两边改颜色记得一起动。
    /// </summary>
    public static class Paint
    {
        // 斑马行底色：列表奇数行那层淡淡的分隔色
        public static readonly Brush Zebra  = Make(0x17, 0x17, 0x20);
        public static readonly Brush Zebra2 = Make(0x1B, 0x1B, 0x27);

        public static readonly Brush Accent    = Make(0x6D, 0x8B, 0xFF);
        public static readonly Color AccentColor = Color.FromRgb(0x6D, 0x8B, 0xFF);
        public static readonly Brush Text      = Make(0xE8, 0xE8, 0xF2);
        public static readonly Brush TextTitle = Make(0xD6, 0xD6, 0xE2);
        public static readonly Brush TextSoft  = Make(0xB9, 0xB9, 0xCC);
        public static readonly Brush TextDim   = Make(0x7A, 0x7A, 0x90);
        public static readonly Brush TextMute  = Make(0x6E, 0x6E, 0x88);

        public static readonly Brush FieldBg   = Make(0x1F, 0x1F, 0x2C);
        public static readonly Brush FieldFg   = Make(0xED, 0xEF, 0xF7);
        public static readonly Brush FieldBorder = Make(0x3A, 0x3A, 0x50);

        // 开关按钮：开是绿，关是默认灰
        public static readonly Color SwitchOn  = Color.FromRgb(0x2E, 0x6B, 0x4F);
        public static readonly Color SwitchOff = Color.FromRgb(0x26, 0x26, 0x38);

        // 日志和状态灯用的四种调子
        public static readonly Color Ok   = Color.FromRgb(0x4C, 0xC8, 0x7A);
        public static readonly Color Warn = Color.FromRgb(0xF0, 0x9A, 0x3C);
        public static readonly Color Bad  = Color.FromRgb(0xF0, 0x6A, 0x6A);
        public static readonly Color Idle = Color.FromRgb(0x4A, 0x4A, 0x60);

        private static Brush Make(int r, int g, int b)
        {
            var brush = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
            brush.Freeze();
            return brush;
        }
    }
}
