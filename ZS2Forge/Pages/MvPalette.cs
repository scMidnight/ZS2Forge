using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 游戏文字色板：描述里的 \c[n] 用的就是 window skin 的 32 个颜色。
    /// 色板在 www\img\system\Window.rpgmvp 里，8 列 × 4 行、每格 12px，
    /// 取每格左上角一个像素就是该索引的基色（和引擎 Window._createAllColors 一致）。
    /// 读不到图就退回白色，不抛异常。
    /// </summary>
    public static class MvPalette
    {
        private const int CellsPerRow = 8;
        private const int CellSize = 12;
        // 这块图集的 32 色不在左上角，而在 (96,144) 起的 8×4 格
        private const int PaletteX = 96;
        private const int PaletteY = 144;

        private static Brush[]? _cache;

        /// <summary>色板缓存失效（缓存图刚导出时调一下）。</summary>
        public static void Reset() => _cache = null;

        public static Brush Get(int index)
        {
            _cache ??= Load();
            return index >= 0 && index < _cache.Length ? _cache[index] : Brushes.White;
        }

        /// <summary>解析 "#rrggbb" / "#aarrggbb" / "rgb(...)" / "rgba(...)"</summary>
        private static bool TryParse(string? s, out Color c)
        {
            c = Colors.White;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            try
            {
                if (s.StartsWith("#"))
                {
                    var hex = s.Substring(1);
                    if (hex.Length == 6) { c = Color.FromRgb(B(hex, 0), B(hex, 2), B(hex, 4)); return true; }
                    if (hex.Length == 8) { c = Color.FromArgb(B(hex, 0), B(hex, 2), B(hex, 4), B(hex, 6)); return true; }
                    return false;
                }
                if (s.StartsWith("rgb"))
                {
                    var body = s.Substring(s.IndexOf('(') + 1).TrimEnd(')');
                    var parts = body.Split(',');
                    if (parts.Length < 3) return false;
                    byte P(int i) => (byte)Math.Round(double.Parse(parts[i].Trim(), System.Globalization.CultureInfo.InvariantCulture));
                    c = Color.FromRgb(P(0), P(1), P(2));
                    return true;
                }
            }
            catch
            {
            }
            return false;

            static byte B(string hex, int at) => Convert.ToByte(hex.Substring(at, 2), 16);
        }

        private static Brush[] Load()
        {
            var arr = new Brush[32];
            for (int i = 0; i < arr.Length; i++) arr[i] = Brushes.White;

            // 首选：桥从游戏窗口对象上抄下来的 _colors（最准）
            try
            {
                var json = Path.Combine(AppContext.BaseDirectory, "data", "text-colors.json");
                if (File.Exists(json))
                {
                    var list = System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(json));
                    if (list is not null && list.Length > 0)
                    {
                        for (int i = 0; i < arr.Length && i < list.Length; i++)
                        {
                            if (TryParse(list[i], out var c))
                            {
                                var b = new SolidColorBrush(c);
                                b.Freeze();
                                arr[i] = b;
                            }
                        }
                        return arr;
                    }
                }
            }
            catch
            {
                // 解析失败就继续走图片取样
            }

            BitmapSource? sheet = null;
            try
            {
                // 新版 Window.png 也是加密的，优先读桥导出的解密缓存
                var cached = Path.Combine(AppContext.BaseDirectory, "data", "img", "system", "Window.png");
                if (File.Exists(cached)) sheet = RpgmvpImage.Load(cached);

                if (sheet is null)
                {
                    var exe = GameIcons.GameExeProvider?.Invoke() ?? "";
                    var root = exe.Length > 0 ? Path.GetDirectoryName(exe) ?? "" : "";
                    if (root.Length > 0)
                        sheet = RpgmvpImage.Load(Path.Combine(root, "www", "img", "system", "Window.rpgmvp"));
                }
            }
            catch
            {
                return arr;
            }
            if (sheet is null) return arr;

            BitmapSource src;
            try
            {
                src = sheet.Format == PixelFormats.Bgra32
                    ? sheet
                    : new FormatConvertedBitmap(sheet, PixelFormats.Bgra32, null, 0);
            }
            catch
            {
                return arr;
            }

            var px = new byte[4];
            for (int i = 0; i < arr.Length; i++)
            {
                int x = PaletteX + (i % CellsPerRow) * CellSize;
                int y = PaletteY + (i / CellsPerRow) * CellSize;
                if (x >= src.PixelWidth || y >= src.PixelHeight) continue;
                try
                {
                    src.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), px, 4, 0);
                    var b = new SolidColorBrush(Color.FromRgb(px[2], px[1], px[0]));
                    b.Freeze();
                    arr[i] = b;
                }
                catch
                {
                    // 单格读失败就留白色
                }
            }
            return arr;
        }
    }
}
