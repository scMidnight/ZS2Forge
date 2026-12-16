using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 全局图标取用：www\img\system\IconSet.rpgmvp，16 列，每格 32×32。
    /// 整张图集只解一次，行里按 iconIndex 现裁（2095 件装备全裁会白占内存）。
    /// 游戏路径由 MainWindow 在构造时注入。
    /// 注意：图集为空时不锁死，下次调用还会重试 —— 页面可能比「游戏路径」先就绪。
    /// </summary>
    public static class GameIcons
    {
        public static Func<string>? GameExeProvider;

        private static BitmapSource? _sheet;

        // 裁过的格子留着复用。一张 32×32 才 4KB，512 格顶天 2MB，
        // 但列表滚一遍能裁上千次，不缓存全是白扔给 GC 的。
        private const int CacheCap = 512;
        private static readonly Dictionary<int, BitmapSource> _cache = new();
        private static readonly LinkedList<int> _cacheLru = new();   // 队尾最新，淘汰从队头扔

        /// <summary>游戏换了图集 / 刚导出新图集时调用，下次取图会重新加载。</summary>
        public static void Invalidate()
        {
            _sheet = null;
            _cache.Clear();
            _cacheLru.Clear();
        }

        public static BitmapSource? Get(int iconIndex)
        {
            if (iconIndex < 0) return null;

            if (_cache.TryGetValue(iconIndex, out var hit))
            {
                _cacheLru.Remove(iconIndex);       // 用过就挪到队尾
                _cacheLru.AddLast(iconIndex);
                return hit;
            }

            var sheet = Sheet();
            if (sheet is null) return null;

            var crop = RpgmvpImage.Crop(sheet, iconIndex % 16, iconIndex / 16, 32, 32);
            if (crop is null) return null;

            _cache[iconIndex] = crop;
            _cacheLru.AddLast(iconIndex);
            while (_cacheLru.Count > CacheCap)
            {
                var old = _cacheLru.First!.Value;
                _cacheLru.RemoveFirst();
                _cache.Remove(old);
            }
            return crop;
        }

        private static BitmapSource? Sheet()
        {
            if (_sheet is not null) return _sheet;

            var exe = GameExeProvider?.Invoke() ?? "";
            if (exe.Length == 0) return null;

            var root = Path.GetDirectoryName(exe) ?? "";
            if (root.Length == 0) return null;

            // 首选：桥从游戏里解出来并存到本地的图集（新版图片是加密的，只能让游戏自己解）
            var cache = Path.Combine(AppContext.BaseDirectory, "data", "IconSet.dec.png");
            if (File.Exists(cache))
            {
                _sheet = RpgmvpImage.Load(cache);
                if (_sheet is not null) return _sheet;
            }

            // 新版是明文 IconSet.png（16 列，32px 一格）；旧版是加密的 IconSet.rpgmvp
            var png = Path.Combine(root, "www", "img", "system", "IconSet.png");
            if (File.Exists(png))
            {
                _sheet = RpgmvpImage.Load(png);
                if (_sheet is not null) return _sheet;
            }

            var path = Path.Combine(root, "www", "img", "system", "IconSet.rpgmvp");
            if (!File.Exists(path)) return null;

            _sheet = RpgmvpImage.Load(path);
            return _sheet;
        }
    }
}
