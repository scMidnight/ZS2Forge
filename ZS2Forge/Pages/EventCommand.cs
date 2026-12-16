using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;

namespace ZS2Forge.Pages
{
    /// <summary>详情页里的一行。只装渲染需要的东西，不含逻辑。</summary>
    public class CmdLine
    {
        public string Text { get; init; } = "";
        public Thickness IndentMargin { get; init; }
        public bool IsSection { get; init; }   // 页标题
        public bool IsScript { get; init; }    // 调脚本的行，金色
        public bool IsPlain { get; init; }     // 正文，比 FgDim 亮
    }

/// <summary>
/// 把 MV 的指令码翻成人能读的文本。
/// 翻译表是公开规范（见知识库 RPGMaker.md 7.1），不是猜的；
/// 没覆盖到的码统一显示「指令 N（未翻译）」，遇到再补。
/// </summary>
public static class EventCommand
{
    private const int IndentPx = 14;

    private static readonly string[] CmpName = { "≥", "≤", "=", "≠", ">", "<" };

    private static readonly string[] TriggerName =
        { "按确认键", "踩上去", "被事件碰", "自动执行", "并行处理" };

    // ===== 构造 =====

    public static CmdLine Section(string text)
        => new() { Text = text, IsSection = true, IndentMargin = new Thickness(0, 16, 0, 4) };

    private static CmdLine Dim(string text, int ind)
        => new() { Text = text, IndentMargin = new Thickness(ind * IndentPx, 1, 0, 1) };

    private static CmdLine Plain(string text, int ind)
        => new() { Text = text, IsPlain = true, IndentMargin = new Thickness(ind * IndentPx, 1, 0, 1) };

    private static CmdLine Script(string text, int ind)
        => new() { Text = text, IsScript = true, IndentMargin = new Thickness(ind * IndentPx, 1, 0, 1) };

    // ===== 取参数 =====

    private static string S(JsonElement p, int i)
    {
        if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() <= i) return "";
        var e = p[i];
        return e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.ToString();
    }

    private static long N(JsonElement p, int i)
    {
        if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() <= i) return 0;
        var e = p[i];
        return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : 0;
    }

    // ===== 条件 / 触发器（给页标题用） =====

    /// <summary>把一个页的 conditions 翻成一行文字，没有条件就返回「无」。</summary>
    public static string DescribeConditions(JsonElement cond)
    {
        if (cond.ValueKind != JsonValueKind.Object) return "无";

        var parts = new List<string>();
        bool B(string k) => cond.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        long Num(string k) => cond.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var l) ? l : 0) : 0;
        string Str(string k) => cond.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

        if (B("switch1Valid")) parts.Add($"开关 {Num("switch1Id")} = ON");
        if (B("switch2Valid")) parts.Add($"开关 {Num("switch2Id")} = ON");
        if (B("variableValid")) parts.Add($"变量 {Num("variableId")} ≥ {Num("variableValue")}");
        if (B("selfSwitchValid")) parts.Add($"独立开关 {Str("selfSwitchCh")}");
        if (B("itemValid")) parts.Add($"持有物品 {Num("itemId")}");
        if (B("actorValid")) parts.Add($"角色 {Num("actorId")} 在队伍");

        return parts.Count == 0 ? "无" : string.Join(" 且 ", parts);
    }

    public static string DescribeTrigger(long trigger)
        => (trigger >= 0 && trigger < TriggerName.Length) ? TriggerName[trigger] : $"触发({trigger})";

    // ===== 指令 =====

    public static CmdLine Translate(long code, JsonElement p, int indent)
    {
        int ind = indent;

        switch (code)
        {
            case 0:
                return Dim("（空）", ind);

            case 101:
                return Dim("显示文字", ind);
            case 401:
                return Plain("  “" + S(p, 0) + "”", ind);

            case 102:
                {
                    var opts = new List<string>();
                    if (p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 0
                        && p[0].ValueKind == JsonValueKind.Array)
                        foreach (var o in p[0].EnumerateArray()) opts.Add(o.GetString() ?? "");
                    return Dim("显示选项：" + string.Join(" / ", opts), ind);
                }
            case 402:
                return Dim("分支 [" + S(p, 1) + "]", ind);
            case 403:
            case 404:
                return Dim("分支结束", ind);

            case 111:
                return IfLine(p, ind);
            case 411:
                return Dim("否则", ind);
            case 412:
                return Dim("结束分支", ind);

            case 355:
                return Script("脚本  " + S(p, 0), ind);

            case 221:
                return Dim("（设置开关的占位）", ind);
            case 222:
                return Plain($"设置开关 {N(p, 1)} = {(N(p, 0) == 0 ? "ON" : "OFF")}", ind);
            case 121:
                return Plain($"开关 {N(p, 0)} → {(N(p, 2) == 0 ? "ON" : "OFF")}", ind);

            case 122:
                {
                    var ops = new[] { "设为", "+=", "-=", "*=", "/=", "%=" };
                    var oi = (int)N(p, 2);
                    var op = (oi >= 0 && oi < ops.Length) ? ops[oi] : "=";
                    return Plain($"变量 {N(p, 0)} {op} {N(p, 3)}", ind);
                }

            case 230:
                return Plain("恢复全部" + (N(p, 0) == 1 ? $"（角色 {N(p, 1)}）" : "（全体）"), ind);
            case 314:
                return Plain("恢复 HP" + (N(p, 0) == 1 ? $"（角色 {N(p, 1)}）" : "（全体）"), ind);

            case 249:
                return Plain($"队列成员 {N(p, 1)} {(N(p, 0) == 0 ? "入队" : "离队")}", ind);

            case 117:
                return Plain($"公共事件 #{N(p, 0)}", ind);

            case 356:
                return Script("插件命令  " + S(p, 0), ind);

            case 201:
                return Plain($"转移 → 地图 {N(p, 1)} ({N(p, 2)},{N(p, 3)})", ind);

            case 108:
                return Dim($"等待 {N(p, 0)} 帧", ind);

            default:
                return Dim($"指令 {code}（未翻译）", ind);
        }
    }

    private static CmdLine IfLine(JsonElement p, int ind)
    {
        long t = N(p, 0);

        switch (t)
        {
            case 0:
                return Plain($"if  开关 {N(p, 1)} = {(N(p, 2) == 0 ? "ON" : "OFF")}", ind);

            case 1:
                {
                    var ci = (int)N(p, 2);
                    var cmp = (ci >= 0 && ci < CmpName.Length) ? CmpName[ci] : "?";
                    var right = N(p, 4) == 1 ? $"变量 {N(p, 3)}" : N(p, 3).ToString();
                    return Plain($"if  变量 {N(p, 1)} {cmp} {right}", ind);
                }

            case 2:
                return Plain($"if  独立开关 {S(p, 1)}", ind);

            case 4:
                return Plain($"if  角色 {N(p, 1)} 在队伍", ind);

            case 6:
                return Plain($"if  金钱 ≥ {N(p, 1)}", ind);

            case 12:
                return Script("if  脚本  " + S(p, 1), ind);

            default:
                return Dim($"if  条件（type {t}，未翻译）", ind);
        }
    }
}
}
