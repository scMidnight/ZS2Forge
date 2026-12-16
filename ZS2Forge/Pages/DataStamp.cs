using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 数据表指纹的本地存档。进图后拿桥上的有效条目数和这里比对，
    /// 对不上就说明换了模式或换了游戏版本，得把三张目录重导一遍。
    /// </summary>
    public static class DataStamp
    {
        private static string FilePath =>
            System.IO.Path.Combine(AppContext.BaseDirectory, "data", "data-catalog-stamp.json");

        public static Dictionary<string, int>? Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<Dictionary<string, int>>(json);
            }
            catch
            {
                return null;
            }
        }

        public static void Save(Dictionary<string, int> stamp)
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(FilePath);
                if (dir != null) Directory.CreateDirectory(dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(stamp));
            }
            catch
            {
                // 存不下来就算了，下次顶多再重导一次
            }
        }

        /// <summary>两边键集合和值都一样才算没变。</summary>
        public static bool Same(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var kv in a)
            {
                if (!b.TryGetValue(kv.Key, out var v) || v != kv.Value) return false;
            }
            return true;
        }
    }
}
