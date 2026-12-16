using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 技能目录弹窗。
    /// 数据来自 data\skill-catalog.json（同效副本已合并、空壳已剔除）。
    /// 交互：单击多选，只有底部「添加选中」按钮会真正写入，双击和回车不做任何事。
    /// </summary>
    public partial class SkillPickerWindow : Window
    {
        private readonly List<SkillEntry> _all;
        private readonly Func<int, BitmapSource?>? _iconLoader;
        private readonly HashSet<int> _owned;
        private readonly HashSet<int> _learnable;
        private readonly string _actorName;
        private readonly Func<List<int>, Task<int>>? _addAsync;
        private bool _busy;

        /// <summary>本次是否成功加过技能（关窗后详情页据此刷新）</summary>
        public bool AnyAdded { get; private set; }
        public int AddedCount { get; private set; }

        public SkillPickerWindow(IReadOnlyList<SkillEntry> items,
                                 Func<int, BitmapSource?>? iconLoader,
                                 IEnumerable<int>? owned,
                                 IEnumerable<int>? learnable,
                                 string actorName,
                                 Func<List<int>, Task<int>>? addAsync)
        {
            InitializeComponent();

            _all = items.ToList();
            _iconLoader = iconLoader;
            _owned = owned is null ? new HashSet<int>() : new HashSet<int>(owned);
            _learnable = learnable is null ? new HashSet<int>() : new HashSet<int>(learnable);
            _actorName = actorName ?? "";
            _addAsync = addAsync;

            TotalText.Text = $"共 {_all.Count} 条";
            if (_addAsync is null) StatusText.Text = "桥未连接，只能看不能加";

            Apply();
            UpdateSelection();

            PreviewKeyDown += OnKeyDown;
            Loaded += (s, e) => SearchBox.Focus();
        }

        private int SelectedType
        {
            get
            {
                if (TypeSkill.IsChecked == true) return 1;
                if (TypeMagic.IsChecked == true) return 2;
                if (TypeTrait.IsChecked == true) return 3;
                if (TypePassive.IsChecked == true) return 4;
                return 0;
            }
        }

        private void Apply()
        {
            if (SkillList is null) return;   // InitializeComponent 期间

            var q = (SearchBox?.Text ?? "").Trim();
            var t = SelectedType;

            var rows = new List<SkillRowView>();
            foreach (var e in _all)
            {
                if (t != 0 && e.StypeId != t) continue;
                if (q.Length > 0 && !e.Match(q)) continue;
                // by 是权威来源：列出所有能通过学习路线拿到它的角色
                // JSON 里没有 by（旧数据）时，退回当前角色的实时集合，至少不空白
                var fallback = e.By.Count == 0 && _learnable.Contains(e.Id);
                rows.Add(new SkillRowView(e, _iconLoader, _owned.Contains(e.Id), fallback, _actorName));
            }

            SkillList.ItemsSource = rows;
            CountText.Text = rows.Count == _all.Count
                ? $"显示全部 {_all.Count} 条"
                : $"显示 {rows.Count} / 共 {_all.Count} 条";
        }

        // ---- 选择与添加 ----

        private void UpdateSelection()
        {
            if (AddBtn is null) return;
            var n = SkillList?.SelectedItems?.Count ?? 0;
            SelText.Text = n > 0 ? $"已选 {n}" : "";
            AddBtn.IsEnabled = !_busy && _addAsync is not null && n > 0;
        }

        /// <summary>要添加的 id：只取勾选中的项（没有勾选就不加）</summary>
        private List<int> CollectIds()
        {
            var ids = new List<int>();
            if (SkillList?.SelectedItems is not null)
                foreach (var o in SkillList.SelectedItems)
                    if (o is SkillRowView r) ids.Add(r.Id);
            return ids;
        }

        private async Task AddAsync(List<int> ids)
        {
            if (_busy || _addAsync is null) return;

            var picked = ids.Count;
            ids = ids.Where(x => x > 0 && !_owned.Contains(x)).Distinct().ToList();
            var dropped = picked - ids.Count;
            if (ids.Count == 0)
            {
                StatusText.Text = "选中的技能已经在身上了";
                return;
            }

            _busy = true;
            AddBtn.IsEnabled = false;
            try
            {
                var n = await _addAsync(ids);
                foreach (var id in ids) _owned.Add(id);
                AnyAdded = true;
                AddedCount += n;
                var skipped = dropped + (ids.Count - n);
                StatusText.Text = n > 0
                    ? $"已添加 {n} 个" + (skipped > 0 ? $"，跳过 {skipped} 个已拥有" : "")
                    : "这些技能已经有了";
                Apply();               // 重算「已拥有」标记
            }
            catch (Exception ex)
            {
                StatusText.Text = "添加失败：" + ex.Message;
            }
            finally
            {
                _busy = false;
                UpdateSelection();
            }
        }

        private async void Add_Click(object sender, RoutedEventArgs e) => await AddAsync(CollectIds());

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

        private void Search_TextChanged(object sender, TextChangedEventArgs e) => Apply();

        private void Filter_Changed(object sender, RoutedEventArgs e) => Apply();

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Close();
        }

        private void Head_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>列表行：把 SkillEntry 摊平成绑定字段，图标延迟到首次可见才裁</summary>
        public sealed class SkillRowView
        {
            private static readonly Brush NormalName = Paint.TextTitle;
            private static readonly Brush OwnedName = Paint.TextDim;

            private readonly SkillEntry _e;
            private readonly Func<int, BitmapSource?>? _loader;
            private readonly bool _owned;
            private readonly bool _learnable;
            private readonly string _actorName;
            private BitmapSource? _icon;
            private bool _iconLoaded;

            public SkillRowView(SkillEntry e, Func<int, BitmapSource?>? loader,
                                bool owned, bool learnable, string actorName)
            {
                _e = e;
                _loader = loader;
                _owned = owned;
                _learnable = learnable;
                _actorName = actorName;
            }

            public int Id => _e.Id;
            public string Name => _e.Name;
            public string IdText => "#" + _e.Id;
            public string Tier => _e.Tier;
            public string Quality => _e.Quality;
            public Brush QualityBrush => _e.QualityBrush;
            /// <summary>
            /// 「艾坤可学」这种标记：列出所有学习路线里有它的角色，跟当前打开的是谁无关。
            /// 多个角色时写成「艾坤、绿司机可学」，超过两个收成「艾坤、绿司机等4人可学」。
            /// </summary>
            public string LearnText
            {
                get
                {
                    if (_e.By.Count > 0)
                    {
                        var names = _e.By;
                        var head = names.Count <= 2
                            ? string.Join("、", names)
                            : names[0] + "、" + names[1] + "等" + names.Count + "人";
                        return head + "可学";
                    }
                    // 旧数据没有 by 时，只知道当前角色
                    return _learnable ? ((_actorName.Length > 0 ? _actorName : "") + "可学") : "";
                }
            }
            public Visibility LearnVisibility =>
                LearnText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            public string CopyText => _e.CopyText;
            public string Detail => _e.Detail;
            public string RightText => _e.RightText;
            public string OwnedText => _owned ? "已拥有" : "";
            public Brush NameBrush => _owned ? OwnedName : NormalName;

            public BitmapSource? Icon
            {
                get
                {
                    if (!_iconLoaded)
                    {
                        _iconLoaded = true;
                        _icon = _loader?.Invoke(_e.IconIndex);
                    }
                    return _icon;
                }
            }
        }
    }
}
