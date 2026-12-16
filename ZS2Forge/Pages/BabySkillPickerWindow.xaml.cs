using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>宠物被动池一条（来自桥 bb.skill.pool 的原始 note）</summary>
    public sealed class BabySkillEntry
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        /// <summary>原始 note，效果和品质都从它算出来</summary>
        public string Note { get; init; } = "";
        public int IconIndex { get; init; }

        public string IdText => "#" + Id;
        public string Effect => BbSkillText.Effect(Note);
        public int Quality => BbSkillText.Quality(Note);
        public string QualityText => BbSkillText.QualityText(Quality);
        public Brush QualityBrush => BbSkillText.QualityBrush(Quality);
    }

    /// <summary>宠物被动选择器：搜索 + 按品质分档，点上就写，写完全在窗内刷新，不关窗。</summary>
    public partial class BabySkillPickerWindow : Window
    {
        private readonly List<BabySkillEntry> _all;
        private readonly Func<int, BitmapSource?>? _iconLoader;
        private readonly HashSet<int> _owned;
        private List<Row> _rows = new();
        private bool _adding;

        /// <summary>父窗口注入的写入入口：给一批技能 id，返回实际加上几个</summary>
        public Func<List<int>, Task<int>>? AddAsync { get; set; }

        /// <summary>本次窗口里有没有成功加过技能（关窗后父窗口据此刷新）</summary>
        public bool AnyAdded { get; private set; }

        public BabySkillPickerWindow(IReadOnlyList<BabySkillEntry> items,
                                     Func<int, BitmapSource?>? iconLoader,
                                     IEnumerable<int> owned)
        {
            InitializeComponent();

            _all = items.ToList();
            _iconLoader = iconLoader;
            _owned = owned is null ? new HashSet<int>() : new HashSet<int>(owned);

            Apply();
            UpdateSelection();
            StatusText.Text = _owned.Count > 0 ? $"已拥有 {_owned.Count} 个" : "";

            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Loaded += (s, e) => SearchBox.Focus();
        }

        private int SelectedQuality
        {
            get
            {
                if (Q2.IsChecked == true) return 2;
                if (Q3.IsChecked == true) return 3;
                if (Q4.IsChecked == true) return 4;
                if (Q5.IsChecked == true) return 5;
                if (Q8.IsChecked == true) return 8;
                return 0;
            }
        }

        private void Apply()
        {
            if (SkillList is null) return;

            var q = (SearchBox?.Text ?? "").Trim();
            var quality = SelectedQuality;

            var rows = new List<Row>();
            foreach (var e in _all)
            {
                if (quality != 0 && e.Quality != quality) continue;
                if (q.Length > 0
                    && !e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !e.Effect.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && e.Id.ToString() != q)
                    continue;

                rows.Add(new Row(e, _iconLoader, _owned.Contains(e.Id)));
            }

            _rows = rows;
            SkillList.ItemsSource = rows;
            CountText.Text = rows.Count == _all.Count
                ? $"共 {_all.Count} 个"
                : $"显示 {rows.Count} / 共 {_all.Count} 个";
        }

        private void UpdateSelection()
        {
            if (AddBtn is null) return;
            var n = SkillList?.SelectedItems?.Count ?? 0;
            SelText.Text = n > 0 ? $"已选 {n}" : "";
            AddBtn.IsEnabled = n > 0 && !_adding;
        }

        /// <summary>和角色页一个路子：点上就直接写，写完不关窗，底部报“加了几个、跳过几个”</summary>
        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            if (_adding || AddAsync is null) return;

            var wanted = new List<int>();
            var ownedHit = 0;
            if (SkillList?.SelectedItems is not null)
                foreach (var o in SkillList.SelectedItems)
                {
                    if (o is not Row r) continue;
                    // 已经有的直接跳过，不往游戏里写
                    if (_owned.Contains(r.Id)) ownedHit++;
                    else if (!wanted.Contains(r.Id)) wanted.Add(r.Id);
                }

            if (wanted.Count == 0)
            {
                StatusText.Text = ownedHit > 0 ? "选中的技能都已经有了，换几个吧" : "一个都没选";
                return;
            }

            _adding = true;
            AddBtn.IsEnabled = false;
            try
            {
                var n = await AddAsync(wanted);
                foreach (var id in wanted) _owned.Add(id);
                if (n > 0) AnyAdded = true;

                var skipped = ownedHit + (wanted.Count - n);
                StatusText.Text = n > 0
                    ? $"已添加 {n} 个" + (skipped > 0 ? $"，跳过 {skipped} 个" : "")
                    : "这批技能没加上（可能已经拥有）";

                SkillList?.UnselectAll();
                Apply();            // 重算「已拥有」标记，刚加的变灰
            }
            catch (Exception ex)
            {
                StatusText.Text = "添加失败：" + ex.Message;
            }
            finally
            {
                _adding = false;
                UpdateSelection();
            }
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

        private void Search_TextChanged(object sender, TextChangedEventArgs e) => Apply();

        private void Filter_Changed(object sender, RoutedEventArgs e) => Apply();

        private void Head_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        public sealed class Row
        {
            private readonly BabySkillEntry _e;
            private readonly Func<int, BitmapSource?>? _loader;
            private readonly bool _owned;
            private BitmapSource? _icon;
            private bool _loaded;

            public Row(BabySkillEntry e, Func<int, BitmapSource?>? loader, bool owned)
            {
                _e = e;
                _loader = loader;
                _owned = owned;
            }

            public int Id => _e.Id;
            public string Name => _e.Name;
            public string Effect => _e.Effect;
            public string IdText => _e.IdText;
            public string QualityText => _e.QualityText;
            public Brush QualityBrush => _e.QualityBrush;
            public Brush NameBrush => _owned ? OwnedBrush : NormalBrush;
            public string OwnedText => _owned ? "已拥有" : "";
            public Visibility OwnedVisibility => _owned ? Visibility.Visible : Visibility.Collapsed;

            public BitmapSource? Icon
            {
                get
                {
                    if (!_loaded)
                    {
                        _loaded = true;
                        _icon = _loader?.Invoke(_e.IconIndex);
                    }
                    return _icon;
                }
            }

            private static readonly Brush NormalBrush = Frozen(0xD6, 0xD6, 0xE2);
            private static readonly Brush OwnedBrush = Frozen(0x66, 0x66, 0x7C);

            private static Brush Frozen(byte r, byte g, byte b)
            {
                var br = new SolidColorBrush(Color.FromRgb(r, g, b));
                br.Freeze();
                return br;
            }
        }
    }
}
