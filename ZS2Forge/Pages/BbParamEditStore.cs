using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 宝宝基础属性的改动台账，落在 data\bb-param-edits.json。
    ///
    /// 宝宝的 _paramPlus 是小数（32.4 这种），不能照角色那份整数台账抄。
    /// 这里只记两个数：Base = 工具第一次动手前那项的 param 值，Last = 工具最后写成的值。
    /// 还原就是把 param 设回 Base，"没有改动"就看有没有记录。
    /// </summary>
    public sealed class BbParamEditStore
    {
        public sealed class Entry
        {
            [JsonPropertyName("base")] public double Base { get; set; }
            [JsonPropertyName("last")] public double Last { get; set; }
            [JsonPropertyName("at")] public string At { get; set; } = "";

            /// <summary>真实值和工具最后写的对不上 → 游戏中间也改过</summary>
            public bool Conflict(double actual) => Math.Abs(actual - Last) > 0.01;
        }

        public sealed class FileShape
        {
            [JsonPropertyName("babies")] public Dictionary<string, Dictionary<string, Entry>> Babies { get; set; } = new();
        }

        private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "data");
        private static readonly string Path_ = Path.Combine(Dir, "bb-param-edits.json");

        private static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private FileShape _data = new();

        private static string KeyOf(int actorId) => "bb" + actorId.ToString(CultureInfo.InvariantCulture);

        public static BbParamEditStore Load()
        {
            var s = new BbParamEditStore();
            try
            {
                if (File.Exists(Path_))
                {
                    var txt = File.ReadAllText(Path_);
                    s._data = JsonSerializer.Deserialize<FileShape>(txt, Opts) ?? new FileShape();
                    s._data.Babies ??= new();
                }
            }
            catch
            {
                s._data = new FileShape();
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(Path_, JsonSerializer.Serialize(_data, Opts));
            }
            catch
            {
                // 落盘失败不影响已经生效的改动
            }
        }

        public bool HasAny(int actorId) =>
            _data.Babies.TryGetValue(KeyOf(actorId), out var m) && m.Count > 0;

        public IEnumerable<KeyValuePair<int, Entry>> Of(int actorId)
        {
            if (!_data.Babies.TryGetValue(KeyOf(actorId), out var m)) yield break;
            foreach (var kv in m)
                if (int.TryParse(kv.Key, out var idx)) yield return new(idx, kv.Value);
        }

        /// <summary>记一次写入：before/after 都取游戏回读的 param 值</summary>
        public void RecordWrite(int actorId, int index, double before, double after)
        {
            var k = KeyOf(actorId);
            var i = index.ToString(CultureInfo.InvariantCulture);
            if (!_data.Babies.TryGetValue(k, out var m))
            {
                m = new();
                _data.Babies[k] = m;
            }
            if (!m.TryGetValue(i, out var e))
            {
                e = new Entry { Base = before, Last = after };
                m[i] = e;
            }
            else
            {
                // 游戏在中间动过就不用管：Base 保持最初那份，还原时照样回得去
                e.Last = after;
            }
            e.At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>还原后清掉这一项，回到"没有改动"</summary>
        public void Remove(int actorId, int index)
        {
            if (_data.Babies.TryGetValue(KeyOf(actorId), out var m))
            {
                m.Remove(index.ToString(CultureInfo.InvariantCulture));
                if (m.Count == 0) _data.Babies.Remove(KeyOf(actorId));
            }
        }
    }
}
