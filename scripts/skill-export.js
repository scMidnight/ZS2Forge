// 只读：导出可选技能目录 -> data\skill-catalog.json
// 规则：只要 stypeId 1/2/3 全部 + stypeId 4 中非"天赋"节点；剔除分隔行与测试技能
(function () {
    var out = [];
    function w(s) { out.push(String(s)); }
    function T(f) { try { return f(); } catch (e) { return "ERR " + e.message; } }

    var all = ($dataSkills || []).filter(function (s) { return s && s.name; });
    var typeNames = ($dataSystem && $dataSystem.skillTypes) || [];

    function isJunk(s) {
        var n = String(s.name || "");
        return /^[-—－\s]+$/.test(n) || n.indexOf("----") === 0;
    }
    function isTest(s) {
        return String(s.description || "").indexOf("说明测试") >= 0;
    }
    function firstLine(s) {
        return String(s.description || "").split("\n")[0];
    }
    function stripCodes(t) {
        return String(t || "").replace(/\\c\[\d+\]/g, "").replace(/\s+/g, " ").trim();
    }

    // 品质文字与颜色：优先取作者手写的 descParams 段
    function qualityOf(s) {
        var dp = s.descParams || [];
        for (var i = 0; i < dp.length; i++) {
            if (dp[i] && typeof dp[i][0] === "string" && dp[i][0].indexOf("品质：") === 0) {
                return { text: dp[i][0].replace("品质：", ""), color: dp[i][2] || "rgba(255,255,255,1)" };
            }
        }
        return { text: "粗糙", color: "rgba(176,176,176,1)" };
    }

    // CD：优先描述文本；否则内部值 - 1
    function cdOf(s) {
        var note = String(s.note || "");
        var mText = note.match(/冷却[:：]\s*(\d+)\s*回合/);
        var raw = 0;
        if (s.cooldown && typeof s.cooldown === "object") {
            var ks = Object.keys(s.cooldown);
            if (ks.length) {
                var self = s.cooldown[String(s.id)];
                raw = self !== undefined ? self : s.cooldown[ks[0]];
            }
        }
        if (mText) return { cd: parseInt(mText[1], 10), cdRaw: raw, cdSrc: "text" };
        if (raw > 0) return { cd: Math.max(0, raw - 1), cdRaw: raw, cdSrc: "calc" };
        return { cd: 0, cdRaw: 0, cdSrc: "none" };
    }

    // 效果行：descParams 第 3 段起（去掉名字/简介/品质）
    function effectLines(s) {
        var dp = s.descParams || [];
        var lines = [];
        for (var i = 0; i < dp.length; i++) {
            var t = dp[i] && dp[i][0];
            if (typeof t !== "string") continue;
            if (i === 0) continue;                       // 技能名
            if (t.indexOf("品质：") === 0) continue;       // 品质
            if (i === 1) continue;                       // 类型+简介
            var c = stripCodes(t);
            if (c.length) lines.push(c);
        }
        return lines;
    }

    // 谁能通过学习获得：扫所有角色 note 里的 <LearnSkillA> / <LearnSkillB>
    // 格式：逗号分阶、空格分同阶候选，例如艾坤 A = "54 17,15 165 18,16 19,56 20"
    // 结果写成 by: ["艾坤", ...]，界面据此标「艾坤可学」
    var learnBy = {};
    ($dataActors || []).forEach(function (a) {
        if (!a || !a.name) return;
        var note = String(a.note || "");
        ["LearnSkillA", "LearnSkillB"].forEach(function (tag) {
            var m = note.match(new RegExp("<" + tag + ":([^>]*)>", "i"));
            if (!m) return;
            (m[1].match(/\d+/g) || []).forEach(function (num) {
                var id = parseInt(num, 10);
                if (!learnBy[id]) learnBy[id] = [];
                if (learnBy[id].indexOf(a.name) < 0) learnBy[id].push(a.name);
            });
        });
    });

    var items = [];
    var stat = { v1: 0, v2: 0, v3: 0, v4: 0, junk: 0, test: 0, talent: 0 };

    all.forEach(function (s) {
        if (isJunk(s)) { stat.junk++; return; }
        if (isTest(s)) { stat.test++; return; }
        var t = s.stypeId;
        if (t === 4) {
            if (firstLine(s).indexOf("天赋") === 0) { stat.talent++; return; }
        } else if (t !== 1 && t !== 2 && t !== 3) {
            return;
        }
        if (stat["v" + t] !== undefined) stat["v" + t]++;

        var q = qualityOf(s);
        var cd = cdOf(s);
        items.push({
            id: s.id,
            n: s.name,
            t: t,
            tn: typeNames[t] || "",
            d: firstLine(s),
            q: q.text,
            qc: q.color,
            cd: cd.cd,
            cdRaw: cd.cdRaw,
            cdSrc: cd.cdSrc,
            mp: s.mpCost || 0,
            tp: s.tpCost || 0,
            hp: s.hpCost || 0,
            ic: s.iconIndex || 0,
            ds: String(s.description || "").split("\n").slice(1).join(" ").trim(),
            ln: effectLines(s),
            by: learnBy[s.id] || []
        });
    });

    // 按类型、再按 id 排序
    items.sort(function (a, b) { return (a.t - b.t) || (a.id - b.id); });

    var fs = require("fs");
    var dir = "D:/dev/projects/ZS2Forge/ZS2Forge/bin/Debug/net10.0-windows/data/";
    try { fs.mkdirSync(dir, { recursive: true }); } catch (e) { }
    fs.writeFileSync(dir + "skill-catalog.json", JSON.stringify(items), "utf8");

    // 统计
    w("导出条数: " + items.length);
    w("  战技(1): " + stat.v1);
    w("  魔法(2): " + stat.v2);
    w("  特性(3): " + stat.v3);
    w("  被动非天赋(4): " + stat.v4);
    w("  剔除 分隔行: " + stat.junk + " / 测试: " + stat.test + " / 天赋节点: " + stat.talent);
    w("  带 CD 的: " + items.filter(function (x) { return x.cd > 0; }).length +
        "（文本来源 " + items.filter(function (x) { return x.cdSrc === "text"; }).length +
        " / 计算来源 " + items.filter(function (x) { return x.cdSrc === "calc"; }).length + "）");
    w("  路线可学(by 非空): " + items.filter(function (x) { return x.by.length > 0; }).length);
    w("  品质分布: " + (function () {
        var m = {};
        items.forEach(function (x) { m[x.q] = (m[x.q] || 0) + 1; });
        return Object.keys(m).map(function (k) { return k + "×" + m[k]; }).join(", ");
    })());
    w("  文件大小: " + Math.round(JSON.stringify(items).length / 1024) + " KB");
    w("--- 前 3 条样本 ---");
    items.slice(0, 3).forEach(function (x) { w(JSON.stringify(x)); });

    var txt = out.join("\n");
    fs.writeFileSync(dir + "skill-export.txt", txt, "utf8");
    return "ok: " + items.length + " skills -> " + dir + "skill-catalog.json";
})();
