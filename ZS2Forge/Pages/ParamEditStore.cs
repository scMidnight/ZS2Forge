using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 基础属性改动台账，落在 data\param-edits.json。
    ///
    /// 为什么不是"我加了多少"一个数：_paramPlus 是游戏和工具共用的槽，
    /// 后期道具、事件、成就都可能调用 addParam 往里写。所以每项记三个数：
    ///   BasePlus  —— 工具第一次介入时那个槽的原值（游戏自己的部分）
    ///   OurDelta  —— 工具累计往里加的量（唯一属于我们的部分）
    ///   Expect    —— BasePlus + OurDelta，用来和真实值比对，判断中间有没有人动过
    /// </summary>
    public sealed class ParamEditStore
    {
        public sealed class Entry
        {
            [JsonPropertyName("basePlus")] public int BasePlus { get; set; }
            [JsonPropertyName("ourDelta")] public int OurDelta { get; set; }
            [JsonPropertyName("expect")] public int Expect { get; set; }
            [JsonPropertyName("at")] public string At { get; set; } = "";

            /// <summary>真实值和预期不符 → 游戏也改过这一项</summary>
            public bool Conflict(int actualPlus) => actualPlus != Expect;
        }

        public sealed class FileShape
        {
            [JsonPropertyName("actors")] public Dictionary<string, Dictionary<string, Entry>> Actors { get; set; } = new();
        }

        private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "data");
        private static readonly string Path_ = Path.Combine(Dir, "param-edits.json");

        private static readonly JsonSerializerOptions Opts = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private FileShape _data = new();

        public static ParamEditStore Load()
        {
            var s = new ParamEditStore();
            try
            {
                if (File.Exists(Path_))
                {
                    var txt = File.ReadAllText(Path_);
                    s._data = JsonSerializer.Deserialize<FileShape>(txt, Opts) ?? new FileShape();
                    s._data.Actors ??= new();
                }
            }
            catch
            {
                // 台账坏了不该拦住功能：当作空台账继续，下次写入会重建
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
                // 落盘失败不影响游戏内已生效的改动
            }
        }

        public Entry? Get(int actorId, int index)
        {
            var a = actorId.ToString(CultureInfo.InvariantCulture);
            var i = index.ToString(CultureInfo.InvariantCulture);
            if (_data.Actors.TryGetValue(a, out var m) && m.TryGetValue(i, out var e)) return e;
            return null;
        }

        public bool HasAny(int actorId) =>
            _data.Actors.TryGetValue(actorId.ToString(CultureInfo.InvariantCulture), out var m) && m.Count > 0;

        public IEnumerable<KeyValuePair<int, Entry>> Of(int actorId)
        {
            if (!_data.Actors.TryGetValue(actorId.ToString(CultureInfo.InvariantCulture), out var m))
                yield break;
            foreach (var kv in m)
                if (int.TryParse(kv.Key, out var idx)) yield return new(idx, kv.Value);
        }

        /// <summary>
        /// 记一次写入。plusBefore / plusAfter 都取自游戏回读，不自己算。
        /// 若写入前真实值和预期不符（游戏动过），先把基线挪到"当前 - 我们的份额"，再叠加本次增量。
        /// </summary>
        public void RecordWrite(int actorId, int index, int plusBefore, int plusAfter)
        {
            var a = actorId.ToString(CultureInfo.InvariantCulture);
            var i = index.ToString(CultureInfo.InvariantCulture);
            if (!_data.Actors.TryGetValue(a, out var m))
            {
                m = new();
                _data.Actors[a] = m;
            }
            if (!m.TryGetValue(i, out var e))
            {
                e = new Entry { BasePlus = plusBefore, OurDelta = 0 };
                m[i] = e;
            }
            else if (e.Conflict(plusBefore))
            {
                // 中间被游戏改过：把基线重新对齐成「当前 - 我们已加的量」
                e.BasePlus = plusBefore - e.OurDelta;
            }

            e.OurDelta += plusAfter - plusBefore;
            e.Expect = e.BasePlus + e.OurDelta;
            e.At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>清零后把台账收回到"没有我们份额"的状态。</summary>
        public void RecordReset(int actorId, int index, int leftPlus)
        {
            if (_data.Actors.TryGetValue(actorId.ToString(CultureInfo.InvariantCulture), out var m) &&
                m.TryGetValue(index.ToString(CultureInfo.InvariantCulture), out var e))
            {
                e.BasePlus = leftPlus;
                e.OurDelta = 0;
                e.Expect = leftPlus;
                e.At = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
        }
    }
}
