using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 物品页的一行。数量会变，其余字段只读（init）。
    /// </summary>
    public sealed class ItemRow : INotifyPropertyChanged
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";

        /// <summary>物品品质号，对应 QualityTable 的物品 13 档</summary>
        public int Quality { get; init; }
        public string QualityText { get; init; } = "";
        /// <summary>名字颜色按品质走，0 档（粗糙）用正常前景色，避免整屏发灰</summary>
        public Brush NameBrush { get; init; } = ActorRow.FgBrush;

        /// <summary>图标索引，-1 = 没有</summary>
        public int IconIndex { get; init; } = -1;
        public BitmapSource? Icon => GameIcons.Get(IconIndex);

        /// <summary>物品描述原文（含游戏控制符），显示前由页面清洗</summary>
        public string Desc { get; init; } = "";

        private long _count;

        public long Count
        {
            get => _count;
            set
            {
                if (_count == value) return;
                _count = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
