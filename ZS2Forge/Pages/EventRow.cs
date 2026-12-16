using System;
using System.Collections.Generic;
using System.Text;

namespace ZS2Forge.Pages
{
    public class EventRow
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Chara { get; init; } = "";
        public int X { get; init; }
        public int Y { get; init; }
        public int Trigger { get; init; }

        public string PosText => $"({X},{Y})";

        public string TriggerText => Trigger switch
        {
            0 => "按确认键",
            1 => "踩上去",
            2 => "被事件碰",
            3 => "自动",
            4 => "并行",
            _ => "?"
        };
    }
}
