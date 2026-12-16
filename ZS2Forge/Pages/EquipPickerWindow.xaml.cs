using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 装备模板弹窗：只列母版，选中一件 + 数量，走 equip.add 生成副本进背包。
    /// 生成时用游戏官方入口 gainIndependentItem，会自动分配新 id、随机数值、不花钱。
    /// </summary>
    public partial class EquipPickerWindow : Window
    {
        private readonly List<EquipEntry> _all;
        private readonly Func<EquipEntry, int, Task<List<int>>>? _addAsync;
        private bool _busy;
        /// <summary>等级排序方向：true = 从高到低，false = 从低到高（默认升序）</summary>
        private bool _levelDesc;

        /// <summary>本次是否成功加过装备（关窗后调用方可据此提示）</summary>
        public bool AnyAdded { get; private set; }

        public EquipPickerWindow(IReadOnlyList<EquipEntry> items,
                                 Func<EquipEntry, int, Task<List<int>>>? addAsync)
        {
            InitializeComponent();

            _all = items.ToList();
            _addAsync = addAsync;

            TotalText.Text = $"共 {_all.Count} 个模板";
            if (_addAsync is null) StatusText.Text = "桥未连接，只能看不能加";

            // 部位下拉：全部 + 目录里出现过的部位
            var parts = new List<string> { "全部" };
            foreach (var e in _all)
                if (e.Type.Length > 0 && !parts.Contains(e.Type)) parts.Add(e.Type);

            PartBox.ItemsSource = parts;
            PartBox.SelectedIndex = 0;

            Apply();
            UpdateSelection();

            PreviewKeyDown += OnKeyDown;
            Loaded += (s, e) => SearchBox.Focus();
        }

        private string SelectedPart =>
            PartBox?.SelectedItem is string s && s != "全部" ? s : "";

        private void Apply()
        {
            if (EquipList is null) return;   // InitializeComponent 期间

            var q = (SearchBox?.Text ?? "").Trim();
            var part = SelectedPart;

            var rows = _all
                .Where(e => part.Length == 0 || e.Type == part)
                .Where(e => q.Length == 0 || Match(e, q))
                .ToList();

            rows = (_levelDesc
                    ? rows.OrderByDescending(e => e.Level).ThenByDescending(e => e.Id)
                    : rows.OrderBy(e => e.Level).ThenBy(e => e.Id))
                .ToList();

            EquipList.ItemsSource = rows.Select(e => new EquipTplRow(e)).ToList();
            CountTextSet(rows.Count);
        }

        private void CountTextSet(int shown)
        {
            TotalText.Text = shown == _all.Count
                ? $"共 {_all.Count} 个模板"
                : $"显示 {shown} / 共 {_all.Count} 个模板";
        }

        /// <summary>搜索：id（可带 #）/ 名字 / 部位</summary>
        private static bool Match(EquipEntry e, string q)
        {
            var s = q.TrimStart('#').Trim();
            if (s.Length > 0 && int.TryParse(s, out var num) && num == e.Id) return true;
            if (e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (e.Type.Length > 0 && e.Type.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private void UpdateSelection()
        {
            if (AddBtn is null) return;
            var picked = EquipList?.SelectedItem is EquipTplRow;
            AddBtn.IsEnabled = !_busy && _addAsync is not null && picked;
        }

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _addAsync is null) return;
            if (EquipList?.SelectedItem is not EquipTplRow row)
            {
                StatusText.Text = "先在列表里选一件";
                return;
            }

            if (!int.TryParse((CountBox.Text ?? "").Trim(), out var count) || count <= 0 || count > 99)
            {
                StatusText.Text = "数量填 1~99";
                return;
            }

            _busy = true;
            AddBtn.IsEnabled = false;
            try
            {
                var ids = await _addAsync(row.Entry, count);
                if (ids.Count > 0)
                {
                    AnyAdded = true;
                    StatusText.Text = "已生成 " + string.Join("、", ids.Select(i => "#" + i))
                        + "（去游戏背包里看）";
                }
                else
                {
                    StatusText.Text = "没生成任何东西，检查游戏是否在运行";
                }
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

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EquipList?.SelectedItem is EquipTplRow r)
            {
                var slot = r.Entry.SlotMax > 0
                    ? $"  ·  槽 {r.Entry.Slots}~{r.Entry.SlotMax}"
                    : "";
                StatusText.Text = $"当前：{r.Name}  ·  {r.TypeText}{slot}";
            }
            UpdateSelection();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e) => Apply();

        private void Part_Changed(object sender, SelectionChangedEventArgs e) => Apply();

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            _levelDesc = !_levelDesc;
            SortBtn.Content = _levelDesc ? "等级 ↓" : "等级 ↑";
            Apply();
        }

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
    }
}
