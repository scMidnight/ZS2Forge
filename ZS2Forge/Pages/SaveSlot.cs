using System;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 下拉框里的一行：槽位编号 + 存档摘要。
    /// 数据来自游戏的 global.rpgsave 索引，只有游玩时长和时间戳可用；
    /// 那个 characters 存的是头像文件名，不是角色名，所以不用。
    /// </summary>
    public class SaveSlot
    {
        public int Id { get; init; }
        public bool Exists { get; init; }
        public string Playtime { get; init; } = "";
        public long Time { get; init; }

        /// <summary>下拉框里显示的文字：槽 10   12-02 15:53（00:04:05）</summary>
        public string Display
        {
            get
            {
                if (!Exists) return $"槽 {Id}   （空）";

                var when = Time > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(Time).LocalDateTime.ToString("MM-dd HH:mm")
                    : "";
                var played = Playtime.Length > 0 ? $"（{Playtime}）" : "";

                var tail = when + played;
                return tail.Length > 0 ? $"槽 {Id}   {tail}" : $"槽 {Id}";
            }
        }

        public override string ToString() => Display;
    }
}
