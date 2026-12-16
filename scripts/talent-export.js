(function () {
    var fs = require("fs");
    var OUT = "D:/dev/projects/ZS2Forge/ZS2Forge/bin/Debug/net10.0-windows/data";
    try { fs.mkdirSync(OUT, { recursive: true }); } catch (e) { }

    var ST = ($dataSystem || {}).skillTypes || [];
    var TREE_IDS = [244, 245, 246, 247, 248, 249, 250, 251, 252, 253, 254, 255];

    function kidsOf(s) {
        var out = [];
        var sts = (s && s.sts) || {};
        (sts.tree || []).forEach(function (g) {
            if (g && g.skillIds) g.skillIds.forEach(function (k) { out.push(k); });
        });
        return out;
    }

    // ---------- 1. 声明列表 ----------
    var trees = [];
    TREE_IDS.forEach(function (tid) {
        var wp = ($dataWeapons || [])[tid];
        if (!wp) return;
        var m = (wp.note || "").match(/Skill:\s*([\d,\s]+)/i);
        var seed = m ? m[1].split(",").map(function (x) { return parseInt(x.trim(), 10); })
            .filter(function (n) { return !isNaN(n); }) : [];
        trees.push({ id: tid, name: wp.name || "", weightType: wp.wtypeId, seedIds: seed.slice(), nodeIds: [] });
    });

    // ---------- 2. 子节点闭包补全 ----------
    trees.forEach(function (t) {
        var seen = {}, queue = t.seedIds.slice(), out = [];
        while (queue.length) {
            var id = queue.shift();
            if (seen[id]) continue;
            seen[id] = 1;
            var s = ($dataSkills || [])[id];
            if (!s) continue;
            out.push(id);
            kidsOf(s).forEach(function (k) { if (!seen[k]) queue.push(k); });
        }
        t.nodeIds = out.sort(function (a, b) { return a - b; });
    });

    // ---------- 3. 节点明细 ----------
    var nodes = {}, conflicts = [];
    trees.forEach(function (t) {
        var seedSet = {};
        t.seedIds.forEach(function (x) { seedSet[x] = 1; });
        t.nodeIds.forEach(function (id) {
            if (nodes[id]) {
                if (nodes[id].trees.indexOf(t.id) < 0) {
                    nodes[id].trees.push(t.id);
                    conflicts.push(id + " " + nodes[id].name + " 被多棵树认领 → " + nodes[id].trees.join(","));
                }
                return;
            }
            var s = ($dataSkills || [])[id] || {};
            var sts = s.sts || {};
            var meta = s.meta || {};
            var req = sts.required || "";
            var pm = req.match(/^shkill-(\d+)-(\d+)$/);

            nodes[id] = {
                id: id,
                name: s.name || "",
                stypeId: s.stypeId || 0,
                stype: ST[s.stypeId || 0] || "",
                icon: (typeof s.iconIndex === "number" ? s.iconIndex : -1),
                mp: s.mpCost || 0,
                tp: s.tpCost || 0,
                position: (sts.position === undefined ? -1 : sts.position),
                // diffX 是同一层里的横向序号，游戏按它排左右；position 是层（上下）
                diffX: (sts.diffX === undefined ? -1 : sts.diffX),
                pIndex: (sts.pIndex === undefined ? -1 : sts.pIndex),
                pCIndex: (sts.pCIndex === undefined ? -1 : sts.pCIndex),
                maxCount: (sts.maxCount === undefined ? 1 : sts.maxCount),
                costs: sts.costs || [],
                required: req,
                parent: pm ? parseInt(pm[1], 10) : 0,
                needCount: pm ? parseInt(pm[2], 10) : 0,
                treeCount: (meta.TreeCount ? String(meta.TreeCount) : ""),
                children: kidsOf(s),
                seed: !!seedSet[id],
                description: s.description || "",
                descParams: s.descParams || null,
                meta: meta,
                trees: [t.id]
            };
        });
    });

    // ---------- 4. 体检 ----------
    var rep = [];
    function w(x) { rep.push(String(x)); }
    var ids = Object.keys(nodes);
    w("导出版本 v2");
    w("树=" + trees.length + " 节点=" + ids.length);
    w("");
    w("树ID  名称        声明  闭包后  补入");
    trees.forEach(function (t) {
        w(t.id + "  " + t.name + "  " + t.seedIds.length + "  " + t.nodeIds.length
            + "  " + (t.nodeIds.length - t.seedIds.length));
    });
    w("");
    var noTC = ids.filter(function (i) { return !nodes[i].treeCount; });
    var multi = ids.filter(function (i) { return nodes[i].trees.length > 1; });
    var noParent = ids.filter(function (i) { return !nodes[i].parent; });
    var levelable = ids.filter(function (i) { return nodes[i].maxCount > 1; });
    w("无 TreeCount 的节点=" + noTC.length + " / " + ids.length);
    w("被多棵树认领=" + multi.length);
    multi.forEach(function (i) { w("   #" + i + " " + nodes[i].name + " → " + nodes[i].trees.join(",")); });
    w("无前置（根节点）=" + noParent.length);
    w("可升级节点(maxCount>1)=" + levelable.length + "  取值=" + JSON.stringify(
        levelable.reduce(function (m, i) { m[nodes[i].maxCount] = (m[nodes[i].maxCount] || 0) + 1; return m; }, {})));
    w("");
    w("=== 前置条件样例（前 20 个有 parent 的） ===");
    ids.filter(function (i) { return nodes[i].parent; }).slice(0, 20).forEach(function (i) {
        var n = nodes[i];
        var pn = nodes[n.parent] ? nodes[n.parent].name : "(不在本表)";
        w("   #" + i + " " + n.name + " ← 需要 " + pn + "(#" + n.parent + ") 达到 " + n.needCount);
    });

    // ---------- 5. 写出 ----------
    var payload = {
        version: 2,
        game: "再刷一把2：金色传说 v20250501",
        generatedAt: new Date().toISOString(),
        enabledTrees: (($dataActors[3] || {}).note || "").match(/TreeType:\s*([\d,\s]+)/i)
            ? RegExp.$1.split(",").map(function (x) { return parseInt(x.trim(), 10); }) : [],
        trees: trees.map(function (t) {
            return { id: t.id, name: t.name, weightType: t.weightType, seedIds: t.seedIds, nodeIds: t.nodeIds };
        }),
        nodes: nodes
    };
    var json = JSON.stringify(payload);
    fs.writeFileSync(OUT + "/talent-tree.json", json, "utf8");
    w("");
    w("JSON 大小=" + json.length + " 字符");
    fs.writeFileSync(OUT + "/talent-export-report.txt", rep.join("\n"), "utf8");

    return "ok: nodes=" + ids.length + " json=" + json.length;
})();
