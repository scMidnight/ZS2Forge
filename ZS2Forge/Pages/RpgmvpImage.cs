using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 读游戏里的 .rpgmvp 图片。
    /// 头 16 字节是 "RPGMV" 假头，直接丢掉；
    /// 接着的 16 字节被 key 异或过，解一下；
    /// 再往后的数据是明文 PNG，不动。
    /// </summary>
    public static class RpgmvpImage
    {
        /// <summary>游戏运行时 $dataSystem.encryptionKey</summary>
        public const string DefaultKey = "196b0f14eba66e10fba74dbf9e99c22f";

        public static BitmapSource? Load(string filePath, string keyHex = DefaultKey)
        {
            try
            {
                if (!File.Exists(filePath)) return null;
                var data = File.ReadAllBytes(filePath);

                // 新版游戏部分图片改成明文 PNG 了，直接就是完整文件，不能再当加密图剥头
                var isPlainPng = data.Length > 8
                    && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;

                var png = isPlainPng ? data : Decrypt(data, keyHex);
                if (png is null) return null;

                using var ms = new MemoryStream(png);
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>从图集里按格子裁一块：col / row 从 0 数</summary>
        public static BitmapSource? Crop(BitmapSource? sheet, int col, int row, int cellW, int cellH)
        {
            if (sheet is null || col < 0 || row < 0 || cellW <= 0 || cellH <= 0) return null;
            int x = col * cellW, y = row * cellH;
            if (x + cellW > sheet.PixelWidth || y + cellH > sheet.PixelHeight) return null;
            var crop = new CroppedBitmap(sheet, new Int32Rect(x, y, cellW, cellH));
            crop.Freeze();
            return crop;
        }

        private static byte[]? Decrypt(byte[] data, string keyHex)
        {
            if (data.Length <= 16 || string.IsNullOrEmpty(keyHex)) return null;

            var key = HexToBytes(keyHex);
            if (key is null || key.Length == 0) return null;

            var png = new byte[data.Length - 16];
            Array.Copy(data, 16, png, 0, png.Length);

            // 只有最前面这 16 字节是乱的，其余保持原样
            var n = Math.Min(16, png.Length);
            for (int i = 0; i < n; i++)
            {
                png[i] ^= key[i % key.Length];
            }
            return png;
        }

        private static byte[]? HexToBytes(string hex)
        {
            if (hex.Length % 2 != 0) return null;
            try
            {
                var bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                }
                return bytes;
            }
            catch
            {
                return null;
            }
        }
    }
}
