// 只读：导出装备母版目录 -> data\equip-catalog.json
// 只导母版（武器 1.._baseWeaponsLength、防具 1.._baseArmorsLength），不含副本
// 自定义字段（游戏里没有、由这里算出来）：q/qc 品质文字与颜色、ty 部位名、lv 等级需求、sm 槽上限
(function () {
    var out = [];
    function w(s) { out.push(String(s)); }
    function T(f) { try { return f(); } catch (e) { return "ERR " + e.message; } }

    function stripCodes(t) {
        return String(t || "").replace(/\\c\[\d+\]/gi, "").replace(/\\[A-Za-z]+\[[^\]]*\]/g, "")
            .replace(/\\[{}\\|.$!<>^]/g, "").trim();
    }
    function isJunk(it) {
        var n = String(it.name || "");
        return /^[-—－_\s]+$/.test(n) || n.indexOf("------") === 0;
    }
    function qualityOf(it) {
        var dp = it.descParams || [];
        for (var i = 0; i < dp.length; i++) {
            if (dp[i] && typeof dp[i][0] === "string" && dp[i][0].indexOf("品质：") === 0) {
                return { text: dp[i][0].replace("品质：", "").trim(), color: dp[i][2] || "" };
            }
        }
        var m = String(it.note || "").match(/<Quality[:：]\s*([^>]+)>/i);
        return m ? { text: m[1].trim(), color: "" } : { text: "", color: "" };
    }
    function typeName(kind, it) {
        var arr = kind === "a" ? (($dataSystem && $dataSystem.armorTypes) || []) : (($dataSystem && $dataSystem.weaponTypes) || []);
        var idx = kind === "a" ? it.atypeId : it.wtypeId;
        return arr[idx] || "";
    }
    function levelOf(it) {
        var m = String(it.note || "").match(/<EquipLevel\s*[:：]\s*(\d+)/i);
        if (m) return parseInt(m[1], 10);
        var dp = it.descParams || [];
        for (var i = 0; i < dp.length; i++) {
            var t = dp[i] && dp[i][0];
            if (typeof t === "string") {
                var mm = t.match(/等级需求\s*[:：]\s*(\d+)/);
                if (mm) return parseInt(mm[1], 10);
            }
        }
        return 0;
    }
    // 描述行：跳过第 0 行（名字），保留其余（含空行、颜色），保证原样换行
    function linesOf(it) {
        var dp = it.descParams || [], arr = [];
        for (var i = 1; i < dp.length; i++) {
            var row = dp[i];
            if (!row || typeof row[0] !== "string") continue;
            var t = stripCodes(row[0]);
            var c = row[2] || "";
            if (t.length === 0) continue;
            arr.push({ t: t, c: c });
        }
        return arr;
    }

    var items = [];
    function scan(kind, db, len) {
        var n = 0, junk = 0;
        for (var i = 1; i < len; i++) {
            var it = db[i];
            if (!it || !it.name) continue;
            if (isJunk(it)) { junk++; continue; }
            var q = qualityOf(it);
            items.push({
                k: kind,
                id: it.id,
                n: it.name,
                q: q.text,
                qc: q.color,
                ic: it.iconIndex || 0,
                ty: typeName(kind, it),
                lv: levelOf(it),
                p: it.params || [],
                sl: it.upgradeSlots || 0,
                sm: (it.upgradeSlots || 0) + (it.upgradeSlotsVariance || 0),
                pr: it.price || 0,
                ln: linesOf(it)
            });
            n++;
        }
        return { n: n, junk: junk };
    }
    // 新版没有 DataManager._baseWeaponsLength 了，直接用表长度
    var wLen = ($dataWeapons && $dataWeapons.length) || 0;
    var aLen = ($dataArmors && $dataArmors.length) || 0;
    var sw = scan("w", $dataWeapons, wLen);
    var sa = scan("a", $dataArmors, aLen);

    var fs = require("fs");
    var dir = "D:/dev/projects/ZS2Forge/ZS2Forge/bin/Debug/net10.0-windows/data/";
    try { fs.mkdirSync(dir, { recursive: true }); } catch (e) { }
    var json = JSON.stringify(items);
    fs.writeFileSync(dir + "equip-catalog.json", json, "utf8");

    // ---- 统计 ----
    var qm = {};
    items.forEach(function (x) { qm[x.q || "(无)"] = (qm[x.q || "(无)"] || 0) + 1; });
    var tym = {};
    items.forEach(function (x) { var k = x.k + ":" + (x.ty || "(空)"); tym[k] = (tym[k] || 0) + 1; });
    w("武器: " + sw.n + " 条（分隔行 " + sw.junk + "）");
    w("防具: " + sa.n + " 条（分隔行 " + sa.junk + "）");
    w("合计: " + items.length + " 条，文件 " + Math.round(json.length / 1024) + " KB");
    w("品质分布: " + Object.keys(qm).map(function (k) { return k + "×" + qm[k]; }).join(", "));
    w("有等级需求(<EquipLevel>)的: " + items.filter(function (x) { return x.lv > 0; }).length);
    w("有描述行的: " + items.filter(function (x) { return x.ln.length > 0; }).length +
        " / 平均行数 " + Math.round(items.reduce(function (s, x) { return s + x.ln.length; }, 0) / items.length * 10) / 10);
    w("部位分布: " + Object.keys(tym).sort().map(function (k) { return k + "×" + tym[k]; }).join(", "));
    w("槽上限分布: " + (function () {
        var m = {}; items.forEach(function (x) { m[x.sm] = (m[x.sm] || 0) + 1; });
        return Object.keys(m).sort().map(function (k) { return k + "×" + m[k]; }).join(", ");
    })());
    w("--- 前 2 条样本 ---");
    items.slice(0, 2).forEach(function (x) { w(JSON.stringify(x).slice(0, 400)); });

    var txt = out.join("\n");
    fs.writeFileSync(dir + "equip-export.txt", txt, "utf8");
    return "ok: " + items.length + " equips -> equip-catalog.json";
})();
