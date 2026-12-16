using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZS2Forge.Pages
{
    public partial class ItemPage : UserControl
    {
        /// <summary>
        /// MainWindow 在构造时把自己的 AppendLog 塞进来。
        /// 页面自己没法引用 MainWindow 的私有方法，只能靠这个委托回传。
        /// </summary>
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }

        private List<ItemRow> _items = new();
        private ICollectionView? _view;
        private bool _loaded;

        public ItemPage()
        {
            InitializeComponent();
        }

        // 切换到本页（可见）时才加载，且只成功加载一次
        private void ItemPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (!App.Host.Connected)
            {
                var msg = "[!] 桥未连接，物品表取不到";
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
                return;
            }

            try
            {
                var p = await CallAsync("item.catalog");
                if (!p.TryGetProperty("entries", out var arr)) return;

                var list = new List<ItemRow>(arr.GetArrayLength());
                foreach (var el in arr.EnumerateArray())
                {
                    var quality = el.TryGetProperty("quality", out var q) ? q.GetInt32() : 0;

                    list.Add(new ItemRow
                    {
                        Id = el.GetProperty("id").GetInt32(),
                        Name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                        Quality = quality,
                        QualityText = QualityTable.NameOf(quality),
                        NameBrush = quality > 0 ? QualityTable.BrushOf(quality) : ActorRow.FgBrush,
                        IconIndex = el.TryGetProperty("ic", out var ic) ? ic.GetInt32() : -1,
                        Desc = el.TryGetProperty("desc", out var d) ? d.GetString() ?? "" : "",
                        // 游戏里的数量带插件倍率（1.00012），显示时取整
                        Count = (long)Math.Round(el.TryGetProperty("count", out var c) ? c.GetDouble() : 0)
                    });
                }

                _items = list;
                _view = CollectionViewSource.GetDefaultView(_items);
                ItemList.ItemsSource = _view;
                _loaded = true;
                Log?.Invoke($"[物品] 载入 {list.Count} 条");
                ApplyFilter();
            }
            catch (Exception ex)
            {
                var msg = "[!] 取物品表失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClearBtn.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private static async Task<JsonElement> CallAsync(string type)
        {
            var text = await App.Host.SendCommandAsync(type, "{}", quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }
        private static async Task<JsonElement> CallAsync(string type, string argsJson = "{}")
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }

        private void ApplyFilter()
        {
            if (_view is null) return;
            var q = Search.Text.Trim();
            _view.Filter = q.Length == 0
                ? null
                : new Predicate<object>(o =>
                {
                    var row = (ItemRow)o;
                    // 名字或 ID 都能搜
                    return row.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || row.Id.ToString().Contains(q);
                });
        }

        // ===== 添加装备（走模板生成副本） =====

        private async void AddEquip_Click(object sender, RoutedEventArgs e)
        {
            await EquipCatalog.EnsureAsync();
            var items = EquipCatalog.Items;

            if (items.Count == 0)
            {
                var msg = "[!] 装备目录为空：" + (EquipCatalog.Error.Length > 0 ? EquipCatalog.Error : "未知原因");
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
                return;
            }

            var win = new EquipPickerWindow(items, App.Host.Connected ? AddEquipAsync : null)
            {
                Owner = Window.GetWindow(this)
            };
            win.ShowDialog();

            if (win.AnyAdded) Tip?.Invoke("装备已生成，去游戏背包里看", Tone.Ok);
        }

        /// <summary>
        /// 生成装备：equip.add 内部走 $gameParty.gainIndependentItem，
        /// 新副本自动分配 id、随机数值；槽数就用游戏随机出来的，想拉去详情里自己加。
        /// </summary>
        private async Task<List<int>> AddEquipAsync(EquipEntry e, int count)
        {
            var args = $"{{\"kind\":\"{e.Kind}\",\"baseId\":{e.Id},\"count\":{count}}}";
            var p = await CallAsync("equip.add", args);

            var ids = new List<int>();
            if (p.TryGetProperty("added", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var el in arr.EnumerateArray())
                    if (el.TryGetInt32(out var id)) ids.Add(id);

            Log?.Invoke(ids.Count > 0
                ? $"[装备] {e.Name} ×{count} → " + string.Join("、", ids.Select(i => "#" + i))
                : $"[装备] {e.Name} ×{count} 未生成");
            return ids;
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Clear();

        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

        private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ItemList.SelectedItem is ItemRow r)
            {
                SelText.Text = $"已选：{r.Name} ×{r.Count}"
                    + (r.Quality > 0 ? $"  ·  {r.QualityText}" : "");
                CountInput.Text = r.Count.ToString();
                ShowDesc(r.Desc);
            }
            else
            {
                SelText.Text = "选择一行后修改数量";
                CountInput.Clear();
                ShowDesc("");
            }
        }

        /// <summary>
        /// 游戏控制符：\C[n] 颜色、\I[n] 图标、\N[n] 名字、\V[n] 变量，以及 \{ \} \. \| \! \&lt; \&gt; 这类单字符转义。
        /// 不清掉会原样显示成 \C[4] 这种乱码。
        /// </summary>
        private static readonly Regex CtrlCode =
            new(@"\\[A-Za-z]+\[[^\]]*\]|\\[{}\\|.$!<>^]", RegexOptions.Compiled);

        private static readonly Regex BlankLines = new(@"[ \t]*\n{3,}", RegexOptions.Compiled);

        private static string CleanDesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var t = s.Replace("\r\n", "\n").Replace('\r', '\n');
            t = CtrlCode.Replace(t, "");
            t = BlankLines.Replace(t, "\n\n");
            return t.Trim();
        }

        private void ShowDesc(string raw)
        {
            var text = CleanDesc(raw);
            var baseBrush = DescText.Foreground;

            DescText.Inlines.Clear();
            if (text.Length == 0)
            {
                DescScroll.Visibility = Visibility.Collapsed;
                return;
            }

            // 逐字扫描，只给「值位置」上的品质名上色：
            // 行首、冒号后、左括号后。这样「传说中……」这种叙述不会被染色。
            int i = 0, plainStart = 0;
            while (i < text.Length)
            {
                if (IsValueStart(text, i))
                {
                    var hit = QualityWords.FirstOrDefault(w =>
                        i + w.Name.Length <= text.Length &&
                        string.CompareOrdinal(text, i, w.Name, 0, w.Name.Length) == 0);
                    if (hit.Name is not null)
                    {
                        if (i > plainStart) AddRun(text.Substring(plainStart, i - plainStart), baseBrush);
                        AddRun(hit.Name, hit.Brush);
                        i += hit.Name.Length;
                        plainStart = i;
                        continue;
                    }
                }
                i++;
            }
            if (plainStart < text.Length) AddRun(text.Substring(plainStart), baseBrush);

            DescScroll.Visibility = Visibility.Visible;
        }

        private void AddRun(string s, Brush brush)
            => DescText.Inlines.Add(new Run(s) { Foreground = brush });

        /// <summary>品质名只有在「值」的位置才上色，叙述句里的同名词不动</summary>
        private static bool IsValueStart(string t, int i)
        {
            if (i == 0) return true;

            int j = i - 1;
            // 允许 「品质：  史诗」这种夹空格的写法
            while (j >= 0 && (t[j] == ' ' || t[j] == '\t' || t[j] == '\u3000')) j--;
            if (j < 0) return true;

            char c = t[j];
            return c == '\n' || c == '：' || c == ':' || c == '【' || c == '[';
        }

        /// <summary>13 档品质名 + 对应画刷，按名字长度倒序，保证「远古·不朽」先于「不朽」匹配</summary>
        private static readonly (string Name, Brush Brush)[] QualityWords = BuildQualityWords();

        private static (string Name, Brush Brush)[] BuildQualityWords()
        {
            var list = new List<(string Name, Brush Brush)>(QualityTable.Count);
            for (int i = 0; i < QualityTable.Count; i++)
                list.Add((QualityTable.NameOf(i), QualityTable.BrushOf(i)));
            list.Sort((a, b) => b.Name.Length.CompareTo(a.Name.Length));
            return list.ToArray();
        }

        private async void ApplyCount_Click(object sender, RoutedEventArgs e) => await ApplyCountAsync();

        private async void CountInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await ApplyCountAsync();
            }
        }

        private async Task ApplyCountAsync()
        {
            if (ItemList.SelectedItem is not ItemRow row)
            {
                Tip?.Invoke("先在上面选一行", Tone.Warn);
                return;
            }
            if (!long.TryParse(CountInput.Text.Trim(), out var target) || target < 0)
            {
                Tip?.Invoke("数量要填 0 或正整数", Tone.Warn);
                return;
            }

            try
            {
                var p = await CallAsync("item.set", $"{{\"id\":{row.Id},\"count\":{target}}}");

                // 游戏返回的是写入后的真实数量，可能被它的上限截断，用它回归显示
                var real = p.TryGetProperty("count", out var c) ? (long)Math.Round(c.GetDouble()) : target;
                row.Count = real;
                SelText.Text = $"已选：{row.Name} ×{row.Count}"
                    + (row.Quality > 0 ? $"  ·  {row.QualityText}" : "");
                Log?.Invoke($"[操作] {row.Name} → {real}");
            }
            catch (Exception ex)
            {
                var msg = "[!] 改数量失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }
    }
}
