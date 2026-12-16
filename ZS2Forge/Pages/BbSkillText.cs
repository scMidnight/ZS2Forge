using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 技能 note / 描述文本的处理。桥只把原始字符串送过来，读法全在工具这边——
    /// 以后要读别的标记（加成、开关、行为）直接在这里加方法，不用再动桥、不用重启游戏。
    /// </summary>
    public static class BbSkillText
    {
        /// <summary>
        /// 效果行。note 里长这样：
        /// &lt;pos=APs text=\c[1]效果:物理攻击+5 size=16 color=rgba(255,255,255,1) line=false align=0&gt;
        /// 一个技能可以有好几段（招财进宝就有两条）。
        /// </summary>
        public static List<string> Effects(string? note)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(note)) return list;
            foreach (Match m in Regex.Matches(note, @"text=([^<>]*)"))
            {
                var t = Clean(m.Groups[1].Value);
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }

        public static string Effect(string? note) => string.Join("\n", Effects(note));

        /// <summary>
        /// 把游戏文本里的控制码和排版参数剥掉：\c[n]、size=16、color=rgba(...)、line=false、align=0，
        /// 顺带去掉「效果:」这个前缀。正文里的中文和 +5 这种不受影响。
        /// </summary>
        public static string Clean(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var t = Regex.Replace(text, @"\\c\[\d+\]", "");
            t = Regex.Replace(t, @"\s+[A-Za-z]+\s*=\s*\S+", "");
            t = t.Replace("  ", " ").Trim();
            t = Regex.Replace(t, @"^效果[：:]\s*", "");
            return t.Trim();
        }

        /// <summary>品质在 note 里写作 &lt;quality:2&gt;，2/3/4/5/8 对应优秀到不朽</summary>
        public static int Quality(string? note)
        {
            if (string.IsNullOrEmpty(note)) return 0;
            var m = Regex.Match(note, @"<quality:(\d+)>", RegexOptions.IgnoreCase);
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        public static string QualityText(int q) => q switch
        {
            2 => "优秀",
            3 => "精良",
            4 => "史诗",
            5 => "神话",
            8 => "不朽",
            _ => ""
        };

        public static Brush QualityBrush(int q) => q switch
        {
            2 => Green,
            3 => Blue,
            4 => Purple,
            5 => Vivid,
            8 => Gold,
            _ => Gray
        };

        public static Visibility QualityVisible(int q) =>
            q > 0 && QualityText(q).Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // ---------- 通用标记读取，后面别处要用别的参数直接调这两个 ----------

        /// <summary>读 &lt;tag:value&gt; 里的 value，读不到回 null</summary>
        public static string? TagValue(string? note, string tag)
        {
            if (string.IsNullOrEmpty(note)) return null;
            var m = Regex.Match(note, "<" + Regex.Escape(tag) + ":([^<>]*)>", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        /// <summary>有没有 &lt;tag&gt; / &lt;tag:value&gt; 这种标记（比如 &lt;OnlyJC&gt;、&lt;Hide in Battle&gt;）</summary>
        public static bool HasTag(string? note, string tag)
        {
            if (string.IsNullOrEmpty(note)) return false;
            return Regex.IsMatch(note, "<" + Regex.Escape(tag) + "[>:]", RegexOptions.IgnoreCase);
        }

        // 品质色按游戏设定：优秀绿、精良蓝、史诗紫、神话亮紫、不朽金
        private static readonly Brush Gray = Frozen(0x8A, 0x8A, 0xA0);
        private static readonly Brush Green = Frozen(0x4C, 0xC3, 0x8A);
        private static readonly Brush Blue = Frozen(0x5C, 0x9C, 0xE8);
        private static readonly Brush Purple = Frozen(0xB0, 0x86, 0xE0);
        private static readonly Brush Vivid = Frozen(0xE0, 0x8B, 0xFF);
        private static readonly Brush Gold = Frozen(0xE0, 0xB3, 0x4C);

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }
    }
}
