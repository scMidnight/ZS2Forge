using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>详情弹框里的小行模型，只给 ItemsControl 绑定用</summary>
    public sealed class ParamRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void Raise(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private string _value = "";
        private string _input = "";
        private string _plusText = "";

        public string Name { get; set; } = "";

        /// <summary>param 下标 0~7；-1 表示这一行只读，不显示加减和输入框</summary>
        public int Index { get; set; } = -1;

        /// <summary>当前游戏里的实际值（只读展示，也是「输入是否改过」的比较基准）</summary>
        public string Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                _input = value;          // 游戏值刷新时，输入框跟着回到实际值
                Raise(nameof(Value));
                Raise(nameof(Input));
                Raise(nameof(CanApply));
            }
        }

        /// <summary>输入框里的目标值（允许暂时和实际值不同，点应用才提交）</summary>
        public string Input
        {
            get => _input;
            set
            {
                if (_input == value) return;
                _input = value;
                Raise(nameof(Input));
                Raise(nameof(CanApply));
            }
        }

        /// <summary>工具写入的增量，形如 "+30"；为 0 时为空串，不占位</summary>
        public string PlusText
        {
            get => _plusText;
            set
            {
                if (_plusText == value) return;
                _plusText = value;
                Raise(nameof(PlusText));
                Raise(nameof(HasPlus));
            }
        }

        public bool Editable => Index >= 0;

        /// <summary>斑马纹底色：两列布局时每两项算一整行，偶数行涂一层极淡背景</summary>
        public Brush Shade { get; set; } = Brushes.Transparent;
        public Visibility EditVisibility => Editable ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ViewVisibility => Editable ? Visibility.Collapsed : Visibility.Visible;
        public bool HasPlus => _plusText.Length > 0;

        /// <summary>输入框内容有效且和实际值不同 → 应用按钮可点</summary>
        public bool CanApply =>
            Editable && _input.Trim().Length > 0 && int.TryParse(_input.Trim(), out _)
            && _input.Trim() != _value;
    }

    /// <summary>还原基础属性的结果，给弹框刷新用</summary>
    public sealed class ParamResetResult
    {
        public int Count { get; set; }
        /// <summary>真实值和台账预期不符的项数（游戏自己也改过）</summary>
        public int Conflicts { get; set; }
        public List<(int Index, int Value)> Values { get; } = new();
    }

    public sealed class EquipRow
    {
        public string Slot { get; set; } = "";
        public string Item { get; set; } = "";
        /// <summary>副本 id（0 = 空槽），双击开详情用</summary>
        public int Id { get; set; }
        /// <summary>w 武器 / a 防具（空槽为空串），两张表 id 段重叠必须带</summary>
        public string Kind { get; set; } = "";
        /// <summary>图标索引，-1 = 没有</summary>
        public int IconIndex { get; set; } = -1;
        public System.Windows.Media.Imaging.BitmapSource? Icon => GameIcons.Get(IconIndex);
        /// <summary>有装备的槽位给手型，空槽保持箭头</summary>
        public System.Windows.Input.Cursor Cursor =>
            Id > 0 ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
        /// <summary>空槽用暗色，实槽用稀有度色（无品质段则用正常前景色）</summary>
        public Brush ItemBrush { get; set; } = ActorRow.FgBrush;
        /// <summary>斑马纹底色，和属性页同一套</summary>
        public Brush Shade { get; set; } = Brushes.Transparent;
    }

    public sealed class SkillRow
    {
        public int Id { get; set; }
        public BitmapSource? Icon { get; set; }
        public string Name { get; set; } = "";
        public string Cost { get; set; } = "";
        public string Desc { get; set; } = "";
        /// <summary>来源徽章，如「路线①」「技能书」「装备」</summary>
        public string Badge { get; set; } = "";
        public Brush BadgeBrush { get; set; } = ActorRow.DimBrush;
        /// <summary>只有真正记在 _skills 里的技能才能移除（职业自带、装备给的不算）</summary>
        public bool CanRemove { get; set; }
        public Visibility RemoveVisibility => CanRemove ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>没类型名时连徽章一起藏掉，别留个空框</summary>
        public Visibility BadgeVisibility => Badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>组内隔行极淡底色，长列表不串行</summary>
        public Brush Shade { get; set; } = Brushes.Transparent;
    }

    /// <summary>技能按来源分组：学习路线 / 技能书 / 装备与职业 / 常驻</summary>
    public sealed class SkillGroup
    {
        public string Title { get; set; } = "";
        public List<SkillRow> Items { get; set; } = new();
    }

    public sealed class StateRow
    {
        public BitmapSource? Icon { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>成长页的「名称 - 值」一行</summary>
    public sealed class GrowRow
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "—";
        public Brush ValueBrush { get; set; } = ActorRow.FgBrush;
    }
}
