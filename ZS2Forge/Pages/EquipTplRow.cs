using System;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 装备模板列表的一行（母版）。图标走 GameIcons，整张图集只解一次。
    /// 角色详情里那个 EquipRow 是「角色身上的装备槽」，两者不是一回事。
    /// </summary>
    public sealed class EquipTplRow
    {
        public EquipTplRow(EquipEntry entry)
        {
            Entry = entry;
        }

        public EquipEntry Entry { get; }

        public string Kind => Entry.Kind;
        public int Id => Entry.Id;
        public string IdText => "#" + Entry.Id.ToString(CultureInfo.InvariantCulture);
        public string Name => Entry.Name;
        public Brush NameBrush => Entry.QualityBrush;
        public string Quality => Entry.Quality;
        public string TypeText => Entry.TypeText;
        public string LevelText => Entry.LevelText;
        /// <summary>母版槽区间，如 3~9（副本生成时会从这里随机取值）</summary>
        public string SlotText => Entry.SlotMax > 0 ? Entry.Slots + "~" + Entry.SlotMax : "";
        public BitmapSource? Icon => GameIcons.Get(Entry.IconIndex);

        /// <summary>搜索命中：id（可带 #）/ 名字 / 部位</summary>
        public bool Match(string q)
        {
            var s = q.TrimStart('#').Trim();
            if (s.Length > 0 && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num)
                && num == Id) return true;
            if (Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (TypeText.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }
}
