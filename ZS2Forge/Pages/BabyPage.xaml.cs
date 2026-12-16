using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 宝宝页：只列仓库里的宝宝（抓到过的），状态点区分出战/仓库。
    /// 名字点一下就进详情，最后一列直接切出战/休息。
    /// </summary>
    public partial class BabyPage : UserControl
    {
        public Action<string>? Log { get; set; }
        public Action<string, Tone>? Tip { get; set; }
        public Func<string>? GetGameExe { get; set; }

        private List<BabyRow> _rows = new();
        private ICollectionView? _view;
        private bool _loaded;
        private bool _detailOpen;

        public BabyPage()
        {
            InitializeComponent();
        }

        private void BabyPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && !_loaded) _ = LoadAsync();
        }

        public Task ReloadAsync() => LoadAsync();

        private static async Task<JsonElement> CallAsync(string type, string argsJson = "{}")
        {
            var text = await App.Host.SendCommandAsync(type, argsJson, quiet: true);
            if (!text.StartsWith("[ok] ")) throw new Exception(text);
            using var doc = JsonDocument.Parse(text.Substring("[ok] ".Length));
            return doc.RootElement.Clone();
        }

        private async Task LoadAsync()
        {
            if (!App.Host.Connected)
            {
                const string msg = "[!] 桥未连接，宝宝名册取不到";
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
                return;
            }

            _loaded = true;

            try
            {
                var p = await CallAsync("bb.roster");
                if (!p.TryGetProperty("entries", out var arr)) return;

                var list = new List<BabyRow>(arr.GetArrayLength());
                int outN = 0, storeN = 0;

                foreach (var el in arr.EnumerateArray())
                {
                    var outFlag = el.TryGetProperty("out", out var o) && o.GetBoolean();

                    list.Add(new BabyRow
                    {
                        TplId = el.TryGetProperty("tplId", out var tid) ? tid.GetInt32() : 0,
                        Name = el.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "",
                        Gold = el.TryGetProperty("gold", out var g) && g.GetBoolean(),
                        Trans = el.TryGetProperty("trans", out var tr) && tr.GetBoolean(),
                        Mut = el.TryGetProperty("mutate", out var mu) && mu.GetBoolean(),
                        Out = outFlag,
                        ActorId = el.TryGetProperty("actorId", out var aid) ? aid.GetInt32() : 0,
                        InstCount = el.TryGetProperty("instCount", out var ic) ? ic.GetInt32() : 0,
                        Seq = el.TryGetProperty("seq", out var sq) ? sq.GetInt32() : 0,
                        Level = el.TryGetProperty("level", out var lv) ? lv.GetInt32() : 1,
                        Skills = el.TryGetProperty("skills", out var sk) ? sk.GetInt32() : 0,
                        Learn = el.TryGetProperty("learn", out var ln) ? ln.GetInt32() : 0,
                        BbdScore = el.TryGetProperty("bbd", out var bbd) && bbd.TryGetProperty("score", out var sc) ? sc.GetInt32() : 0,
                        BbdText = el.TryGetProperty("bbd", out var bbd2) && bbd2.TryGetProperty("text", out var bt) ? bt.GetString() ?? "" : ""
                    });

                    if (outFlag) outN++;
                    else storeN++;
                }

                _rows = list;
                _view = CollectionViewSource.GetDefaultView(_rows);
                BabyList.ItemsSource = _view;
                ApplyFilter();
                StatText.Text = $"{outN}出战 · {storeN}仓库";
                Log?.Invoke($"[宝宝] 载入 {list.Count} 只");
            }
            catch (Exception ex)
            {
                var msg = "[!] 取宝宝名册失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            _ = LoadAsync();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClearBtn.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e) => Search.Text = "";

        private void ApplyFilter()
        {
            if (_view is null) return;
            var q = Search.Text.Trim();
            _view.Filter = q.Length == 0
                ? null
                : new Predicate<object>(o =>
                {
                    if (o is not BabyRow r) return false;
                    return r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || r.TplId.ToString() == q;
                });
        }

        // ---- 详情：点名字直接进 ----

        private async void Name_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement fe || fe.DataContext is not BabyRow r) return;
            if (_detailOpen) return;

            _detailOpen = true;
            try
            {
                var d = await CallAsync("bb.detail", $"{{\"id\":{r.ActorId}}}");
                var win = new BabyDetailWindow { Owner = Window.GetWindow(this) };
                win.IconLoader = GameIcons.Get;
                win.Log = Log;

                win.AddSkillsAsync = async (ids, cap) =>
                {
                    var args = "{\"id\":" + r.ActorId + ",\"cap\":" + cap + ",\"ids\":[" + string.Join(",", ids) + "]}";
                    var res = await CallAsync("bb.skill.add", args);
                    return res.TryGetProperty("added", out var addedEl) && addedEl.ValueKind == JsonValueKind.Array
                        ? addedEl.GetArrayLength() : 0;
                };
                win.RemoveSkillAsync = async sid =>
                {
                    var args = "{\"id\":" + r.ActorId + ",\"ids\":[" + sid + "]}";
                    var res = await CallAsync("bb.skill.remove", args);
                    return res.TryGetProperty("removed", out var remEl) && remEl.ValueKind == JsonValueKind.Array
                        ? remEl.GetArrayLength() : 0;
                };
                win.ClearSkillsAsync = async () =>
                {
                    var res = await CallAsync("bb.skill.clear", $"{{\"id\":{r.ActorId}}}");
                    return res.TryGetProperty("cleared", out var c) ? c.GetInt32() : 0;
                };
                win.ReloadAsync = async () =>
                {
                    var d2 = await CallAsync("bb.detail", $"{{\"id\":{r.ActorId}}}");
                    win.Fill(d2);
                };

                // 还原改动：逐项把 param 设回工具第一次介入前的值，然后清掉台账
                win.ResetParamsAsync = async () =>
                {
                    var store = BbParamEditStore.Load();
                    var count = 0;
                    foreach (var kv in new List<KeyValuePair<int, BbParamEditStore.Entry>>(store.Of(r.ActorId)))
                    {
                        var target = kv.Value.Base.ToString("0.###", CultureInfo.InvariantCulture);
                        await CallAsync("bb.param.set",
                            $"{{\"id\":{r.ActorId},\"index\":{kv.Key},\"value\":{target}}}");
                        store.Remove(r.ActorId, kv.Key);
                        count++;
                    }
                    store.Save();
                    return count;
                };

                win.Fill(d);
                win.ShowDialog();
                await LoadAsync();
            }
            catch (Exception ex)
            {
                var msg = "[!] 取宝宝详情失败：" + ex.Message;
                Log?.Invoke(msg);
                Tip?.Invoke(msg, Tone.Bad);
            }
            finally
            {
                _detailOpen = false;
            }
        }
    }
}
