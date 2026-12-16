using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 角色详情独立小窗。放在独立 Window 里而不是主界面 Tab 里，
    /// 因为 TabControl 的内容区会裁剪子元素，弹框永远显示不全。
    /// 结构：固定头部（头像/名字/品质/昵称/经验）+ 四个 tab（属性/装备/技能/成长）。
    /// </summary>
    public partial class ActorDetailWindow : Window
    {
        public ActorDetailWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var owner = Owner;
            if (owner is null) return;
            // 主窗小于弹窗时收缩，别越界
            if (owner.ActualWidth > 60)
                Width = Math.Min(Width, Math.Max(460, owner.ActualWidth - 12));
            if (owner.ActualHeight > 60)
                Height = Math.Min(Height, Math.Max(420, owner.ActualHeight - 12));
        }

        public void FillHeader(string name, int quality, string nickname,
                               int level, int exp, int nextExp, int tp, int mtp,
                               double expRatio, BitmapSource? face)
        {
            NameText.Text = name;
            LvText.Text = "Lv " + level;

            // 品质徽章：角色用角色表取名，颜色仍走同一条色表
            if (quality > 0)
            {
                var brush = QualityTable.BrushOf(quality);
                QualityText.Text = QualityTable.NameOfActor(quality);
                QualityText.Foreground = brush;
                QualityBadge.BorderBrush = brush;
                QualityBadge.Visibility = Visibility.Visible;
            }
            else
            {
                QualityBadge.Visibility = Visibility.Collapsed;
            }

            if (nickname.Length > 0)
            {
                NickText.Text = nickname;
                NickHost.Visibility = Visibility.Visible;
            }
            else
            {
                NickHost.Visibility = Visibility.Collapsed;
            }

            // 经验：数字 + 百分比 + 进度条
            ExpText.Text = exp.ToString("N0") + " / " + nextExp.ToString("N0");
            var r = double.IsNaN(expRatio) ? 0 : Math.Clamp(expRatio, 0, 1);
            ExpPct.Text = (r * 100).ToString("0.#") + "%";
            ExpFill.Width = new GridLength(r, GridUnitType.Star);
            ExpRest.Width = new GridLength(1 - r, GridUnitType.Star);

            TpText.Text = tp + " / " + mtp;

            Avatar.Source = face;
        }

        public void FillAttributes(List<ParamRow> prms)
        {
            ParamList.ItemsSource = prms;
        }

        // ---- 基础属性：写 _paramPlus 增量 ----

        /// <summary>由调用方注入：把第 index 项设成 value，返回（实际值, 工具增量）。</summary>
        public Func<int, int, Task<(int value, int plus)>>? SetParamAsync;

        /// <summary>由调用方注入：还原本角色所有工具改动。</summary>
        public Func<Task<ParamResetResult>>? ResetParamsAsync;

        private bool _paramBusy;

        private static ParamRow? RowOf(object sender) =>
            (sender as FrameworkElement)?.Tag as ParamRow;

        private async void ParamMinus_Click(object sender, RoutedEventArgs e) =>
            await NudgeAsync(RowOf(sender), -1);

        private async void ParamPlus_Click(object sender, RoutedEventArgs e) =>
            await NudgeAsync(RowOf(sender), +1);

        private async void ParamApply_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row is null || !row.CanApply) return;
            if (!int.TryParse(row.Input.Trim(), out var target)) return;
            await WriteParamAsync(row, target);
        }

        private async Task NudgeAsync(ParamRow? row, int delta)
        {
            if (row is null) return;
            if (!int.TryParse(row.Value, out var cur)) return;
            await WriteParamAsync(row, cur + delta);
        }

        private async Task WriteParamAsync(ParamRow row, int target)
        {
            if (_paramBusy || SetParamAsync is null) return;
            if (target < 0) target = 0;

            _paramBusy = true;
            try
            {
                var (value, plus) = await SetParamAsync(row.Index, target);
                row.Value = value.ToString();
                row.PlusText = plus == 0 ? "" : plus > 0 ? "+" + plus : plus.ToString();

                // 写入会让台账从「无改动」变「有改动」，按钮状态得跟着走，否则一直是灰的
                HasToolEdits = plus != 0;
                ParamResetBtn.IsEnabled = HasToolEdits && ResetParamsAsync is not null;
                ParamResetHint.Text = HasToolEdits ? "" : "没有改动";

                Log?.Invoke($"[+] {row.Name} → {value}" + (plus == 0 ? "" : $"（工具 {plus:+#;-#;0}）"));
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 改属性失败：" + ex.Message);
            }
            finally
            {
                _paramBusy = false;
            }
        }

        private async void ParamReset_Click(object sender, RoutedEventArgs e)
        {
            if (ResetParamsAsync is null || _paramBusy) return;
            _paramBusy = true;
            ParamResetBtn.IsEnabled = false;
            try
            {
                var r = await ResetParamsAsync();
                var rows = ParamList.ItemsSource as List<ParamRow>;
                foreach (var (idx, val) in r.Values)
                {
                    var row = rows?.Find(x => x.Index == idx);
                    if (row is null) continue;
                    row.Value = val.ToString();
                    row.PlusText = "";
                }
                ParamResetBtn.IsEnabled = false;
                HasToolEdits = false;
                ParamResetHint.Text = r.Count == 0
                    ? "没有改动"
                    : $"已还原 {r.Count} 项" +
                      (r.Conflicts > 0 ? $"（{r.Conflicts} 项游戏也改过，已保留游戏部分）" : "");
                Log?.Invoke($"[+] 还原基础属性：{r.Count} 项");
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 还原失败：" + ex.Message);
            }
            finally
            {
                _paramBusy = false;
            }
        }

        /// <summary>这一行是否还有工具写入的份额（决定还原按钮能不能点）</summary>
        public bool HasToolEdits { get; private set; }

        public void MarkToolEdits(bool any, string hint = "")
        {
            HasToolEdits = any;
            ParamResetBtn.IsEnabled = any && ResetParamsAsync is not null;
            if (hint.Length > 0) ParamResetHint.Text = hint;
            else ParamResetHint.Text = any ? "" : "没有改动";
        }

        // ---- 天赋点：只改「手里还剩多少点」，不碰节点等级 ----

        /// <summary>当前可用天赋点（面板显示用）。</summary>
        public int Sp { get; private set; }

        /// <summary>由调用方注入：把天赋点设成 value，返回桥回读到的实际值。</summary>
        public Func<int, Task<int>>? SetSpAsync;

        public Action<string>? Log;

        private bool _spBusy;

        public void FillSp(int sp)
        {
            Sp = sp;
            SpText.Text = sp.ToString();
            var can = SetSpAsync is not null;
            SpMinus.IsEnabled = can;
            SpPlus.IsEnabled = can;
        }

        private async void SpMinus_Click(object sender, RoutedEventArgs e) => await StepSpAsync(-1);

        private async void SpPlus_Click(object sender, RoutedEventArgs e) => await StepSpAsync(+1);

        private async Task StepSpAsync(int delta)
        {
            if (_spBusy || SetSpAsync is null) return;
            // 上限先卡 999：点数是脚本写进去的，没有游戏内上限兜底，别按坏自己存档
            var target = Math.Clamp(Sp + delta, 0, 999);
            if (target == Sp) return;

            _spBusy = true;
            SpMinus.IsEnabled = false;
            SpPlus.IsEnabled = false;
            try
            {
                var now = await SetSpAsync(target);
                Sp = now;
                SpText.Text = now.ToString();
                Log?.Invoke($"[+] 天赋点 {target - delta} → {now}");
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 改天赋点失败：" + ex.Message);
            }
            finally
            {
                _spBusy = false;
                SpMinus.IsEnabled = true;
                SpPlus.IsEnabled = true;
            }
        }

        public void FillEquips(List<EquipRow> equips)
        {
            EquipList.ItemsSource = equips;
        }

        // ---- 装备详情（双击槽位） ----

        private void EquipList_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount != 1) return;

            var row = FindEquipRow(e.OriginalSource as DependencyObject);
            if (row is null || row.Id <= 0 || row.Kind.Length == 0) return;

            var win = new EquipDetailWindow(row.Kind, row.Id, Log) { Owner = this };
            win.ShowDialog();

            // 改过参数就把角色详情重拉一遍，属性可能跟着变
            if (win.Changed && ReloadAsync is not null) _ = ReloadAsync();
        }

        private static EquipRow? FindEquipRow(DependencyObject? d)
        {
            while (d is not null)
            {
                if (d is FrameworkElement fe && fe.DataContext is EquipRow r) return r;
                d = VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        public void FillSkills(List<SkillGroup> groups)
        {
            SkillGroups.ItemsSource = groups;
        }

        // ---- 技能目录弹窗 ----

        /// <summary>由调用方注入：按图标号取 32×32 图标（图集在游戏目录里）</summary>
        public Func<int, BitmapSource?>? IconLoader;

        /// <summary>角色当前身上的技能 id（含职业给的），用来标「已拥有」</summary>
        public HashSet<int>? OwnedSkillIds;

        /// <summary>这个角色的学习路线里能学到的技能 id，用来在目录里标「可学」</summary>
        public HashSet<int>? LearnableSkillIds;

        /// <summary>由调用方注入：把技能加进 _skills，返回真正加上的个数</summary>
        public Func<List<int>, Task<int>>? AddSkillsAsync;

        /// <summary>由调用方注入：重新拉一次 actor.detail 并把界面填回去</summary>
        public Func<Task>? ReloadAsync;

        private async void SkillAdd_Click(object sender, RoutedEventArgs e)
        {
            await SkillCatalog.EnsureAsync();

            if (SkillCatalog.Items.Count == 0)
            {
                var why = SkillCatalog.Error.Length > 0 ? SkillCatalog.Error : "技能目录是空的";
                Log?.Invoke("[!] " + why);
                return;
            }

            var picker = new SkillPickerWindow(
                SkillCatalog.Items, IconLoader, OwnedSkillIds, LearnableSkillIds,
                NameText.Text, AddSkillsAsync)
            { Owner = this };

            picker.ShowDialog();

            if (!picker.AnyAdded) return;

            Log?.Invoke($"[+] 添加技能 {picker.AddedCount} 个");

            // 加完重拉详情，技能列表立刻能看到新条目
            if (ReloadAsync is not null)
            {
                try { await ReloadAsync(); }
                catch (Exception ex) { Log?.Invoke("[!] 刷新详情失败：" + ex.Message); }
            }
        }

        // ---- 移除技能 ----

        /// <summary>由调用方注入：把技能从 _skills 里去掉，返回真正去掉的个数</summary>
        public Func<int, Task<int>>? RemoveSkillAsync;

        private bool _skillBusy;

        private async void SkillRemove_Click(object sender, RoutedEventArgs e)
        {
            if (_skillBusy || RemoveSkillAsync is null) return;
            if ((sender as FrameworkElement)?.Tag is not SkillRow row) return;

            _skillBusy = true;
            try
            {
                var n = await RemoveSkillAsync(row.Id);
                if (n > 0) Log?.Invoke($"[+] 移除技能 {row.Name}（#{row.Id}）");
                else Log?.Invoke($"[!] {row.Name}（#{row.Id}）没移除掉：职业或装备自带的技能不记在角色身上");

                if (ReloadAsync is not null) await ReloadAsync();
            }
            catch (Exception ex)
            {
                Log?.Invoke("[!] 移除技能失败：" + ex.Message);
            }
            finally
            {
                _skillBusy = false;
            }
        }

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (BasePanel is null) return;   // InitializeComponent 期间的过早触发
            var tag = (sender as FrameworkElement)?.Tag?.ToString() ?? "0";
            BasePanel.Visibility = tag == "0" ? Visibility.Visible : Visibility.Collapsed;
            EquipPanel.Visibility = tag == "1" ? Visibility.Visible : Visibility.Collapsed;
            SkillPanel.Visibility = tag == "2" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Head_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            // 鼠标已经松开时 DragMove 会抛异常，兜一下
            try { DragMove(); } catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}

