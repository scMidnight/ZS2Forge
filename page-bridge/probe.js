(function () {
  // ===== 0. 网关：只允许游戏页面启动，且只启动一份 =====
  if (location.href.indexOf("index.html") === -1) return;
  if (window.__myBridge) return;
  window.__myBridge = 1;

  // ===== 1. 诊断日志（拿不到 fs 就降级到 console） =====
  function resolveLogDir() {
    try {
        var d = process.env.ZS2FORGE_LOG_DIR;
        if (d) return String(d).replace(/\\/g, "/");
    } catch (e) {}
    return "";
  }
  var fs = null, LOG = null, LOGDIR = null;
  try {
      fs = require("fs");
      var LOGDIR = resolveLogDir();
      if (LOGDIR) {
        fs.mkdirSync(LOGDIR, { recursive: true });
        LOG = LOGDIR + "/probe.log";
      }
  } catch (e) {}

  function w(s) {
      var line = "[" + new Date().toLocaleTimeString() + "] " + s;
    try {
        if(fs && LOG) fs.appendFileSync(LOG, line + "\n");
    } catch (e) {}
    try { console.log(line); } catch (e) {}
  }

  // ===== 2. 就绪检查 =====
  function safeGet(fn, fallback) {
    try { var v = fn(); return v === undefined ? fallback : v; } catch (e) { return fallback; }
  }

  // 技能 note 原样交给工具端解析：桥只负责把数据送到，别在这里写死解析规则

  // ===== 2.5 场景图入口 =====
  // 新版（Steam）把核心和插件编进了 code cache，所有全局变量都留在闭包里，
  // 外面既看不到变量名，调试器也拿不到作用域表。
  // 唯一稳定的入口是 PIXI 渲染器：它每帧收到舞台对象，而舞台对象就是当前 Scene 实例。
  var ZS = { stage: null, party: null, playerChar: null };

  (function installStageTap() {
    var tries = 0;
    var timer = setInterval(function () {
      tries += 1;
      try {
        var hooked = false;
        if (window.PIXI && PIXI.WebGLRenderer && PIXI.WebGLRenderer.prototype) {
          var p1 = PIXI.WebGLRenderer.prototype;
          if (!p1.__zs2Tap && typeof p1.render === "function") {
            var o1 = p1.render;
            p1.render = function (stage) {
              try { if (stage) ZS.stage = stage; } catch (e) {}
              return o1.apply(this, arguments);
            };
            p1.__zs2Tap = 1;
          }
          hooked = true;
        }
        if (window.PIXI && PIXI.CanvasRenderer && PIXI.CanvasRenderer.prototype) {
          var p2 = PIXI.CanvasRenderer.prototype;
          if (!p2.__zs2Tap && typeof p2.render === "function") {
            var o2 = p2.render;
            p2.render = function (stage) {
              try { if (stage) ZS.stage = stage; } catch (e) {}
              return o2.apply(this, arguments);
            };
            p2.__zs2Tap = 1;
          }
          hooked = true;
        }
        if ((ZS.stage && hooked) || tries > 1200) clearInterval(timer);
      } catch (e) {
        if (tries > 1200) clearInterval(timer);
      }
    }, 50);
  })();

  // ===== 2.5.1 图集：让游戏自己解密，落到工具本地 =====
  // 新版图片是加密的（PNG 头之后就是乱码），只有游戏自己能解。
  // 它解密后的结果就放在 Bitmap._image.src（data:image/png;base64,…），
  // 所以让游戏加载一次图集，把这个 base64 写成本地 PNG，工具以后直接读。
  var ICON_DUMPED = false;
  var ICON_DUMP_PATH = "";
  var IMGQ = null;   // 目录导出任务状态

  function zsBitmapClass() {
    var s = ZS.stage;
    if (!s) return null;
    var queue = [s], seen = 0;
    while (queue.length && seen < 2000) {
      var n = queue.shift(); seen++;
      if (!n || typeof n !== "object") continue;
      if (n._windowskin && n._windowskin.constructor) return n._windowskin.constructor;
      var ch = n.children;
      if (ch && ch.length) for (var i = 0; i < ch.length; i++) queue.push(ch[i]);
    }
    return null;
  }

  // 单张图：让游戏解密后写到指定路径
  function zsDumpFile(srcRel, outPath, label) {
    var B = zsBitmapClass();
    if (!B || typeof B.load !== "function") return "找不到 Bitmap 类（游戏可能还没进地图）";
    var b;
    try { b = B.load(srcRel); } catch (e) { return "加载失败：" + e.message; }
    var tries = 0;
    var timer = setInterval(function () {
      tries++;
      var ready = false, err = false;
      try { ready = b.isReady(); err = b.isError(); } catch (e) { err = true; }
      if (!ready && !err && tries < 120) return;
      clearInterval(timer);
      if (!ready) { try { w("img.dump " + label + " 加载失败"); } catch (e) {} return; }
      try {
        var src = b._image && b._image.src ? b._image.src : "";
        var comma = src.indexOf(",");
        if (comma < 0) { w("img.dump " + label + " 拿到的不是 data URL"); return; }
        var buf = Buffer.from(src.substring(comma + 1), "base64");
        require("fs").writeFileSync(outPath, buf);
        w("img.dump " + label + " 已写 " + outPath + "（" + buf.length + " 字节，" + b.width + "x" + b.height + "）");
      } catch (e) { w("img.dump " + label + " 写文件失败 " + e.message); }
    }, 100);
    return "started";
  }

  function zsDumpIcons(outPath) {
    return zsDumpFile("img/system/IconSet.png", outPath, "IconSet");
  }

  // 文字色板：窗口对象上的 _colors 就是 \c[n] 的真实颜色，直接抄下来最可靠
  function zsDumpColors(outPath) {
    var s = ZS.stage;
    if (!s) return "没有场景";
    var queue = [s], seen = 0, cols = null;
    while (queue.length && seen < 3000) {
      var n = queue.shift(); seen++;
      if (!n || typeof n !== "object") continue;
      if (n._colors && n._colors.length >= 32) { cols = n._colors; break; }
      var ch = n.children;
      if (ch && ch.length) for (var i = 0; i < ch.length; i++) queue.push(ch[i]);
    }
    if (!cols) return "没找到带 _colors 的窗口";
    try {
      require("fs").writeFileSync(outPath, JSON.stringify(Array.prototype.slice.call(cols, 0, 32)), "utf8");
      w("colors.dump 已写 " + outPath + "（" + Math.min(32, cols.length) + " 色）");
      return "started";
    } catch (e) { return "写文件失败：" + e.message; }
  }

  // 一次导一整个目录（faces 之类）：串行处理，每张走 Bitmap.load → data URL → 写文件
  function zsDumpDir(srcRel, dstDir, label) {
    var fs = require("fs"), path = require("path");
    var B = zsBitmapClass();
    if (!B) return "找不到 Bitmap 类（游戏可能还没进地图）";

    var srcDir = path.join(path.dirname(process.mainModule.filename), srcRel);
    var files = [];
    try {
      files = fs.readdirSync(srcDir).filter(function (f) { return /\.png$/i.test(f); });
    } catch (e) { return "读目录失败：" + e.message; }
    try { fs.mkdirSync(dstDir, { recursive: true }); } catch (e) {}

    var idx = 0, ok = 0, fail = 0;
    function next() {
      if (idx >= files.length) {
        w("img.dump " + label + " 完成：成功 " + ok + " 失败 " + fail);
        IMGQ = null;
        return;
      }
      var name = files[idx++];
      var out = path.join(dstDir, name);
      if (fs.existsSync(out)) { ok++; next(); return; }
      var b;
      try { b = B.load(srcRel + "/" + name); } catch (e) { fail++; next(); return; }
      var tries = 0;
      (function wait() {
        var ready = false, err = false;
        try { ready = b.isReady(); err = b.isError(); } catch (e) { err = true; }
        if (!ready && !err && tries++ < 60) { setTimeout(wait, 30); return; }
        if (!ready) { fail++; next(); return; }
        try {
          var src = b._image && b._image.src ? b._image.src : "";
          var c = src.indexOf(",");
          if (c < 0) throw new Error("不是 data URL");
          fs.writeFileSync(out, Buffer.from(src.substring(c + 1), "base64"));
          ok++;
        } catch (e) { fail++; }
        next();
      })();
    }
    IMGQ = { label: label, total: files.length, src: srcRel, dst: dstDir };
    next();
    return "started";
  }

  // 第一次进地图时自动导出：图集 + 头像（都落到「桥目录\..\data」）
  (function autoDumpAssets() {
    var step = 0;
    var timer = setInterval(function () {
      try {
        var s = ZS.stage;
        if (!s || s.constructor.name !== "Scene_Map") return;
        if (IMGQ) return;   // 上一轮还在导
        var p = require("path"), fs = require("fs");
        var dataDir = p.join(p.dirname(process.mainModule.filename), "..", "data");

        if (step === 0) {
          step = 1;
          var iconPath = p.join(dataDir, "IconSet.dec.png");
          if (!fs.existsSync(iconPath)) {
            w("icon.dump 开始导出图集 -> " + iconPath);
            ICON_DUMP_PATH = iconPath;
            zsDumpIcons(iconPath);
          }
          return;
        }
        if (step === 1) {
          step = 2;
          var skinPath = p.join(dataDir, "img", "system", "Window.png");
          if (!fs.existsSync(skinPath)) {
            try { fs.mkdirSync(p.join(dataDir, "img", "system"), { recursive: true }); } catch (e) {}
            w("img.dump 开始导出窗口皮肤 -> " + skinPath);
            zsDumpFile("img/system/Window.png", skinPath, "Window");
          }
          return;
        }
        if (step === 2) {
          step = 3;
          // 文字色板不再向游戏要（窗口对象上没有 _colors），改由工具自己从 Window.png 取样
          return;
        }
        if (step === 3) {
          step = 4;
          var faceDir = p.join(dataDir, "img", "faces");
          var have = 0;
          try { have = fs.readdirSync(faceDir).length; } catch (e) {}
          if (have < 10) {
            w("img.dump 开始导出头像 -> " + faceDir);
            zsDumpDir("img/faces", faceDir, "faces");
          }
          return;
        }
        clearInterval(timer);
      } catch (e) {}
    }, 800);
  })();


  // ===== 2.4 遥控游戏界面（存档 / 读档 / 删档）=====
  // 新版 DataManager、SceneManager 都在闭包里，外部拿不到；
  // 但存档界面真正执行动作的是 Scene_File 上的 performActionLoad / performActionSave，
  // 它们只读场景自己的 _currentFile，所以「把槽位写进场景 + 调这一个函数」就够了，
  // 不用模拟按键，也不用走 列表 → 动作 → 确认 三层窗口。
  var PEND = null;

  function zsFileScene() {
    var s = ZS.stage;
    if (!s) return null;
    var n = "";
    try { n = s.constructor.name; } catch (e) { return null; }
    return (n === "Scene_Save" || n === "Scene_Load") ? s : null;
  }

  function zsPerformFile(kind, slot) {
    var s = zsFileScene();
    if (!s) return "当前不在存档/读档界面";
    var fn = kind === "load" ? "performActionLoad"
           : kind === "save" ? "performActionSave"
           : "performActionDelete";
    if (typeof s[fn] !== "function") return "场景上没有 " + fn;

    // 把界面状态摆成「选中第 slot 个槽、模式正确」，
    // 这样即便 performAction* 内部还有一致性检查也能通过
    try { s._currentFile = slot; s._mode = kind; } catch (e) {}
    var wins = ["_listWindow", "_actionWindow", "_confirmWindow", "_infoWindow"];
    for (var i = 0; i < wins.length; i++) {
      var win = s[wins[i]];
      if (!win) continue;
      try {
        if ("_currentFile" in win) win._currentFile = slot;
        if ("_mode" in win) win._mode = kind;
      } catch (e) {}
    }
    try {
      if (s._listWindow && typeof s._listWindow.select === "function") s._listWindow.select(slot - 1);
    } catch (e) {}

    try {
      s[fn]();
      w(kind + " 已调用 " + fn + "(" + slot + ")");
      return "ok";
    } catch (e) {
      w(kind + " " + fn + " 抛错 " + e.message);
      return fn + " 抛错：" + e.message;
    }
  }

  setInterval(function () {
    if (!PEND) return;
    var t = Date.now() - PEND.t;
    if (t > 15000) {
      try { w(PEND.kind + " 超时（当前场景 " + (ZS.stage ? ZS.stage.constructor.name : "?") + "）"); } catch (e) {}
      PEND = null;
      return;
    }
    var s = ZS.stage;
    if (!s) return;
    var cn = "";
    try { cn = s.constructor.name; } catch (e) { return; }

    try {
      if (PEND.kind === "load") {
        if (cn === "Scene_Map") {
          if (PEND.sent) { w("load 完成，已进入地图"); PEND = null; }
          return;
        }
        if (cn === "Scene_Load") {
          if (t < 500 || PEND.sent) return;   // 等界面开完 / 已发过指令只等切换
          PEND.sent = true;
          var r = zsPerformFile("load", PEND.slot);
          if (r !== "ok") { w("load 失败：" + r); PEND = null; }
          return;
        }
        if (cn === "Scene_Title" && !PEND.opened) {
          PEND.opened = true;
          try { s.commandContinue(); w("load 已打开读档界面"); }
          catch (e) { w("commandContinue 抛错 " + e.message); PEND = null; }
          return;
        }
        return;
      }

      // save：地图 → 菜单 → 存档界面 → 执行
      if (cn === "Scene_Save") {
        if (t < 600 || PEND.sent) return;
        PEND.sent = true;
        var r2 = zsPerformFile("save", PEND.slot);
        if (r2 !== "ok") { w("save 失败：" + r2); PEND = null; }
        return;
      }
      if (cn === "Scene_Map" && !PEND.opened) {
        PEND.opened = true;
        if (typeof s.callMenu === "function") { s.callMenu(); w("save 已打开菜单"); }
        return;
      }
      if (cn === "Scene_Menu" && PEND.opened && !PEND.toSave) {
        if (typeof s.commandSave === "function") { PEND.toSave = true; s.commandSave(); w("save 已进入存档界面"); }
        return;
      }
    } catch (e) {
      try { w("pump ERR " + e.message); } catch (e2) {}
      PEND = null;
    }
  }, 100);

  // 从舞台对象里找“玩家角色”：它身上挂着 _followers（跟随者集合），
  // 跟随者身上的 actor() 内部会去取 $gameActors，返回真正的角色对象。
  function zsFindActor() {
    var s = ZS.stage;
    if (!s) return null;
    var queue = [s];
    var seen = [];
    var n = 0;
    while (queue.length && n < 3000) {
      var node = queue.shift();
      n++;
      if (!node || typeof node !== "object") continue;
      if (seen.indexOf(node) >= 0) continue;
      seen.push(node);

      if (node._followers && node._followers._data) {
        ZS.playerChar = node;
        try {
          var d = node._followers._data;
          for (var i = 0; i < d.length; i++) {
            if (d[i] && typeof d[i].actor === "function") {
              var a = d[i].actor();
              if (a) return a;
            }
          }
        } catch (e) {}
      }
      if (node._actor && typeof node._actor.friendsUnit === "function") return node._actor;

      if (node._character && node._character !== node) queue.push(node._character);
      if (node._spriteset) queue.push(node._spriteset);
      // 角色精灵是放在数组属性里的，不走 children，得单独展开
      if (node._characterSprites && node._characterSprites.length) {
        for (var cs = 0; cs < node._characterSprites.length; cs++) queue.push(node._characterSprites[cs]);
      }
      if (node.children && node.children.length) {
        for (var k = 0; k < node.children.length; k++) queue.push(node.children[k]);
      }
    }
    return null;
  }

  // 角色对象上的 friendsUnit() 内部返回 $gameParty，拿到后缓存住
  function zsParty() {
    if (ZS.party) return ZS.party;
    var a = zsFindActor();
    if (!a) return null;
    try {
      var p = typeof a.friendsUnit === "function" ? a.friendsUnit() : null;
      if (p) ZS.party = p;
      return p;
    } catch (e) {
      return null;
    }
  }

  // ===== 2.6 把旧全局名接回去 =====
  // 游戏 core 被编进 code cache，$gameParty / $dataWeapons 这些名字只活在闭包里。
  // 但这些对象本身被挂到了 window 上，只是名字被换成了乱码。
  // 这里按「对象形状」把乱码认出来，再赋回标准名，下面的旧逻辑就全部复活了。
  // 不写死任何乱码名：游戏再更新改名也不影响。
  var RT = { t: 0, db: null };

  function zsScanWindow() {
    var db = { arrays: [], switches: null, vars: null, selfSw: null, actors: null,
               party: null, troop: null, map: null, system: null, dataSystem: null };
    for (var k in window) {
      if (k.charAt(0) === "$") continue;
      var v;
      try { v = window[k]; } catch (e) { continue; }
      if (!v || typeof v !== "object") continue;
      if (Object.prototype.toString.call(v) === "[object Array]") {
        if (v.length > 50) db.arrays.push(v);
        continue;
      }
      var cn = "";
      try { cn = (v.constructor && v.constructor.name) || ""; } catch (e) {}
      if (cn === "Game_Switches") { db.switches = v; continue; }
      if (cn === "Game_Variables") { db.vars = v; continue; }
      if (cn === "Game_SelfSwitches") { db.selfSw = v; continue; }
      if (cn === "Game_Actors") { db.actors = v; continue; }
      try {
        if (v._actors && typeof v.members === "function" && typeof v.gold === "function") db.party = v;
        else if (v._enemies && typeof v.members === "function") db.troop = v;
        else if (v._events && typeof v.mapId === "function") db.map = v;
        else if (v._battleCount !== undefined && v._versionId !== undefined) db.system = v;
        else if (v.weaponTypes && v.equipTypes && v.terms) db.dataSystem = v;
      } catch (e) {}
    }
    return db;
  }

  // 在一堆大数组里挑目标数据表：元素必须带 req 里的键，且不能带 ban 里的键
  // （这游戏的物品条目也带 params/wtypeId，只靠 req 会把三张表认成同一张）
  function zsPickArray(req, ban) {
    var list = (RT.db && RT.db.arrays) || [];
    var best = null, bestScore = 0;
    for (var i = 0; i < list.length; i++) {
      var arr = list[i], score = 0, seen = 0;
      for (var j = 1; j < arr.length && seen < 40; j++) {
        var e = arr[j];
        if (!e) continue;
        seen++;
        var ok = true, s;
        for (s = 0; s < req.length; s++) { if (e[req[s]] === undefined) { ok = false; break; } }
        if (ok && ban) {
          for (s = 0; s < ban.length; s++) { if (e[ban[s]] !== undefined) { ok = false; break; } }
        }
        if (ok) score++;
      }
      if (score > bestScore) { bestScore = score; best = arr; }
    }
    return bestScore >= 3 ? best : null;
  }

  // 在原型链上找「自己定义了某个方法」的那一级，用来认 Game_BattlerBase / Game_CharacterBase
  function zsAncestor(ctor, prop) {
    try {
      if (!ctor) return null;
      var p = Object.getPrototypeOf(ctor.prototype);
      while (p) {
        if (Object.prototype.hasOwnProperty.call(p, prop)) return p.constructor;
        p = Object.getPrototypeOf(p);
      }
    } catch (e) {}
    return null;
  }

  // 只在本 IIFE 内部使用这些名字，绝不写 window：
  // 游戏里 $dataMap 之类的名字是真·全局，覆盖它会把渲染搞坏（实测灰屏）
  var $gameParty, $gameActors, $gameSwitches, $gameVariables, $gameSystem,
      $gameMap, $gameTroop, $gamePlayer,
      $dataSystem, $dataWeapons, $dataArmors, $dataItems, $dataSkills, $dataActors,
      $dataClasses, $dataStates, $dataEnemies, $dataMapInfos, $dataMap,
      Game_Actor, Game_Party, Game_Player, Game_Enemy,
      Game_BattlerBase, Game_CharacterBase, Game_Item;

  function zsHydrate() {
    var now = Date.now();
    if (!RT.db || now - RT.t > 400) { RT.db = zsScanWindow(); RT.t = now; }
    var db = RT.db;

    var party = db.party;
    if (!party) {
      party = zsParty();
      if (!party) return false;
      db.party = party;
    }

    $gameParty = party;
    if (db.actors) $gameActors = db.actors;
    if (db.switches) $gameSwitches = db.switches;
    if (db.vars) $gameVariables = db.vars;
    if (db.system) $gameSystem = db.system;
    if (db.map) $gameMap = db.map;
    if (db.troop) $gameTroop = db.troop;
    if (db.dataSystem) $dataSystem = db.dataSystem;

    // 数据表：每次都重认。认表很便宜（13 个数组 × 40 条），
    // 早期版本"认到就缓存"会把首次误判的结果永久固化，实测踩过
    $dataWeapons = zsPickArray(["params", "wtypeId"], ["itypeId", "atypeId"]);
    $dataArmors = zsPickArray(["params", "atypeId"], ["itypeId", "wtypeId"]);
    $dataItems = zsPickArray(["itypeId", "consumable"], ["atypeId", "wtypeId"]);
    $dataSkills = zsPickArray(["effects", "mpCost"], ["itypeId", "wtypeId"]);
    $dataActors = zsPickArray(["initialLevel"], ["itypeId", "wtypeId"]);
    $dataClasses = zsPickArray(["expParams"], ["itypeId"]);
    $dataStates = zsPickArray(["chanceByDamage"], ["itypeId"]);
    $dataEnemies = zsPickArray(["dropItems", "battlerName"], ["itypeId"]);
    $dataMapInfos = zsPickArray(["expanded", "quick"], ["itypeId"]);

    // 玩家 / 地图上的角色：先确保找过角色，再取玩家对象
    if (!ZS.playerChar) { try { zsFindActor(); } catch (e) {} }
    var pl = ZS.playerChar;
    if (pl) {
      $gamePlayer = pl;
      Game_Player = pl.constructor;
      Game_CharacterBase = zsAncestor(pl.constructor, "realMoveSpeed");
    }

    // 角色 / 队伍
    var a = null;
    try {
      if (typeof party.allMembers === "function") {
        var ms = party.allMembers();
        if (ms && ms.length) a = ms[0];
      }
    } catch (e) {}
    if (!a) a = zsFindActor();
    if (a) {
      Game_Actor = a.constructor;
      Game_Party = party.constructor;
      Game_BattlerBase = zsAncestor(a.constructor, "paySkillCost");
      try { if (a._equips && a._equips[0]) Game_Item = a._equips[0].constructor; } catch (e) {}
    }

    // 敌人类：只有战斗里才有实例可借
    try {
      if (db.troop && typeof db.troop.members === "function") {
        var em = db.troop.members();
        if (em && em.length && em[0]) Game_Enemy = em[0].constructor;
      }
    } catch (e) {}

    // 当前地图的事件数据（旧代码读 $dataMap.events）
    // 只在内部造一份事件字典，不碰游戏的 $dataMap
    if (db.map && db.map._events) {
      try {
        var evs = {}, list = db.map._events;
        for (var i = 0; i < list.length; i++) {
          var ge = list[i];
          if (!ge) continue;
          try {
            var eid = typeof ge.eventId === "function" ? ge.eventId() : (i + 1);
            var d = typeof ge.event === "function" ? ge.event() : null;
            if (d) evs[eid] = d;
          } catch (e) {}
        }
        $dataMap = {
          events: evs,
          width: safeGet(function () { return db.map.width(); }, 0),
          height: safeGet(function () { return db.map.height(); }, 0)
        };
      } catch (e) {}
    }

    return true;
  }

  function gameReady() {
    try {
      if (zsHydrate()) return true;
    } catch (e) {
      try { w("hydrate ERR " + e.message); } catch (e2) {}
    }
    return safeGet(function () { return !!(window.$gameParty && window.$gameSystem); }, false);
  }

  // ===== 2.7 存档头（新版存档是 base64 + zlib + MessagePack，不是 JSON） =====
  function zsMsgpack(buf) {
    var pos = 0;
    function need(n) { if (pos + n > buf.length) throw new Error("msgpack 越界 @" + pos); }
    function str(n) { need(n); var s = buf.toString("utf8", pos, pos + n); pos += n; return s; }
    function arr(n) { var r = []; for (var i = 0; i < n; i++) r.push(val()); return r; }
    function map(n) { var o = {}; for (var i = 0; i < n; i++) { var k = val(); o[k] = val(); } return o; }
    function val() {
      need(1);
      var b = buf[pos++];
      if (b <= 0x7f) return b;
      if (b >= 0xe0) return b - 0x100;
      if (b <= 0x8f) return map(b & 0x0f);
      if (b <= 0x9f) return arr(b & 0x0f);
      if (b <= 0xbf) return str(b & 0x1f);
      switch (b) {
        case 0xc0: return null;
        case 0xc2: return false;
        case 0xc3: return true;
        case 0xca: need(4); var f4 = buf.readFloatBE(pos); pos += 4; return f4;
        case 0xcb: need(8); var f8 = buf.readDoubleBE(pos); pos += 8; return f8;
        case 0xcc: need(1); return buf[pos++];
        case 0xcd: need(2); var u16 = buf.readUInt16BE(pos); pos += 2; return u16;
        case 0xce: need(4); var u32 = buf.readUInt32BE(pos); pos += 4; return u32;
        case 0xd0: need(1); var i8 = buf.readInt8(pos); pos += 1; return i8;
        case 0xd1: need(2); var i16 = buf.readInt16BE(pos); pos += 2; return i16;
        case 0xd2: need(4); var i32 = buf.readInt32BE(pos); pos += 4; return i32;
        case 0xd9: need(1); return str(buf[pos++]);
        case 0xda: need(2); var l16 = buf.readUInt16BE(pos); pos += 2; return str(l16);
        case 0xdb: need(4); var l32 = buf.readUInt32BE(pos); pos += 4; return str(l32);
        case 0xdc: need(2); var a16 = buf.readUInt16BE(pos); pos += 2; return arr(a16);
        case 0xdd: need(4); var a32 = buf.readUInt32BE(pos); pos += 4; return arr(a32);
        case 0xde: need(2); var m16 = buf.readUInt16BE(pos); pos += 2; return map(m16);
        case 0xdf: need(4); var m32 = buf.readUInt32BE(pos); pos += 4; return map(m32);
        default: throw new Error("msgpack 未支持标记 0x" + b.toString(16));
      }
    }
    return val();
  }

  function zsSaveDir() {
    try {
      var path = require("path");
      var base = (process.mainModule && process.mainModule.filename)
        ? path.dirname(process.mainModule.filename) : "";
      if (base) return path.join(base, "save");
    } catch (e) {}
    return "";
  }

  // 存档头：优先让游戏自己读；新版 DataManager 不在全局，就自己解文件
  function zsGlobalInfo() {
    try {
      var fs = require("fs"), zlib = require("zlib"), path = require("path");
      var dir = zsSaveDir();
      if (!dir) return null;
      var f = path.join(dir, "global.rpgsave");
      if (!fs.existsSync(f)) return [];
      var raw = Buffer.from(fs.readFileSync(f, "utf8").trim(), "base64");
      return zsMsgpack(zlib.inflateSync(raw));
    } catch (e) {
      try { w("globalInfo ERR " + e.message); } catch (e2) {}
      return null;
    }
  }

  // ===== 装备相关的公共取值 =====
  // 品质：优先 descParams 里作者手写的「品质：X」段（与技能同一套规则）
  function equipQuality(item) {
    var dp = (item && item.descParams) || [];
    for (var i = 0; i < dp.length; i++) {
      if (dp[i] && typeof dp[i][0] === "string" && dp[i][0].indexOf("品质：") === 0) {
        return { text: dp[i][0].replace("品质：", "").trim(), color: dp[i][2] || "" };
      }
    }
    var m = String((item && item.note) || "").match(/<Quality[:：]\s*([^>]+)>/i);
    return m ? { text: m[1].trim(), color: "" } : { text: "", color: "" };
  }

  // 部位名：wtypeId / atypeId 去 $dataSystem 的对照表里查
  function equipTypeName(kind, item) {
    try {
      var arr = kind === "a" ? ($dataSystem.armorTypes || []) : ($dataSystem.weaponTypes || []);
      var idx = kind === "a" ? item.atypeId : item.wtypeId;
      return arr[idx] || "";
    } catch (e) { return ""; }
  }

  // 等级需求：note 的 <EquipLevel:N>，或描述里的「等级需求:N」
  function equipLevel(item) {
    var m = String((item && item.note) || "").match(/<EquipLevel\s*[:：]\s*(\d+)/i);
    if (m) return parseInt(m[1], 10);
    var dp = (item && item.descParams) || [];
    for (var i = 0; i < dp.length; i++) {
      var t = dp[i] && dp[i][0];
      if (typeof t === "string") {
        var mm = t.match(/等级需求\s*[:：]\s*(\d+)/);
        if (mm) return parseInt(mm[1], 10);
      }
    }
    return 0;
  }

  // 母版：副本已经随机过槽数，上限必须回母版算（否则会重复叠加 variance）
  // 新版没有 DataManager.getBaseItem，就按条目的母版 id 字段回表查；查不到当自己就是母版
  function equipBase(item) {
    try {
      if (!item) return null;
      var bid = item.baseItemId || item._baseItemId || item.__baseId || item.id;
      var arr = item.atypeId !== undefined ? $dataArmors : $dataWeapons;
      var b = (arr && bid) ? arr[bid] : null;
      return b || item;
    } catch (e) { return null; }
  }

  function equipBaseId(item) {
    var b = equipBase(item);
    return b ? b.id : 0;
  }

  // 槽上限：母版 = 基础 + 浮动；副本 = 回母版算；查不到母版就退回当前值，不瞎加
  function equipSlotMax(item) {
    var b = equipBase(item);
    if (b) return (b.upgradeSlots || 0) + (b.upgradeSlotsVariance || 0);
    return item.upgradeSlots || 0;
  }

  // 清掉 MV 的控制符，只留文字
  function equipClean(t) {
    return String(t || "")
      .replace(/\\c\[\d+\]/gi, "")
      .replace(/\\[A-Za-z]+\[[^\]]*\]/g, "")
      .replace(/\\[{}\\|.$!<>^]/g, "")
      .trim();
  }

  // ===== 百分比加成（traits）=====
  // 2026-12-15 做过一版只读展示，撤了。不是解析不出来，是这东西根本不在运行时实例上：
  // 它在 $dataWeapons / $dataArmors 的 traits 和描述文案里，要改就得解密 data.pak、改数据表再回写。
  // 那是"改游戏文件"那一档，工具不该干；存档里也没有这些值。别再往这条路上走。

  // ===== 装备槽公用取值（角色和宝宝都吃这一套）=====
  // 槽里存的是 Game_Item，真道具要走 object() 解出来；老版本可能直接塞数字
  function equipSlotItem(act, slot) {
    var gi = ((act && act._equips) || [])[slot];
    if (!gi) return null;
    if (typeof gi.object === "function") return gi.object();
    if (typeof gi === "number") return $dataWeapons[gi] || $dataArmors[gi] || null;
    return null;
  }

  // 把一整个 _equips 翻成前端能直接铺的行；空槽也占一行，槽位顺序不能乱
  function equipSlotRows(act) {
    var out = [];
    var slots = (act && act._equips) || [];
    for (var i = 0; i < slots.length; i++) {
      var item = equipSlotItem(act, i);
      var q = equipQuality(item);
      out.push({
        slot: i,
        type: ($dataSystem.equipTypes && $dataSystem.equipTypes[i + 1]) || "",
        name: item ? (item.name || "") : "",
        id: item ? item.id : 0,
        kind: item ? (item.atypeId !== undefined ? "a" : "w") : "",
        ic: item ? (typeof item.iconIndex === "number" ? item.iconIndex : -1) : -1,
        q: q.text,
        qc: q.color,
        sl: item ? (Number(item.upgradeSlots) || 0) : 0,
        sm: item ? equipSlotMax(item) : 0
      });
    }
    return out;
  }

  // 角色品质号：写在 $dataActors[id].note 里的 <Actorquality: N>
  function actorQuality(d) {
    var m = ((d && d.note) || "").match(/<Actorquality:\s*(\d+)>/i);
    return m ? parseInt(m[1], 10) : 0;
  }

  function sceneName() {
    return safeGet(function () { return SceneManager._scene.constructor.name; },
                   safeGet(function () { return ZS.stage ? ZS.stage.constructor.name : ""; }, ""));
  }

  //开关状态单独放一个对象，不挂在原型上。挂原型会被子类继承，也会被别的代码读到，容易乱
  var CHEAT = { invincible: false, noEncounter: false, oneHit: false, bestDrop: false, noMp: false, noTp: false, speed: false, through: false, babyAlways: false, goldBaby: false, babyMutate: false, mutateHue: 45, gachaFaithful: false };

  //倍率单独放：带数值，不适合塞进 CHEAT 的布尔表
  //drop 只放大掉落件数，不改掉率
  var RATE = { exp: 1, gold: 1, drop: 1, on: false };

  //全队无敌
  function ensureInvincible() {
    if (!Game_Actor) return;
    if (Game_Actor.prototype.hasOwnProperty("__inv")) return;
    var g = Game_Actor.prototype.gainHp;
    Game_Actor.prototype.gainHp = function (v) {
        if (CHEAT.invincible && this.isActor() && v < 0) return;
        return g.apply(this, arguments);
    };
    Game_Actor.prototype.__inv = 1;
  }
  //不遇敌
  function ensureNoEncounter() {
    if (!Game_Player) return;
    if (Game_Player.prototype.hasOwnProperty("__noenc")) return;

    var c = Game_Player.prototype.canEncounter;

    Game_Player.prototype.canEncounter = function (v) {
        if (CHEAT.noEncounter) return false;
        return c.apply(this, arguments);
    };

    Game_Player.prototype.__noenc = 1;
  }
  // 新版 Game_Enemy 不在全局（名字被藏进闭包），按结构特征找：带 makeDropItems + isEnemy + gainHp
  // 混淆名是这一版固定的（实测 hudsAifhsSaa23），但不写死，换版本改名也不影响
  var _enemyClass = null;
  function zsEnemyClass() {
    if (_enemyClass) return _enemyClass;
    try {
      for (var k in window) {
        var v = window[k];
        if (typeof v !== "function" || !v.prototype) continue;
        if (v.prototype.makeDropItems && v.prototype.isEnemy && v.prototype.gainHp) {
          _enemyClass = v;
          return v;
        }
      }
    } catch (e) {}
    return null;
  }

  //一击必杀
  function ensureOneHit() {
    var cls = zsEnemyClass();
    if (!cls) { try { w("onehit 装不上：没找到敌人类"); } catch (e) {} return false; }
    if (cls.prototype.hasOwnProperty("__oh")) return true;

    var g = cls.prototype.gainHp;

    cls.prototype.gainHp = function (v) {
        if (CHEAT.oneHit && v < 0) v = -this.mhp;
        return g.apply(this, arguments);
    };

    cls.prototype.__oh = 1;
    return true;
  }

  //稀有掉落：最稀有的那档改成 100%，其余概率不动
  function ensureBestDrop() {
    var cls = zsEnemyClass();
    if (!cls) { try { w("bestdrop 装不上：没找到敌人类"); } catch (e) {} return false; }
    if (cls.prototype.hasOwnProperty("__bd")) return true;

    var orig = cls.prototype.makeDropItems;

    cls.prototype.makeDropItems = function () {
        if (!CHEAT.bestDrop) return orig.apply(this, arguments);

        var all = this.enemy().dropItems || [];
        var candidates = all.filter(function (d) { return d.kind >= 1; });
        if (!candidates.length) return [];

        var max = 0;
        candidates.forEach(function (d) { if (d.denominator > max) max = d.denominator; });

        var saved = all.map(function (d) { return d.denominator; });

        all.forEach(function (d) {
            if (d.kind >= 1 && d.denominator === max) d.denominator = 1;
        });

        try {
            return orig.apply(this, arguments);
        } finally {
            all.forEach(function (d, i) { d.denominator = saved[i]; });
        }
    };

    cls.prototype.__bd = 1;
    return true;
  }

  //掉落倍率：把战斗掉落返回的物品数组按倍数复制一遍
  //注意这是「数量×N」而不是提掉率，掉率高不高还是看原逻辑
  //bestDrop 也钩了同一个方法，所以这边必须链式包，不能覆盖掉它
  function ensureDropRate() {
    var cls = zsEnemyClass();
    if (!cls) { try { w("droprate 装不上：没找到敌人类"); } catch (e) {} return false; }
    if (cls.prototype.hasOwnProperty("__dr")) return true;

    var prev = cls.prototype.makeDropItems;

    cls.prototype.makeDropItems = function () {
        var list = prev.apply(this, arguments);
        var n = Math.round(RATE.drop);
        if (!RATE.on || n <= 1 || !list || !list.length) return list;

        var out = [];
        for (var i = 0; i < list.length; i++) {
            for (var k = 0; k < n; k++) out.push(list[i]);
        }
        return out;
    };

    cls.prototype.__dr = 1;
    return true;
  }
  //免 MP / 免 TP：canPaySkillCost 管「技能能不能选」，paySkillCost 管「真正扣」
  function ensureNoCost() {
    if (!Game_BattlerBase) return;
    var p = Game_BattlerBase.prototype;

    if (!p.hasOwnProperty("__nc")) {
        var origPay = p.paySkillCost;

        p.paySkillCost = function (skill) {
            if (this.isActor && this.isActor()) {
                if (CHEAT.noMp && CHEAT.noTp) return;
                if (CHEAT.noMp) { this._tp -= this.skillTpCost(skill); return; }
                if (CHEAT.noTp) { this._mp -= this.skillMpCost(skill); return; }
            }
            return origPay.apply(this, arguments);
        };

        p.__nc = 1;
    }

    if (!p.hasOwnProperty("__can")) {
        var origCan = p.canPaySkillCost;

        p.canPaySkillCost = function (skill) {
            if (this.isActor && this.isActor()) {
                if (CHEAT.noMp && CHEAT.noTp) return true;
                if (CHEAT.noMp) return this._tp >= this.skillTpCost(skill);
                if (CHEAT.noTp) return this._mp >= this.skillMpCost(skill);
            }
            return origCan.apply(this, arguments);
        };

        p.__can = 1;
    }
  }

  //经验 / 金钱倍率：只放大正数，负数（花钱）照原样
  function ensureRates() {
    if (!Game_Actor) return;
    if (!Game_Actor.prototype.hasOwnProperty("__rx")) {
      var ge = Game_Actor.prototype.gainExp;

      Game_Actor.prototype.gainExp = function (exp) {
        var v = exp;
        if (RATE.on && v > 0 && RATE.exp !== 1) v = Math.round(v * RATE.exp);
        return ge.call(this, v);
      };

      Game_Actor.prototype.__rx = 1;
    }

    if (!Game_Party.prototype.hasOwnProperty("__rg")) {
      var gg = Game_Party.prototype.gainGold;

      Game_Party.prototype.gainGold = function (amount) {
        var v = amount;
        if (RATE.on && v > 0 && RATE.gold !== 1) v = Math.round(v * RATE.gold);
        return gg.call(this, v);
      };

      Game_Party.prototype.__rg = 1;
    }
  }

  //移速×2：速度是指数的，+1 才是翻一倍，只改玩家自己
  function ensureSpeed() {
    if (!Game_CharacterBase) return;
    if (Game_CharacterBase.prototype.hasOwnProperty("__spd")) return;

    var orig = Game_CharacterBase.prototype.realMoveSpeed;

    Game_CharacterBase.prototype.realMoveSpeed = function () {
      var v = orig.apply(this, arguments);
      if (CHEAT.speed && this === $gamePlayer) return v + 1;
      return v;
    };

    Game_CharacterBase.prototype.__spd = 1;
  }

  // 游戏速度：场景基类的 update 每帧跑 rate 遍，渲染还是 60 帧
  // 场景类名被混淆了，只能从 Scene_Map 的原型链往上摸一层
  function ensureSpeedRate() {
    if (window.__zsRateHook) return true;
    if (typeof Scene_Map === "undefined" || !Scene_Map) return false;

    var Base = Object.getPrototypeOf(Scene_Map.prototype).constructor;
    if (!Base || !Base.prototype || typeof Base.prototype.update !== "function") return false;

    var orig = Base.prototype.update;

    Base.prototype.update = function () {
      var r = orig.apply(this, arguments);
      var n = window.__zsRate || 1;
      for (var i = 1; i < n; i++) {
        // 同一帧别让确认键触发两次；方向按住的状态留着，人照样加速走
        Input._latestButton = null;
        orig.apply(this, arguments);
      }
      return r;
    };

    window.__zsRate = window.__zsRate || 1;
    window.__zsRateHook = 1;
    return true;
  }

  //穿墙：只认玩家，钩判定函数本身。别去改 _through 字段，读档、传送、事件都可能把它重置
  function ensureThrough() {
    if (!Game_CharacterBase) return;
    if (Game_CharacterBase.prototype.hasOwnProperty("__thru")) return;

    var orig = Game_CharacterBase.prototype.isThrough;
    if (typeof orig !== "function") return;   // 这版没这个方法就别乱挂，免得把别的角色判定搞坏

    Game_CharacterBase.prototype.isThrough = function () {
      if (CHEAT.through && this === $gamePlayer) return true;
      return orig.apply(this, arguments);
    };

    Game_CharacterBase.prototype.__thru = 1;
  }

  //宝宝必现：宝宝化判定就在 Game_Enemy.setup 里面（实测出 setup 时 _canCatch 就已定），
  //所以不用自己造等级属性，setup 跑完后把能出宝宝的怪硬写成可捕捉就行。
  //名字（"哥布林宝宝"）、变异前缀、捕获流程全走游戏自己的逻辑。
  function zsHasBBData(enemyId) {
    try {
      var en = $dataEnemies[enemyId];
      return !!(en && en.note && en.note.indexOf("<BBData:") >= 0);
    } catch (e) { return false; }
  }
  function ensureBabyAlways() {
    var cls = zsEnemyClass();
    if (!cls) { try { w("babyalways 装不上：没找到敌人类"); } catch (e) {} return false; }
    if (cls.prototype.hasOwnProperty("__bby")) return true;

    var orig = cls.prototype.setup;
    cls.prototype.setup = function () {
      var r = orig.apply(this, arguments);
      try {
        if (zsHasBBData(this._enemyId)) {
          if (CHEAT.babyAlways) this._canCatch = true;
          if (CHEAT.babyMutate && !Number(this.huePlugins || 0)) {
            // 变异只做一件事：给色相。抓下来宝宝的 _battlerHue 非 0，宝宝栏就认它是变异的。
            // 名字是靠 _name 画死的，改不动；_elite 会连带把血条拉长。这两个都别碰。
            this.huePlugins = CHEAT.mutateHue;
          }
        }
      } catch (e) {}
      return r;
    };

    cls.prototype.__bby = 1;
    return true;
  }


  //宝宝必金：isFlash 比 setup 还晚，setup/onBattleInit 结束时都还没这个字段，
  //所以不挂钩子，改成定时补一遍。只认 _canCatch 的怪，普通怪不碰。
  //取样比对过：系统原生金色宝宝身上就只有 isFlash="金" 这一个标记，
  //huePlugins 照样是 0，属性、名字、血量跟普通宝宝完全一样。
  //所以这里只写 isFlash，别去动色相，动了自己反而跟原生不一样。
  //
  //必变异不在这做：变异的真标记是 _elite，得趁精灵创建前写，钩子在 setup 里。
  //颜色一概不碰，游戏给什么色就是什么色。
  var _goldBabyTimer = null;
  function ensureGoldBaby() {
    if (_goldBabyTimer) return true;
    _goldBabyTimer = setInterval(function () {
      if (!CHEAT.goldBaby && !CHEAT.babyMutate) return;
      try {
        if (!gameReady() || !$gameTroop) return;
        var ms = $gameTroop.members();
        if (!ms || !ms.length) return;
        for (var i = 0; i < ms.length; i++) {
          var m = ms[i];
          if (!m || m._canCatch !== true) continue;
          if (CHEAT.goldBaby && m.isFlash !== "金") m.isFlash = "金";
          // 变异走色相：已经带色的（原生变异）别覆盖，只补色相还是 0 的
          if (CHEAT.babyMutate && !Number(m.huePlugins || 0)) m.huePlugins = CHEAT.mutateHue;
        }
      } catch (e) {}
    }, 300);
    return true;
  }

  //抽卡保底：泰文、泰勒这两套"三选一"的招募。
  //关键发现是三个候选框里的角色 id 就摆在窗口的 _data 数组里，
  //显示和最终入队读的是同一份，所以改 _data 等于同时改画面和结果。
  //（那三个 Sprite_WinBattler 只是副本，改它没用，窗口一重画就按 _data 设回去。）
  //_reroll 是"还在闪"的开关，_index = -1 表示"滚动中，不接受选择"，
  //这两样不收拾干净，窗口就会卡住点不动。
  var _gachaTimer = null;
  function zsActorQuality(id) {
    var d = $dataActors[id];
    if (!d || !d.name) return null;
    var m = String(d.note || "").match(/<Actorquality:\s*(\d+)>/i);
    return m ? Number(m[1]) : 0;
  }
  //从最高档往下找，第一个还有"没拥有"的档就是这次该保底的档
  //（不朽抽完了自然会轮到神圣，不用单独写死）
  function zsBestQualityPool() {
    for (var q = 6; q >= 1; q--) {
      var pool = [];
      for (var i = 1; i < $dataActors.length; i++) {
        if (zsActorQuality(i) !== q) continue;
        if ($gameParty._actors.indexOf(i) >= 0) continue;
        pool.push(i);
      }
      if (pool.length) return { q: q, pool: pool };
    }
    return null;
  }
  function zsAllActorIds() {
    var arr = [];
    for (var i = 1; i < $dataActors.length; i++) {
      if ($dataActors[i] && $dataActors[i].name) arr.push(i);
    }
    return arr;
  }
  function zsFixGachaWindow(win) {
    if (!win._data || win._data.length !== 3) return null;
    if (win.__zs2GachaDone) {
      //处理过一次了，后面只负责别让它重新滚起来
      if (win._reroll) win._reroll = false;
      return null;
    }
    win.__zs2GachaDone = 1;

    //先把空槽/野 id 换成合法角色，不然 refresh 出来就是黑框
    var all = zsAllActorIds();
    for (var s = 0; s < win._data.length; s++) {
      var cur = win._data[s];
      if (!cur || !$dataActors[cur] || !$dataActors[cur].name) {
        win._data[s] = all[Math.floor(Math.random() * all.length)];
      }
    }

    var best = zsBestQualityPool();
    if (best) {
      //最高档只要一个，多出来的一律削成普通角色
      var others = all.filter(function (id) { return best.pool.indexOf(id) < 0; });
      var slots = [];
      for (var j = 0; j < win._data.length; j++) {
        if (best.pool.indexOf(win._data[j]) >= 0) slots.push(j);
      }
      while (slots.length > 1) {
        win._data[slots.pop()] = others[Math.floor(Math.random() * others.length)];
      }
      //一个都没有就随机塞一个，注意别塞成已经在别的槽里的
      if (!slots.length) {
        var left = best.pool.filter(function (id) { return win._data.indexOf(id) < 0; });
        if (left.length) {
          win._data[Math.floor(Math.random() * win._data.length)] = left[Math.floor(Math.random() * left.length)];
        }
      }
    }

    win._reroll = false;
    try { if (win.refresh) win.refresh(); } catch (e) {}
    if (win._index < 0) { win._index = 0; if (typeof win.select === "function") win.select(0); }
    win.active = true;
    if (typeof win.activate === "function") win.activate();
    return { q: best ? best.q : null, data: win._data.slice() };
  }
  function zsScanGacha() {
    if (!gameReady() || !ZS || !ZS.stage) return;
    (function walk(node) {
      if (!node) return;
      try {
        var cn = node.constructor && node.constructor.name;
        //只认泰文、泰勒这两套。鲍勃那套（Window_AddActorMenuJG）是三个一起买的，
        //规矩不一样，而且他自己有保底，别碰。
        if (cn === "Window_AddActorMenu" || cn === "Window_AddActorMenu2") {
          zsFixGachaWindow(node);
        }
        if (node.children) for (var i = 0; i < node.children.length; i++) walk(node.children[i]);
      } catch (e) {}
    })(ZS.stage);
  }
  //50ms 扫一次够了：游戏一秒才换一次人，压得住
  function ensureGacha() {
    if (_gachaTimer) return true;
    _gachaTimer = setInterval(function () {
      if (!CHEAT.gachaFaithful) return;
      try { zsScanGacha(); } catch (e) {}
    }, 50);
    return true;
  }
  //开关关掉就把定时器撤掉，别在后台留个空转的
  function zsStopGacha() {
    if (_gachaTimer) {
      clearInterval(_gachaTimer);
      _gachaTimer = null;
    }
  }

  //压血：抓宝宝前把可抓的怪压到 1 血。
  //捕获率跟当前血量挂钩，1 血基本就是满率，比硬改概率稳。
  //一次性动作，点一下压一次，不做常驻开关。
  function zsWeakenBabies() {
    if (!gameReady() || !$gameTroop) return -1;
    var ms = $gameTroop.members();
    if (!ms || !ms.length) return 0;
    var n = 0;
    for (var i = 0; i < ms.length; i++) {
      var m = ms[i];
      if (!m || m._canCatch !== true) continue;
      if (typeof m.setHp !== "function") continue;
      if (m.hp <= 1) continue;          // 已经残血/死的别动
      m.setHp(1);
      n++;
    }
    return n;
  }

  //全体压血：不区分能不能抓，场上所有活着的怪都压到 1 血。
  //给"想看全灭/想快速过场"用的，和只压可抓怪的宝宝压血分开。
  function zsWeakenAll() {
    if (!gameReady() || !$gameTroop) return -1;
    var ms = $gameTroop.members();
    if (!ms || !ms.length) return 0;
    var n = 0;
    for (var i = 0; i < ms.length; i++) {
      var m = ms[i];
      if (!m || m.hp <= 0) continue;
      if (typeof m.setHp !== "function") continue;
      if (m.hp <= 1) continue;
      m.setHp(1);
      n++;
    }
    return n;
  }

  // ===== 3. 命令表 =====

  // 宝宝的被动标记游戏只在"吃魔兽要诀"那条路里写一次，学的那一刻定死，之后不回头补。
  // 工具直接往 _skills 里塞就绕过了那段，表现就是卓尔不群挂着、宝宝照样按 _isMainSkill 放基础技能。
  // 所以学完删完都拿全量 _skills 重扫一遍，有就置真没就收回去。
  // 顺带 _applySkillProperty，硬甲术那类加属性的被动不重算就是个摆设
  function syncBBPassive(act) {
    if (!act) return;
    var hx = null, jc = null;
    (act._skills || []).forEach(function (sid) {
      var s = $dataSkills[sid];
      var meta = (s && s.meta) || {};
      if (meta.OnlyHX) hx = true;
      if (meta.OnlyJC) jc = true;
    });
    // 没有就不写，别平白给每只宝宝多塞两个字段
    if (hx) act._OnlyHX = true; else if (act._OnlyHX) act._OnlyHX = null;
    if (jc) act._OnlyJC = true; else if (act._OnlyJC) act._OnlyJC = null;
    if (typeof act._applySkillProperty === "function") {
      try { act._applySkillProperty(); } catch (e) {}
    }
  }

  var H = {
    // 任何阶段都能执行：用来探测"能不能操作"
    "ping": function () {
      return {
        pong: true,
        ready: gameReady(),
        scene: sceneName(),
        gold: safeGet(function () { return $gameParty.gold(); }, -1),
        fame: safeGet(function () { return $gameVariables.value(98); }, -1),
        // 招募点跟名望不是一个系统，单独挂在变量 99。界面那边要靠它跟金币一起每 3 秒刷
        recruit: safeGet(function () { return $gameVariables.value(99); }, -1),
        mapId: safeGet(function () { return $gameMap.mapId(); }, -1),
        mapName: safeGet(function () { return $gameMap.displayName(); }, ""),
        px: safeGet(function () { return $gamePlayer.x; }, -1),
        py: safeGet(function () { return $gamePlayer.y; }, -1)
      };
    },
    // 执行任意 JS（调试用，别接别人的输入）
    "console.eval": function (a) {
      return { value: eval(String(a.code || "null")) };
    },
    "gold.get": function () {
      return { gold: $gameParty.gold() };
    },
    "gold.set": function (a) {
      var before = $gameParty.gold();
      var target = Math.max(0, Math.floor(Number(a.value)));
      $gameParty.gainGold(target - before);          // 走游戏接口，不写 _gold
      return { before: before, gold: $gameParty.gold() };
    },
    "item.catalog": function() {
        var out = [];
        for(var i = 1; i < $dataItems.length; i++) {
            var it = $dataItems[i];
            if (!it || !it.name) continue;
            // 物品品质写在 note 的 <quality:N> 里，和插件 RJO.IQ.QualitiesName 的索引对应
            var qm = (it.note || "").match(/<quality:\s*(\d+)>/i);
            out.push({
                id: i,
                name: it.name,
                quality: qm ? parseInt(qm[1], 10) : 0,
                ic: it.iconIndex || 0,
                desc: it.description || "",
                count: $gameParty.numItems(it)
            });
        }
        return {entries: out};
    },
    "item.set": function (a) {
      var id = Number(a.id);
      var target = Number(a.count);
      var item = $dataItems[id];
      if (!item) throw new Error("no such item id: " + id);
      var before = $gameParty.numItems(item);// ← 用游戏口径，不再直接读 _items
      $gameParty.gainItem(item, target - before);       // 差值，尊重游戏逻辑
      return { id: id, before: before, count: $gameParty.numItems(item) };
    },

    // ===== 装备（武器 / 防具）=====
    // kind: "w" 武器 / "a" 防具 —— 两张表的 id 段重叠，必须显式区分
    "equip.bag": function (a) {
      function entry(kind, it, count) {
        return {
          kind: kind, id: it.id, name: it.name,
          q: equipQuality(it).text, qc: equipQuality(it).color,
          ic: it.iconIndex || 0,
          p: it.params || [],
          sl: it.upgradeSlots || 0,
          sm: equipSlotMax(it),
          b: equipBaseId(it),
          count: Number(count) || 0
        };
      }
      var out = [];
      Object.keys($gameParty._weapons || {}).forEach(function (k) {
        var it = $dataWeapons[k];
        if (it && it.name) out.push(entry("w", it, $gameParty._weapons[k]));
      });
      Object.keys($gameParty._armors || {}).forEach(function (k) {
        var it = $dataArmors[k];
        if (it && it.name) out.push(entry("a", it, $gameParty._armors[k]));
      });
      return { entries: out };
    },
    "equip.detail": function (a) {
      var kind = String(a.kind || "w").toLowerCase() === "a" ? "a" : "w";
      var id = Number(a.id);
      var db = kind === "a" ? $dataArmors : $dataWeapons;
      var it = db[id];
      if (!it || !it.name) throw new Error("no such equip: " + kind + "#" + id);
      var q = equipQuality(it);
      var lines = [];
      (it.descParams || []).forEach(function (row, i) {
        if (i === 0) return;                    // 第 0 行是名字，不重复展示
        if (!row || typeof row[0] !== "string") return;
        lines.push({ t: String(row[0] || ""), c: row[2] || "" });
      });
      return {
        kind: kind, id: it.id, name: it.name,
        b: equipBaseId(it),
        q: q.text, qc: q.color,
        ic: it.iconIndex || 0,
        ty: equipTypeName(kind, it),
        lv: equipLevel(it),
        pr: it.price || 0,
        p: it.params || [],
        sl: it.upgradeSlots || 0,
        sm: equipSlotMax(it),
        lines: lines
      };
    },
    "equip.add": function (a) {
      var kind = String(a.kind || "w").toLowerCase() === "a" ? "a" : "w";
      var baseId = Number(a.baseId);
      var count = Math.max(1, Math.min(99, Number(a.count) || 1));
      var db = kind === "a" ? $dataArmors : $dataWeapons;
      var dict = kind === "a" ? $gameParty._armors : $gameParty._weapons;
      var base = db[baseId];
      if (!base || !base.name) throw new Error("no such base equip: " + kind + "#" + baseId);

      var before = {};
      Object.keys(dict || {}).forEach(function (k) { before[k] = true; });
      var added = [];
      for (var i = 0; i < count; i++) {
        $gameParty.gainIndependentItem(base, 1);   // 走游戏生成：新 id + 随机数值
      }
      Object.keys(dict || {}).forEach(function (k) {
        if (before[k]) return;
        added.push(Number(k));
      });
      return { kind: kind, baseId: baseId, added: added, count: added.length };
    },
    "equip.set": function (a) {
      var kind = String(a.kind || "w").toLowerCase() === "a" ? "a" : "w";
      var id = Number(a.id);
      var db = kind === "a" ? $dataArmors : $dataWeapons;
      var it = db[id];
      if (!it || !it.name) throw new Error("no such equip: " + kind + "#" + id);
      if (Array.isArray(a.params)) {
        var np = [];
        for (var i = 0; i < 8; i++) np.push(Number(a.params[i]) || 0);
        it.params = np;
      }
      // 强化槽：想改多少写多少，不再按母版上限截。炸不炸自己负责
      if (a.slots !== undefined) {
        var cur = Number(it.upgradeSlots) || 0;
        var want = Math.max(0, Math.floor(Number(a.slots) || 0));
        var delta = want - cur;
        if (delta !== 0) {
          it.upgradeSlots = want;
          var orig = Number(it.originalUpgradeSlots);
          if (!isFinite(orig)) orig = cur;
          it.originalUpgradeSlots = Math.max(0, orig + delta);
        }
      }
      return { kind: kind, id: id, p: it.params, sl: it.upgradeSlots, sm: equipSlotMax(it) };
    },
    "equip.remove": function (a) {
      var kind = String(a.kind || "w").toLowerCase() === "a" ? "a" : "w";
      var id = Number(a.id);
      var db = kind === "a" ? $dataArmors : $dataWeapons;
      var it = db[id];
      if (!it || !it.name) throw new Error("no such equip: " + kind + "#" + id);
      $gameParty.removeIndependentItem(it, Number(a.count) || 1);
      return { kind: kind, id: id, removed: true };
    },
    // 天赋：某角色当前天赋点 + 每个节点已加点数
    "talent.state": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);

      // stsSp() 是游戏自己的读接口，_stsSp 带浮点尾巴（9.00072），显示层取整
      var spRaw = safeGet(function () { return act.stsSp(); }, act._stsSp || 0);
      var counts = {};
      Object.keys(act._stsCount || {}).forEach(function (k) {
        counts[k] = Number(act._stsCount[k]) || 0;
      });

      return {
        id: id,
        name: act.name(),
        sp: Math.floor((Number(spRaw) || 0) + 1e-6),
        spRaw: Number(spRaw) || 0,
        counts: counts,
        // 插件里给点规则的配置，用来判断天赋点上限
        spCfg: safeGet(function () { return JSON.parse(JSON.stringify(FTKR.STS.sp || null)); }, null)
      };
    },
    // 天赋点直接改：只动 _stsSp（可用点数），不碰节点等级，不触发 learn_skill 替换链
    // 节点加点仍要回游戏界面操作，这里改的是「手里还有多少点」
    "actor.sp.set": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);

      var read = function () {
        var raw = safeGet(function () { return act.stsSp(); }, act._stsSp || 0);
        return Math.max(0, Math.floor((Number(raw) || 0) + 1e-6));
      };
      var before = read();
      var target = Math.max(0, Math.floor(Number(a.value) || 0));

      // 优先走插件自己的写入口，没有就直接落 _stsSp
      var usedSetter = safeGet(function () {
        if (typeof act.setStsSp === "function") { act.setStsSp(target); return true; }
        return false;
      }, false);
      if (!usedSetter) act._stsSp = target;

      return { id: id, before: before, sp: read(), target: target, bySetter: !!usedSetter };
    },
    // 基础属性写：param(i) = paramBase + 装备天赋加成 + _paramPlus[i]
    // 只挪 _paramPlus，用「目标 - 当前」求差值，回读游戏真实值
    "actor.param.set": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);

      var idx = Number(a.index);
      if (!isFinite(idx) || idx < 0 || idx > 7) throw new Error("属性下标超范围（0~7）: " + a.index);
      var target = Math.floor(Number(a.value));
      if (!isFinite(target)) throw new Error("目标值不是数字: " + a.value);

      if (!Array.isArray(act._paramPlus)) act._paramPlus = [0, 0, 0, 0, 0, 0, 0, 0];
      var before = act.param(idx);
      var plusBefore = Number(act._paramPlus[idx]) || 0;

      act._paramPlus[idx] = plusBefore + (target - before);

      // 生命/魔法的上限就是 param(0)/param(1)：上限被调低时把当前值压回范围内，别留 hp > mhp
      if (idx === 0 && act.hp > act.mhp) safeGet(function () { act.setHp(act.mhp); }, null);
      if (idx === 1 && act.mp > act.mmp) safeGet(function () { act.setMp(act.mmp); }, null);

      return {
        id: id, index: idx,
        before: before, value: act.param(idx), target: target,
        plusBefore: plusBefore, plus: Number(act._paramPlus[idx]) || 0
      };
    },
    // 还原：把 _paramPlus 写回记录里的基线（不靠"扣掉我加了多少"，绝对值覆盖）
    "actor.param.plus.set": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);

      var idx = Number(a.index);
      if (!isFinite(idx) || idx < 0 || idx > 7) throw new Error("属性下标超范围（0~7）: " + a.index);
      var val = Math.floor(Number(a.value));
      if (!isFinite(val)) throw new Error("增量不是数字: " + a.value);

      if (!Array.isArray(act._paramPlus)) act._paramPlus = [0, 0, 0, 0, 0, 0, 0, 0];
      var plusBefore = Number(act._paramPlus[idx]) || 0;
      act._paramPlus[idx] = val;

      return {
        id: id, index: idx,
        plusBefore: plusBefore, plus: Number(act._paramPlus[idx]) || 0,
        value: act.param(idx)
      };
    },
    // 读单项增量（清零前先核对真实值，别用旧记录盲写）
    "actor.param.plus.get": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);
      var idx = Number(a.index);
      if (!isFinite(idx) || idx < 0 || idx > 7) throw new Error("属性下标超范围（0~7）: " + a.index);
      return {
        id: id, index: idx,
        plus: Number((act._paramPlus || [])[idx]) || 0,
        value: act.param(idx)
      };
    },
    // ---- 技能增删 ----
    // 实测：新版真正的技能来源是 _realSkills（解析好的技能对象数组），
    // 旧字段 _skills 改成什么都不影响 skills()，所以增删都要落到 _realSkills
    "actor.skill.list": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);
      var stypes = $dataSystem.skillTypes || [];
      var own = (act._skills || []).slice();
      var merged = (typeof act.skills === "function") ? act.skills() : (act._realSkills || []);
      // 职业自带的标 classLearn，其余算自己学的
      var classIds = {};
      try {
        (act.currentClass().learnings || []).forEach(function (l) { classIds[l.skillId] = 1; });
      } catch (e) {}
      var seen = {};
      var list = [];
      merged.forEach(function (s) {
        if (!s || seen[s.id]) return;
        seen[s.id] = 1;
        var st = s.stypeId || 0;
        list.push({
          id: s.id, name: s.name || "",
          stypeId: st, stype: stypes[st] || "",
          icon: s.iconIndex || 0,
          from: classIds[s.id] ? "classLearn" : "own"
        });
      });
      return { id: id, own: own, ownCount: own.length, count: list.length, mergedCount: list.length, skills: list };
    },
    "actor.skill.add": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);
      if (!Array.isArray(act._realSkills)) act._realSkills = (act.skills ? act.skills().slice() : []);
      if (!Array.isArray(act._skills)) act._skills = [];

      var ids = a.ids;
      if (typeof ids === "string") ids = ids.split(",");
      if (!ids || !ids.length) throw new Error("ids 为空");

      var have = {};
      act._realSkills.forEach(function (s) { if (s) have[s.id] = 1; });

      var added = [], skipped = [], missing = [];
      ids.forEach(function (raw) {
        var sid = Number(raw);
        if (!isFinite(sid) || sid <= 0) return;
        if (!$dataSkills[sid]) { missing.push(sid); return; }
        if (have[sid]) { skipped.push(sid); return; }
        act._realSkills.push($dataSkills[sid]);
        if (act._skills.indexOf(sid) < 0) act._skills.push(sid);
        have[sid] = 1;
        added.push(sid);
      });

      // 加完回头查一遍：会不会被 hideIfLearnedSkill 藏起来（升级链用的机制）
      var now = act._realSkills.map(function (s) { return s && s.id; });
      var risk = [];
      added.forEach(function (sid) {
        var sk = $dataSkills[sid];
        var hits = [];
        (sk.hideIfLearnedSkill || []).forEach(function (x) {
          if (x !== sid && now.indexOf(x) >= 0) hits.push(x);
        });
        now.forEach(function (other) {
          if (other === sid) return;
          var o = $dataSkills[other];
          if (o && (o.hideIfLearnedSkill || []).indexOf(sid) >= 0) hits.push(other);
        });
        if (hits.length) risk.push({ id: sid, name: sk.name, by: hits });
      });

      return {
        id: id, added: added, skipped: skipped, missing: missing,
        ownCount: act._skills.length,
        mergedCount: (typeof act.skills === "function" ? act.skills().length : act._skills.length),
        hiddenRisk: risk
      };
    },
    "actor.skill.remove": function (a) {
      var id = Number(a.id) || 1;
      var act = $gameActors.actor(id);
      if (!act) throw new Error("no such actor: " + id);
      if (!Array.isArray(act._realSkills)) act._realSkills = (act.skills ? act.skills().slice() : []);
      if (!Array.isArray(act._skills)) act._skills = [];

      var ids = a.ids;
      if (typeof ids === "string") ids = ids.split(",");
      if (!ids || !ids.length) throw new Error("ids 为空");

      var classIds = {};
      try {
        (act.currentClass().learnings || []).forEach(function (l) { classIds[l.skillId] = 1; });
      } catch (e) {}

      var removed = [], fromClass = [], notFound = [];
      ids.forEach(function (raw) {
        var sid = Number(raw);
        if (!isFinite(sid) || sid <= 0) return;
        var hit = false;
        for (var i = act._realSkills.length - 1; i >= 0; i--) {
          var s = act._realSkills[i];
          if (s && s.id === sid) { act._realSkills.splice(i, 1); hit = true; }
        }
        var j = act._skills.indexOf(sid);
        if (j >= 0) act._skills.splice(j, 1);
        if (hit) removed.push(sid);
        else if (classIds[sid]) fromClass.push(sid);
        else notFound.push(sid);
      });

      return {
        id: id, removed: removed, fromClass: fromClass, notFound: notFound,
        ownCount: act._skills.length,
        mergedCount: act.skills().length
      };
    },
    "actor.info": function (a) {      var act = $gameActors.actor(Number(a.id) || 1);
      return {
        id: act.actorId(), name: act.name(), level: act.level,
        hp: act.hp, mhp: act.mhp, mp: act.mp, mmp: act.mmp,
        exp: safeGet(function () { return act.currentExp() - act.currentLevelExp(); }, -1)
      };
    },
    "actor.hp.set": function (a) {
      var act = $gameActors.actor(Number(a.id) || 1);
      var before = act.hp;
      act.setHp(Number(a.value));
      return { id: act.actorId(), before: before, hp: act.hp };
    },
    "actor.mp.set": function (a) {
      var act = $gameActors.actor(Number(a.id) || 1);
      var before = act.mp;
      act.setMp(Number(a.value));
      return { id: act.actorId(), before: before, mp: act.mp };
    },
    "party.recover": function () {
        var n = 0;
        $gameParty.members().forEach(function (a) { a.recoverAll(); n++; });
        // 宝宝不吃这条：实测 mhp 恒为 1、mmp 恒为 0，恢复对它没有实际意义
        return { count: n };
    },

    // ---- 宝宝：名册 / 详情 / 治疗 / 出战 / 技能 ----
    // 单独治宝宝：传 id 只治这一只，不传治全部
    "bb.heal": function (a) {
        var only = Number(a.id) || 0;
        var n = 0;
        ($gameParty._baobaos || []).forEach(function (id) {
            if (!id) return;
            if (only && id !== only) return;
            var b = $gameActors._data[id];
            if (!b) return;
            b.recoverAll();
            n++;
        });
        return { count: n };
    },
    // 名册口径：模板 id 101~999、classId 101 的那批，就是游戏里所有能当宝宝的怪。
    // 实例 id 从 1001 起，靠实例的 baseid 挂回模板。
    "bb.roster": function () {
        // 出战看 _getActorShares（键里带上实例 id），_OutBB 是「传出」，两回事
        var shares = $gameParty._getActorShares || {};
        var outBB = $gameParty._OutBB;
        var transId = outBB ? outBB._actorId : 0;

        var byTpl = {};
        ($gameParty._baobaos || []).forEach(function (id) {
            if (!id) return;
            var a = $gameActors._data[id];
            if (!a) return;
            var t = Number(a.baseid) || 0;
            if (!byTpl[t]) byTpl[t] = [];
            byTpl[t].push(id);
        });

        // BBBD:序列号:档数:权重... → 档数越高越稀罕，权重均值代表体质
        function bbdOf(note) {
            var m = String(note || "").match(/<BBBD:([^>]*)>/i);
            if (!m) return { tiers: 0, sum: 0, score: 0, text: "" };
            var parts = m[1].split(":").map(function (x) { return parseInt(x.trim(), 10) || 0; });
            var tiers = parts.length > 1 ? parts[1] : 0;
            var weights = parts.slice(2);
            var sum = 0;
            weights.forEach(function (w) { sum += w; });
            var avg = weights.length ? sum / weights.length : 0;
            return { tiers: tiers, sum: sum, score: tiers * 100 + Math.round(avg), text: m[1] };
        }

        var entries = [];
        for (var i = 101; i < 1000; i++) {
            var d = $dataActors[i];
            if (!d || !d.name || d.classId !== 101) continue;

            var insts = byTpl[i] || [];
            var base = {
                tplId: i,
                name: String(d.name).replace(/\\i\[\d+\]/g, "").trim(),
                bbd: bbdOf(d.note),
                instCount: insts.length
            };

            // 仓库里没有这种宝宝就不列，名册只给已抓到的
            if (!insts.length) continue;

            insts.forEach(function (aid, idx) {
                var a = $gameActors._data[aid];
                entries.push(Object.assign({}, base, {
                    actorId: aid,
                    out: Object.prototype.hasOwnProperty.call(shares, String(aid)),
                    trans: aid === transId,
                    seq: idx + 1,
                    level: a ? a._level : 1,
                    skills: a ? (a._skills || []).length : 0,
                    learn: a ? Math.floor(a.BBLeranCount || 0) : 0,
                    gold: a ? !!a.isFlash : false,
                    mutate: a ? (Number(a._battlerHue) || 0) !== 0 : false
                }));
            });
        }

        entries.sort(function (a, b) {
            return b.bbd.score - a.bbd.score || a.tplId - b.tplId;
        });

        return { entries: entries, total: entries.length };
    },
    // 详情：传实例 id（>=1000）或模板 id，模板会自动找实例（出战优先）
    "bb.detail": function (a) {
        var want = Number(a.id) || 0;
        var aid = want >= 1000 ? want : 0;
        var tplId = want >= 1000 ? 0 : want;

        if (!aid && tplId) {
            // 优先挑正在出战的那只（_getActorShares 里有键）
            var shares = $gameParty._getActorShares || {};
            ($gameParty._baobaos || []).some(function (id) {
                if (!id || !Object.prototype.hasOwnProperty.call(shares, String(id))) return false;
                var x = $gameActors._data[id];
                if (x && Number(x.baseid) === tplId) { aid = id; return true; }
                return false;
            });
            if (!aid) {
                ($gameParty._baobaos || []).some(function (id) {
                    var x = id ? $gameActors._data[id] : null;
                    if (x && Number(x.baseid) === tplId) { aid = id; return true; }
                    return false;
                });
            }
        }

        var act = aid ? $gameActors._data[aid] : null;
        if (act) tplId = Number(act.baseid) || tplId;
        var tpl = $dataActors[tplId] || {};

        var params = [];
        if (act) for (var p = 0; p < 8; p++) params.push(act.param(p));

        function skInfo(sid) {
            var s = $dataSkills[sid] || {};
            return {
                id: sid,
                name: s.name || "",
                desc: s.description || "",
                note: String(s.note || ""),
                icon: typeof s.iconIndex === "number" ? s.iconIndex : -1
            };
        }

        var skills = [];
        if (act) (act._skills || []).forEach(function (sid) { skills.push(skInfo(sid)); });

        var core = [];
        if (act) (act._bbSkill || []).forEach(function (sid) { core.push(skInfo(sid)); });

        var bbdText = "";
        var m = String(tpl.note || "").match(/<BBBD:([^>]*)>/i);
        if (m) bbdText = m[1];

        return {
            owned: !!act,
            tplId: tplId,
            actorId: aid,
            name: String(act ? act._name : (tpl.name || "")).replace(/\\i\[\d+\]/g, "").trim(),
            gold: act ? !!act.isFlash : false,
            mutate: act ? (Number(act._battlerHue) || 0) !== 0 : false,
            level: act ? act._level : (tpl.initialLevel || 1),
            exp: act ? safeGet(function () { return act.currentExp() - act.currentLevelExp(); }, -1) : -1,
            nextExp: act ? safeGet(function () { return act.nextLevelExp() - act.currentLevelExp(); }, -1) : -1,
            params: params,
            paramPlus: act && Array.isArray(act._paramPlus) ? act._paramPlus.slice(0, 8) : [0, 0, 0, 0, 0, 0, 0, 0],
            learn: act ? Math.floor(act.BBLeranCount || 0) : 0,
            core: core,
            skills: skills,
            equips: equipSlotRows(act),
            bbdText: bbdText
        };
    },
    // 宠物被动池：397 个。只回原始字段（name/desc/note/icon），效果和品质在工具端解析
    "bb.skill.pool": function () {
        var list = [];
        for (var i = 1; i < $dataSkills.length; i++) {
            var s = $dataSkills[i];
            if (!s || !s.name) continue;
            var desc = String(s.description || "");
            if (desc.indexOf("宠物被动") < 0) continue;
            list.push({
                id: i,
                name: s.name,
                desc: desc,
                note: String(s.note || ""),
                icon: typeof s.iconIndex === "number" ? s.iconIndex : -1
            });
        }
        return { entries: list, total: list.length };
    },
    // 加技能：_skills（界面）和 _realSkills（战斗）必须一起写，单写 _skills 战斗中放不出来
    "bb.skill.add": function (a) {
        var aid = Number(a.id) || 0;
        var act = $gameActors._data[aid];
        if (!act) throw new Error("没有这个宝宝实例：" + aid);
        if (!Array.isArray(act._realSkills)) act._realSkills = [];
        // 不传 cap 就不限制，加多少由工具那边的人自己决定
        var cap = Number(a.cap) > 0 ? Number(a.cap) : Infinity;
        var ids = (a.ids || []).map(Number).filter(function (x) { return x > 0; });
        var added = [], skipped = [];
        // 已学记录也补：游戏靠它拦"再学一遍同一个要诀"，不写的话照样收你一点技能点
        if (!act._BBLearn || typeof act._BBLearn !== "object") act._BBLearn = {};
        ids.forEach(function (sid) {
            if (act._skills.indexOf(sid) >= 0) { skipped.push(sid); return; }
            if (act._skills.length >= cap) { skipped.push(sid); return; }
            var s = $dataSkills[sid];
            if (!s) return;
            act._skills.push(sid);
            act._BBLearn[sid] = true;
            var dup = false;
            act._realSkills.forEach(function (r) { if (r && r.id === sid) dup = true; });
            if (!dup) act._realSkills.push(s);
            added.push(sid);
        });
        syncBBPassive(act);
        return { id: aid, added: added, skipped: skipped, count: act._skills.length, learn: Math.floor(act.BBLeranCount || 0), cap: isFinite(cap) ? cap : -1, onlyHX: act._OnlyHX === true, onlyJC: act._OnlyJC === true };
    },
    "bb.skill.remove": function (a) {
        var aid = Number(a.id) || 0;
        var act = $gameActors._data[aid];
        if (!act) throw new Error("没有这个宝宝实例：" + aid);
        if (!Array.isArray(act._realSkills)) act._realSkills = [];
        var ids = (a.ids || []).map(Number);
        var removed = [];
        ids.forEach(function (sid) {
            var j = act._skills.indexOf(sid);
            if (j >= 0) { act._skills.splice(j, 1); removed.push(sid); }
            // 顺带把已学记录抹掉，不然游戏里再吃一本同一个要诀还是"已经掌握"
            if (act._BBLearn && typeof act._BBLearn === "object") { try { delete act._BBLearn[sid]; } catch (e) { act._BBLearn[sid] = false; } }
            for (var i = act._realSkills.length - 1; i >= 0; i--) {
                if (act._realSkills[i] && act._realSkills[i].id === sid) act._realSkills.splice(i, 1);
            }
        });
        syncBBPassive(act);
        return { id: aid, removed: removed, count: act._skills.length, learn: Math.floor(act.BBLeranCount || 0), onlyHX: act._OnlyHX === true, onlyJC: act._OnlyJC === true };
    },
    // 技能点：存值 = 点数 × 1.0012；19 是面板上限，20 点直接崩（被动清空、点数读回 0）
    "bb.point.set": function (a) {
        var aid = Number(a.id) || 0;
        var act = $gameActors._data[aid];
        if (!act) throw new Error("没有这个宝宝实例：" + aid);
        var n = Math.floor(Number(a.point));
        if (!(n >= 0)) throw new Error("点数不合法：" + a.point);
        if (n > 19) n = 19;
        var before = Math.floor(Number(act.BBLeranCount) || 0);
        act.BBLeranCount = n * 1.0012;
        return { id: aid, before: before, point: n };
    },
    // 一键清空：格子数 = 原已学 + 原剩余，全部退成空格
    "bb.skill.clear": function (a) {
        var aid = Number(a.id) || 0;
        var act = $gameActors._data[aid];
        if (!act) throw new Error("没有这个宝宝实例：" + aid);
        var had = (act._skills || []).length;
        var learn = Math.floor(act.BBLeranCount || 0);
        var total = had + learn;
        act._skills = [];
        act._realSkills = [];
        act._BBLearn = {};
        act.BBLeranCount = total * 1.0012;
        syncBBPassive(act);
        return { id: aid, cleared: had, learnNow: total, onlyHX: act._OnlyHX === true, onlyJC: act._OnlyJC === true };
    },
    // 出战/休息：真正的出战名单是 _getActorShares，键里带上这只实例 id。
    // _OutBB 是「传出」（挑战模式 → 自由模式的跨档继承），别拿来当出战用。
    "bb.out.set": function (a) {
        var shares = $gameParty._getActorShares;
        if (!shares || typeof shares !== "object") throw new Error("没找到 _getActorShares");
        var aid = Number(a.id) || 0;

        if (a.out === false) {
            // 休息：只摘这一只；不带 id 就把所有宝宝一起摘掉
            if (aid) {
                if (Object.prototype.hasOwnProperty.call(shares, String(aid))) delete shares[String(aid)];
            } else {
                Object.keys(shares).forEach(function (k) {
                    if (Number(k) >= 1000) delete shares[k];
                });
            }
            return { outActorId: aid, out: false };
        }

        var act = $gameActors._data[aid];
        if (!act) throw new Error("没有这个宝宝实例：" + aid);
        if (act.isBB !== true) throw new Error("这不是宝宝：" + aid);
        if (!Object.prototype.hasOwnProperty.call(shares, String(aid))) shares[String(aid)] = [];
        return { outActorId: aid, out: true };
    },
    "bb.param.set": function (a) {
        var act = $gameActors._data[Number(a.id) || 0];
        if (!act) throw new Error("没有这个宝宝实例：" + a.id);
        var idx = Number(a.index);
        var want = Number(a.value);
        if (!(idx >= 0 && idx <= 7)) throw new Error("属性下标超范围（0~7）: " + a.index);
        if (!isFinite(want)) throw new Error("数值不对：" + a.value);
        var before = act.param(idx);
        var plus = Number((act._paramPlus || [])[idx]) || 0;
        var raw = before - plus;
        if (!Array.isArray(act._paramPlus)) act._paramPlus = [0, 0, 0, 0, 0, 0, 0, 0];
        act._paramPlus[idx] = want - raw;
        return { id: Number(a.id), index: idx, before: before, value: act.param(idx) };
    },
    // 宝宝装备槽：宝宝是副本实例，不能拿去 $dataArmors 查表，必须从 _equips 里解
    "bb.equip.list": function (a) {
        var act = $gameActors._data[Number(a.id) || 0];
        if (!act) throw new Error("没有这个宝宝实例：" + a.id);
        return { id: Number(a.id), equips: equipSlotRows(act) };
    },
    "bb.equip.detail": function (a) {
        var act = $gameActors._data[Number(a.id) || 0];
        if (!act) throw new Error("没有这个宝宝实例：" + a.id);
        var slot = Number(a.slot) || 0;
        var item = equipSlotItem(act, slot);
        if (!item || !item.name) throw new Error("第 " + (slot + 1) + " 格是空的");
        var kind = item.atypeId !== undefined ? "a" : "w";   // 防具有 atypeId，武器没有
        var q = equipQuality(item);
        var lines = [];
        (item.descParams || []).forEach(function (row, i) {
            if (i === 0) return;                               // 第 0 行是名字，不重复展示
            if (!row || typeof row[0] !== "string") return;
            lines.push({ t: String(row[0] || ""), c: row[2] || "" });
        });
        return {
            slot: slot, kind: kind, id: item.id, name: item.name,
            b: equipBaseId(item),
            q: q.text, qc: q.color,
            ic: item.iconIndex || 0,
            ty: equipTypeName(kind, item),
            lv: equipLevel(item),
            pr: item.price || 0,
            p: item.params || [],
            sl: item.upgradeSlots || 0,
            sm: equipSlotMax(item),
            lines: lines
        };
    },
    // 只改数值，不换装。params 是 8 项基础，slots 是强化槽数（想写多少写多少，炸了自负）
    "bb.equip.set": function (a) {
        var act = $gameActors._data[Number(a.id) || 0];
        if (!act) throw new Error("没有这个宝宝实例：" + a.id);
        var slot = Number(a.slot) || 0;
        var item = equipSlotItem(act, slot);
        if (!item || !item.name) throw new Error("第 " + (slot + 1) + " 格是空的");

        if (Array.isArray(a.params)) {
            var np = [];
            for (var i = 0; i < 8; i++) np.push(Number(a.params[i]) || 0);
            item.params = np;
        }
        if (a.slots !== undefined) {
            var cur = Number(item.upgradeSlots) || 0;
            var want = Math.max(0, Math.floor(Number(a.slots) || 0));
            var delta = want - cur;
            if (delta !== 0) {
                item.upgradeSlots = want;
                var orig = Number(item.originalUpgradeSlots);
                if (!isFinite(orig)) orig = cur;
                item.originalUpgradeSlots = Math.max(0, orig + delta);
            }
        }
        // 不碰 refresh()：宝宝身上那层包装会连环重算，一调整只就掉数据
        return { slot: slot, id: item.id, p: item.params, sl: item.upgradeSlots, sm: equipSlotMax(item) };
    },
    // 图片解密钥匙：img 全加密成 .rpgmvp，工具侧要用它解
    // 角色全档案：属性/装备/技能/状态/头像，详情弹框用
    "actor.detail": function (a) {
        var id = Number(a.id);
        var act = $gameActors.actor(id);
        var d = $dataActors[id] || {};

        var params = [];
        for (var p = 0; p < 8; p++) params.push(act.param(p));

        var equips = [];
        // 物品品质：和技能同一套取法，优先 descParams 里作者手写的「品质：X」段
        function itemQuality(item) {
            if (!item) return { text: "", color: "" };
            var dp = item.descParams || [];
            for (var k = 0; k < dp.length; k++) {
                if (dp[k] && typeof dp[k][0] === "string" && dp[k][0].indexOf("品质：") === 0) {
                    return { text: dp[k][0].replace("品质：", ""), color: dp[k][2] || "" };
                }
            }
            var m = String(item.note || "").match(/<Quality[:：]\s*([^>]+)>/i);
            return m ? { text: m[1].trim(), color: "" } : { text: "", color: "" };
        }
        var slots = act._equips || [];
        for (var i = 0; i < slots.length; i++) {
            var gi = slots[i];
            // MV 1.6 的槽位是 Game_Item，取真实道具要走 object()；老版本可能直接存数字
            var item = null;
            if (gi) {
                if (typeof gi.object === "function") item = gi.object();
                else if (typeof gi === "number") item = $dataWeapons[gi] || $dataArmors[gi] || null;
            }
            var q = itemQuality(item);
            equips.push({
                slot: i,
                // MV 的槽位显示名是 equipTypes[i + 1]，索引 0 是空占位
                type: ($dataSystem.equipTypes && $dataSystem.equipTypes[i + 1]) || "",
                name: item ? item.name : "",
                id: item ? item.id : 0,
                // 武器/防具两张表 id 段重叠，详情命令必须带 kind
                // （原来用 DataManager.isWeapon，新版拿不到，改看字段：防具有 atypeId）
                kind: item ? (item.atypeId !== undefined ? "a" : "w") : "",
                ic: item ? (typeof item.iconIndex === "number" ? item.iconIndex : -1) : -1,
                q: q.text,
                qc: q.color
            });
        }

        var stypes = $dataSystem.skillTypes || [];
        // 不用 act.skills()：它是被游戏包过的（native 包装），实测增删 _skills 后
        // 同一帧里还返回旧结果，详情页就会「添加了不刷新 / 删了还挂在别的分组」。
        // 这里按来源自己拼：_skills（手动学会，一定是最新的）→ 角色特质 → 职业特质
        // → 职业习得表 → 装备 → 状态，顺序即优先级，同 id 只留第一条。
        var skills = [];
        var seenSkill = {};
        function pushSkill(s, from) {
            if (!s || !s.id || seenSkill[s.id]) return;
            seenSkill[s.id] = 1;
            var st = s.stypeId || 0;
            skills.push({
                id: s.id, name: s.name || "",
                stypeId: st,
                stype: stypes[st] || "",
                mp: s.mpCost || 0, tp: s.tpCost || 0,
                icon: (typeof s.iconIndex === "number" ? s.iconIndex : -1),
                desc: s.description || "",
                from: from
            });
        }
        (act._skills || []).forEach(function (id) { pushSkill($dataSkills[id], "own"); });

        var actorData = $dataActors[act._actorId] || {};
        (actorData.traits || []).forEach(function (t) {
            if (t.code === 43 || t.code === 44) pushSkill($dataSkills[Number(t.dataId)], "actorTrait");
        });

        var clsData = $dataClasses[act._classId] || {};
        (clsData.traits || []).forEach(function (t) {
            if (t.code === 43 || t.code === 44) pushSkill($dataSkills[Number(t.dataId)], "classTrait");
        });
        (clsData.learnings || []).forEach(function (l) {
            if (Number(l.level) <= act.level) pushSkill($dataSkills[l.skillId], "classLearn");
        });

        (typeof act.equips === "function" ? act.equips() : []).forEach(function (e) {
            if (!e) return;
            (e.skills || []).forEach(function (sid) { pushSkill($dataSkills[sid], "equip"); });
            var m = String(e.note || "").match(/<SkillAdd:([^>]*)>/i);
            if (m) (m[1].match(/\d+/g) || []).forEach(function (x) {
                pushSkill($dataSkills[parseInt(x, 10)], "equip");
            });
        });

        (typeof act.states === "function" ? act.states() : []).forEach(function (st) {
            if (!st) return;
            (st.traits || []).forEach(function (t) {
                if (t.code === 43 || t.code === 44) pushSkill($dataSkills[Number(t.dataId)], "state");
            });
        });

        var states = (act._states || []).map(function (sid) {
            var s = $dataStates[sid] || {};
            return { id: sid, name: s.name || "", icon: s.iconIndex || 0 };
        });

        // 扩展属性：游戏里全是 Game_Actor 原型链上的 getter。
        // 名字是加密代码里写死的，这里只能按缩写对应：
        //   hit/eva/cri/cev/mev/mrf 命中/闪避/暴击/暴击回避/魔法回避/魔法反射
        //   cnt 攻击次数（游戏显示值 = cnt + 1）、grd 格挡、criD 暴击伤害（2 = 200%）
        //   fdr 最终伤害、FSDJ 粉碎打击、dang 物理反击
        var statKeys = ["hit", "eva", "cri", "cev", "mev", "mrf",
            "cnt", "grd", "criD", "fdr", "FSDJ", "dang"];
        var stats = {};
        statKeys.forEach(function (k) {
            stats[k] = safeGet(function () { return act[k]; }, null);
        });

        // 学习路线：A 线（战技/魔法）与 B 线（特性/被动），逗号分阶、空格分同阶技能
        function learnLine(tag) {
            var m = ((d.note || "")).match(new RegExp("<" + tag + ":([^>]*)>", "i"));
            return m ? m[1].trim() : "";
        }
        function tierCount(str) {
            if (!str) return [];
            return str.split(",").map(function (g) {
                return g.trim().split(/\s+/).filter(function (x) { return x.length > 0; }).length;
            });
        }
        var learnA = learnLine("LearnSkillA");
        var learnB = learnLine("LearnSkillB");

        var treeM = (d.note || "").match(/TreeType:\s*([\d,\s]+)/i);
        var trees = treeM ? treeM[1].split(",").map(function (x) { return parseInt(x.trim(), 10); })
            .filter(function (n) { return !isNaN(n); }) : [];

        return {
            id: id,
            name: act.name(),
            nickname: d.nickname || "",
            quality: actorQuality(d),
            classId: d.classId || 0,
            sp: Math.floor(act._stsSp || 0),
            learned: (act._skills || []).slice(),
            learSaveA: (act._learSaveA || []).slice(),
            learSaveB: (act._learSaveB || []).slice(),
            learnA: learnA,
            learnB: learnB,
            learnATiers: tierCount(learnA),
            learnBTiers: tierCount(learnB),
            trees: trees,
            level: act.level,
            // 这游戏每级门槛不是从 0 起算的（lv1 就是 25），界面要的是"本级已得/本级所需"
            // 所以两边都得减掉本级起点，不能直接给绝对值
            exp: act.currentExp() - act.currentLevelExp(),
            nextExp: act.nextLevelExp() - act.currentLevelExp(),
            tp: act.tp,
            mtp: act.maxTp(),
            profile: d.profile || "",
            faceName: d.faceName || "",
            faceIndex: d.faceIndex || 0,
            params: params,
            // 工具写进去的增量（游戏原生恒为 0），用来在界面上标「+N」
            paramPlus: Array.isArray(act._paramPlus) ? act._paramPlus.slice(0, 8) : [0, 0, 0, 0, 0, 0, 0, 0],
            stats: stats,
            equips: equips,
            skills: skills,
            states: states
        };
    },
    // 角色名册：可玩角色（排除宝宝/敌人模板 classId 101），带四种状态
    "actor.roster": function () {
        var party = $gameParty;
        var actors = party._actors || [];
        var battle = party._battleMembers || [];
        var save = party._saveactors || [];

        var inTeam = {}, inSave = {}, inBattle = {};
        actors.forEach(function (id) { inTeam[id] = 1; });
        save.forEach(function (id) { inSave[id] = 1; });
        battle.forEach(function (id) { if (id) inBattle[id] = 1; });

        var out = [];
        for (var i = 1; i < $dataActors.length; i++) {
            var d = $dataActors[i];
            if (!d || !d.name) continue;
            if (d.classId === 101) continue;

            var owned = !!(inTeam[i] || inSave[i]);
            var row = {
                id: i,
                name: d.name,
                nickname: d.nickname || "",
                quality: actorQuality(d),
                classId: d.classId || 0,
                owned: owned,
                inTeam: !!inTeam[i],
                battling: !!inBattle[i],
                inSave: !!inSave[i]
            };

            if (owned) {
                var act = $gameActors.actor(i);
                row.level = act.level;
                row.hp = act.hp;   row.mhp = act.mhp;
                row.mp = act.mp;   row.mmp = act.mmp;
            } else {
                row.level = d.initialLevel || 1;
                row.hp = -1;  row.mhp = -1;
                row.mp = -1;  row.mmp = -1;
            }
            out.push(row);
        }

        var slots = battle.length || (party._BattleMaxSize || 4);
        var free = 0;
        battle.forEach(function (v) { if (!v) free++; });

        return {
            entries: out,
            total: out.length,
            leaderId: actors.length ? actors[0] : 0,
            slots: slots,
            freeSlots: free
        };
    },
    // 上战：把角色列表里的人放进空战位（不动 _actors 顺序）
    "party.up": function (a) {
        var id = Number(a.id);
        var party = $gameParty;
        if (party._actors.indexOf(id) < 0) throw new Error("不在角色列表里：" + id);
        var bm = party._battleMembers;
        if (bm.indexOf(id) >= 0) return { id: id, changed: false, battleMembers: bm.slice() };
        var slot = -1;
        for (var i = 0; i < bm.length; i++) { if (!bm[i]) { slot = i; break; } }
        if (slot < 0) throw new Error("参战位已满（" + bm.length + " 个），先下战一个");
        bm[slot] = id;
        return { id: id, changed: true, slot: slot, battleMembers: bm.slice() };
    },
    // 下战：清空该角色的战位，至少保留 1 人参战
    "party.down": function (a) {
        var id = Number(a.id);
        var party = $gameParty;
        var bm = party._battleMembers;
        var idx = bm.indexOf(id);
        if (idx < 0) return { id: id, changed: false, battleMembers: bm.slice() };
        var alive = 0;
        bm.forEach(function (v) { if (v) alive++; });
        if (alive <= 1) throw new Error("至少保留 1 人参战");
        bm[idx] = 0;
        return { id: id, changed: true, slot: idx, battleMembers: bm.slice() };
    },
    // 取出：仓库 → 角色列表，不自动上战
    "party.take": function (a) {
        var id = Number(a.id);
        var party = $gameParty;
        var si = party._saveactors.indexOf(id);
        if (si < 0) throw new Error("仓库里没有这个角色：" + id);
        party._saveactors.splice(si, 1);
        if (party._actors.indexOf(id) < 0) party._actors.push(id);
        return { id: id, actors: party._actors.slice(), saveActors: party._saveactors.slice() };
    },
    // 存入仓库：角色列表 → 仓库；领队、最后一个参战者禁止
    "party.store": function (a) {
        var id = Number(a.id);
        var party = $gameParty;
        var ai = party._actors.indexOf(id);
        if (ai < 0) throw new Error("角色列表里没有这个角色：" + id);
        if (ai === 0) throw new Error("领队不能存入仓库");
        var bm = party._battleMembers;
        var bi = bm.indexOf(id);
        var alive = 0;
        bm.forEach(function (v) { if (v) alive++; });
        if (bi >= 0 && alive <= 1) throw new Error("这是唯一参战角色，存入后没人上场");
        party._actors.splice(ai, 1);
        if (bi >= 0) bm[bi] = 0;
        if (party._saveactors.indexOf(id) < 0) party._saveactors.push(id);
        return { id: id, actors: party._actors.slice(), battleMembers: bm.slice(), saveActors: party._saveactors.slice() };
    },
    "map.info": function (a) {
        var mapId = $gameMap.mapId();
        var px = $gamePlayer.x, py = $gamePlayer.y;
        var showHidden = a.hidden === true;
        var evs = [];
        // 新版 $dataMap.events 不是数组了（是以 id 为键的对象，没有 length），
        // 所以不能再按下标扫，改成扫游戏已经建好的事件实例，再用 _eventId 回查定义
        var defs = $dataMap.events || {};
        var insts = $gameMap._events || [];
        insts.forEach(function (e) {
            if (!e || e._erased) return;
            var d = defs[e._eventId];
            if (!d) return;
            var idx = e._pageIndex;
            if (idx < 0) {
                if (!showHidden) return;
                idx = 0;
            }
            var pg = (d.pages && d.pages[idx]) ? d.pages[idx] : null;
            var im = (pg && pg.image) ? pg.image : {};
            var chara = im.characterName || "";
            var tile = im.tileId || 0;
            if (!showHidden && chara === "" && tile === 0) return;

            // 只把显示文字的原文搬过去，怎么用（取 <名字> 之类）交给工具端
            var texts = [];
            (d.pages || []).forEach(function (dpg) {
                (dpg.list || []).forEach(function (c) {
                    if (c && c.code === 401 && c.parameters) texts.push(String(c.parameters[0] || ""));
                });
            });

            evs.push({
                id: e._eventId,
                name: d.name || "",
                texts: texts,
                x: e._x,
                y: e._y,
                chara: chara,
                tile: tile,
                trigger: pg ? pg.trigger : -1
            });
        });
        return {
            mapId: mapId,
            mapName: ($gameMap.displayName ? $gameMap.displayName() : ""),
            px: px, py: py,
            events: evs
        };
    },
    // 数据表指纹：各表"有名字、且不是分隔行"的条目数，和 equip-export 的过滤规则保持一致。
    // 换模式/换版本后数字会变，工具端拿它决定要不要重导目录
    "data.stamp": function () {
        function okName(it) {
            var n = String((it && it.name) || "");
            if (!n) return false;
            return !(/^[-—－_\s]+$/.test(n) || n.indexOf("------") === 0);
        }
        function count(db) {
            if (!db || !db.length) return 0;
            var n = 0;
            for (var i = 1; i < db.length; i++) {
                if (okName(db[i])) n++;
            }
            return n;
        }
        return {
            w: count($dataWeapons),
            a: count($dataArmors),
            i: count($dataItems),
            s: count($dataSkills),
            c: ($dataClasses || []).length,
            ac: ($dataActors || []).length
        };
    },
    "map.goto": function (a) {
        var cur = safeGet(function () { return ZS.stage ? ZS.stage.constructor.name : ""; }, "");
        if(cur !== 'Scene_Map') {
            throw new Error("当前不在游戏地图里（" + cur + "），先关掉菜单或对话再跳转");
        }
        var mapId = Number(a.mapId), x = Number(a.x), y = Number(a.y);
        if (!(mapId > 0)) throw new Error("地图编号不对：" + a.mapId);
        var tx = x, ty = y, face = 2;
        if (a.near !== false) {
            var dirs = [
                { dx: 0,  dy: 1,  face: 8 },
                { dx: 1,  dy: 0,  face: 4 },
                { dx: 0,  dy: -1, face: 2 },
                { dx: -1, dy: 0,  face: 6 }
            ];
            for (var i = 0; i < dirs.length; i++) {
                var nx = x + dirs[i].dx, ny = y + dirs[i].dy;
                if ($gameMap.isPassable(nx, ny, 2) && $gameMap.eventsXy(nx, ny).length === 0) {
                    tx = nx; ty = ny; face = dirs[i].face; break;
                }
            }
        }
        // reserveTransfer(mapId, x, y, 方向, 淡入方式) 
        // 方向 2 = 朝下（落地时背对镜头），淡入方式 0 = 黑屏
        // 它 只是预约，地图场景下一帧才执行 淡出→加载→淡入，所以跳完立刻读坐标还是旧的，等一秒左右才到位
        $gamePlayer.reserveTransfer(mapId, tx, ty, face, 0);
        return { reserved: true, mapId: mapId, landX: tx, landY: ty, face: face };
    },
    "switch.list": function() {
        var names = $dataSystem.switches;
        var data = $gameSwitches._data;
        var out = [];
        for (var i = 1; i < names.length; i++) {
            out.push({ id: i, name: names[i] || "", value: !!data[i] });
        }
        return { entries: out };
    },
    "switch.set": function(a) {
        var id = Number(a.id);
        if (!(id > 0)) throw new Error("开关编号不对：" + a.id);
        if (!(id < $dataSystem.switches.length))
            throw new Error("开关编号超范围（共 " + ($dataSystem.switches.length - 1) + " 个）");
        var before = $gameSwitches.value(id);
        $gameSwitches.setValue(id, a.on === true);
        return { id: id, before: before, value: $gameSwitches.value(id) };
    },
    "var.list": function() {
        var names = $dataSystem.variables;
        var data = $gameVariables._data;
        var out = [];
        for (var i = 1; i < names.length; i++) {
            var v = data[i];
            if (v === undefined) v = 0;
            out.push({ id: i, name: names[i] || "", value: v });
        }
        return { entries: out };
    },
    "var.set": function(a) {
        var id = Number(a.id);
        if (!(id > 0)) throw new Error("变量编号不对：" + a.id);
        if (!(id < $dataSystem.variables.length))
            throw new Error("变量编号超范围（共 " + ($dataSystem.variables.length - 1) + " 个）");
        var before = $gameVariables.value(id);
        $gameVariables.setValue(id, a.value);      // 走官方接口，插件 hook 会跟着触发
        return { id: id, before: before, value: $gameVariables.value(id) };
    },
    "event.pages": function(a) {
        var d = $dataMap.events[Number(a.id)];
        if (!d) throw new Error("当前地图没有这个事件：" + a.id);
        var pages = (d.pages || []).map(function(pg, pi) {
            return {
                i: pi,
                cond: pg.conditions || {},
                trigger: pg.trigger,
                list: (pg.list || []).map(function(c) {
                    return { code: c.code, indent: c.indent, params: c.parameters || [] };
                })
            };
        });
        return { id: d.id, name: d.name || "", x: d.x, y: d.y, pages: pages };
    },

    // 副本恐惧值：不在变量也不在 HY.Intance 数组里，在 HY 内部
    // 只能借 IntanceFear(名字) 读、addFear(名字, 增量) 写；addFear 是纯加减，30 封顶
    "fear.list": function () {
        var items = (HY.Intance || []).map(function (it) {
            var n = (it && it[0]) || "";
            return {
                name: n,
                value: Number(safeGet(function () { return HY.IntanceFear(n); }, -1))
            };
        });
        return { cap: 30, items: items };
    },
    "fear.set": function (a) {
        var name = String(a.name || "");
        if (!name) throw new Error("缺少副本名");

        var target = Number(a.value);
        if (!(target >= 0 && target <= 30)) throw new Error("恐惧值只能填 0~30");

        var before = Number(safeGet(function () { return HY.IntanceFear(name); }, -1));
        if (before < 0) throw new Error("读不到这个副本的恐惧值：" + name);

        var diff = target - before;
        if (diff !== 0) HY.addFear(name, diff);

        return { name: name, before: before, value: Number(HY.IntanceFear(name)) };
    },

    // 清冷却：招募那三处私有计时 + _EventTime 整个数组一起归零
    "cd.list": function () {
        var gs = $gameSystem;
        return {
            // 三处私有计时：泰勒、泰文、酒馆老板
            privateCd: [
                { name: "泰勒招募", frames: Number(gs._PTadd) || 0 },
                { name: "泰文招募", frames: Number(gs._PTadd2) || 0 },
                { name: "酒馆招募", frames: Number(gs._JGadd) || 0 }
            ],
            events: (gs._EventTime || []).map(function (it) {
                return { name: String(it[0]), frames: Number(it[1]) || 0 };
            })
        };
    },
    "cd.clear": function () {
        var gs = $gameSystem;

        var before = {
            pt: gs._PTadd,
            pt2: gs._PTadd2,
            jg: gs._JGadd,
            events: (gs._EventTime || []).map(function (it) { return [it[0], it[1]]; })
        };

        gs._PTadd = 0;
        gs._PTadd2 = 0;
        gs._JGadd = 0;
        (gs._EventTime || []).forEach(function (it) { it[1] = 0; });

        return { before: before, after: { pt: gs._PTadd, pt2: gs._PTadd2, jg: gs._JGadd } };
    },

    // ===== 存档 =====
    // 图集：让游戏解密一张图片并写成文件（新版图片数据是加密的）
    "icon.dump": function (a) {
        var out = String(a.path || ICON_DUMP_PATH || "");
        if (!out) throw new Error("缺少 path");
        var r = zsDumpIcons(out);
        if (r !== "started") throw new Error(r);
        return { started: true, path: out };
    },
    // 文字色板（\c[n] 的 32 色），写成 json 数组
    "colors.dump": function (a) {
        var dst = String(a.path || "");
        if (!dst) throw new Error("缺少 path");
        var r = zsDumpColors(dst);
        if (r !== "started") throw new Error(r);
        return { started: true, path: dst };
    },
    // 单张图解密导出，例如 src="img/system/Window.png", dst="...\data\img\system\Window.png"
    "img.dump": function (a) {
        var src = String(a.src || "");
        var dst = String(a.dst || "");
        if (!src || !dst) throw new Error("缺少 src / dst");
        var r = zsDumpFile(src, dst, src);
        if (r !== "started") throw new Error(r);
        return { started: true, path: dst };
    },
    // 整目录解密导出，例如 src="img/faces", dst="...\data\img\faces"
    "img.dumpDir": function (a) {
        var src = String(a.src || "");
        var dst = String(a.dst || "");
        if (!src || !dst) throw new Error("缺少 src / dst");
        if (IMGQ) throw new Error("上一个导出任务还在跑：" + IMGQ.label);
        var r = zsDumpDir(src, dst, src);
        if (r !== "started") throw new Error(r);
        return { started: true, total: IMGQ ? IMGQ.total : 0 };
    },
    "img.dumpStatus": function () {
        if (!IMGQ) return { running: false };
        return { running: true, label: IMGQ.label, total: IMGQ.total };
    },
    // 槽位一览：游戏自己说有几个槽，每个槽有没有档、玩多久、什么时候存的
    "save.slots": function () {
        var max  = safeGet(function () { return DataManager.maxSavefiles(); }, 20);
        var info = safeGet(function () { return DataManager.loadGlobalInfo(); }, null);
        if (!info || !info.length) info = zsGlobalInfo() || [];
        var out  = [];
        for (var i = 1; i <= max; i++) {
            var d = info[i];
            out.push({
                id: i,
                exists: !!d,
                name: (d && d.title) || "",
                playtime: (d && d.playtime) || "",
                time: (d && d.timestamp) || 0
            });
        }
        return { max: max, slots: out };
    },
    // 存档：走游戏自己的「菜单 → 保存 → 选槽确认」流程
    // 原因：新版 DataManager 只在闭包里，外部拿不到，只能遥控游戏界面
    "save.game": function (a) {
        var slot = Math.floor(Number(a.slot));
        if (!(slot >= 1 && slot <= 20)) throw new Error("槽位超范围（1-20）：" + a.slot);
        if (PEND) throw new Error("上一个存档/读档操作还没完成");

        var cn = safeGet(function () { return ZS.stage ? ZS.stage.constructor.name : ""; }, "");
        if (cn !== "Scene_Map") throw new Error("只能在游戏地图里存档（当前：" + cn + "）");

        PEND = { kind: "save", step: 0, slot: slot, t: Date.now() };
        return { queued: true, slot: slot };
    },
    // 读档：同样借用游戏自己的「继续游戏 → 选槽确认」流程
    // 注意：必须在标题页发起（游戏里没有读档入口）
    "load.game": function (a) {
        var slot = Math.floor(Number(a.slot));
        if (!(slot >= 1 && slot <= 20)) throw new Error("槽位超范围（1-20）：" + a.slot);
        if (PEND) throw new Error("上一个存档/读档操作还没完成");

        var cn = safeGet(function () { return ZS.stage ? ZS.stage.constructor.name : ""; }, "");
        if (cn !== "Scene_Title" && cn !== "Scene_Load")
            throw new Error("读档要在标题页发起（当前：" + cn + "）");

        PEND = { kind: "load", step: 0, slot: slot, t: Date.now() };
        return { queued: true, slot: slot };
    },
    // 全队无敌：传 on 就改，不传就只查询
    "cheat.invincible": function (a) {
        ensureInvincible();
        if (typeof a.on === "boolean") CHEAT.invincible = a.on;
        return { invincible: CHEAT.invincible };
    },
    // 不遇敌：传 on 就改，不传就只查询
    "cheat.noencounter": function (a) {
        ensureNoEncounter();
        if (typeof a.on === "boolean") CHEAT.noEncounter = a.on;
        return { noEncounter: CHEAT.noEncounter };
    },
    // 一击必杀
    "cheat.onehit": function (a) {
        ensureOneHit();
        if (typeof a.on === "boolean") CHEAT.oneHit = a.on;
        return { oneHit: CHEAT.oneHit };
    },
    // 稀有掉落：最稀有的那档拉到 100%，其余照旧
    "cheat.bestdrop": function (a) {
        ensureBestDrop();
        if (typeof a.on === "boolean") CHEAT.bestDrop = a.on;
        return { bestDrop: CHEAT.bestDrop };
    },
    // 免 MP
    "cheat.nomp": function (a) {
        ensureNoCost();
        if (typeof a.on === "boolean") CHEAT.noMp = a.on;
        return { noMp: CHEAT.noMp };
    },
    // 免 TP
    "cheat.notp": function (a) {
        ensureNoCost();
        if (typeof a.on === "boolean") CHEAT.noTp = a.on;
        return { noTp: CHEAT.noTp };
    },
    // 经验 / 金钱 / 掉落倍率：不传参数就只查询
    "cheat.rate": function (a) {
        ensureRates();
        ensureDropRate();
        if (typeof a.exp === "number") RATE.exp = Math.max(1, Math.min(100, a.exp));
        if (typeof a.gold === "number") RATE.gold = Math.max(1, Math.min(100, a.gold));
        if (typeof a.drop === "number") RATE.drop = Math.max(1, Math.min(10, a.drop));
        if (typeof a.on === "boolean") RATE.on = a.on;
        return { exp: RATE.exp, gold: RATE.gold, drop: RATE.drop, on: RATE.on };
    },
    // 移速×2
    "cheat.speed": function (a) {
        ensureSpeed();
        if (typeof a.on === "boolean") CHEAT.speed = a.on;
        return { speed: CHEAT.speed };
    },
    "speed.rate": function (a) {
      if (!ensureSpeedRate()) throw new Error("还没进游戏，拿不到场景基类");

      if (a.rate !== undefined) {
        var n = Math.round(Number(a.rate));
        if (!(n >= 1 && n <= 3)) throw new Error("速度倍率只能 1~3");
        window.__zsRate = n;
      }

      return { rate: window.__zsRate || 1 };
    },
    // 穿墙：玩家直接忽略地形
    "cheat.through": function (a) {
        ensureThrough();
        if (typeof a.on === "boolean") CHEAT.through = a.on;
        return { through: CHEAT.through };
    },
    // 宝宝必现：能成为宝宝的怪，进战斗一定是宝宝
    "cheat.babyalways": function (a) {
        var hooked = ensureBabyAlways();
        if (typeof a.on === "boolean") CHEAT.babyAlways = a.on;
        return { babyAlways: CHEAT.babyAlways, hooked: hooked };
    },
    // 宝宝必金：只要是宝宝，就按最稀有那档（金）显示
    "cheat.goldbaby": function (a) {
        ensureGoldBaby();
        if (typeof a.on === "boolean") CHEAT.goldBaby = a.on;
        return { goldBaby: CHEAT.goldBaby };
    },
    // 宝宝必变异：给可抓的怪写固定色相，抓下来就是变异。
    // 只写色相还是 0 的怪，战斗里已经变异的原样保留。hue 不传就用默认 45（偏金）
    "cheat.babymutate": function (a) {
        ensureBabyAlways();
        ensureGoldBaby();
        if (typeof a.on === "boolean") CHEAT.babyMutate = a.on;
        if (typeof a.hue === "number" && a.hue >= 0 && a.hue <= 360) CHEAT.mutateHue = a.hue;
        return { babyMutate: CHEAT.babyMutate, hue: CHEAT.mutateHue };
    },
    // 抽卡保底：泰文、泰勒的三选一，保底出一个没拥有的最高品质，顺手把闪烁跳掉
    "cheat.gacha": function (a) {
        if (typeof a.on === "boolean") CHEAT.gachaFaithful = a.on;
        //开就起定时器，关就撤掉，按钮只负责这两件事
        if (CHEAT.gachaFaithful) ensureGacha(); else zsStopGacha();
        return { gachaFaithful: CHEAT.gachaFaithful, hooked: !!_gachaTimer };
    },
    // 宝宝压血：只把可抓的怪血压到 1（点一次压一次，不做开关）
    "cheat.weaken": function (a) {
        var n = zsWeakenBabies();
        if (n < 0) throw new Error("游戏还没进入可操作状态（需新游戏或读档）");
        return { weaken: true, count: n };
    },
    // 全体压血：场上所有活着的怪都压到 1（不分能不能抓）
    "cheat.weakenall": function (a) {
        var n = zsWeakenAll();
        if (n < 0) throw new Error("游戏还没进入可操作状态（需新游戏或读档）");
        return { weakenAll: true, count: n };
    }
  };

  // ===== 4. 分发：任何异常都变成结果，不吞掉 =====
  function exec(type, args) {
    var fn = H[type];
    if (!fn) return { ok: false, error: "unknown command: " + type };

    // 这几个命令不依赖已进入游戏的存档状态：
    //   ping        —— 探活
    //   console.eval —— 调试/诊断脚本入口（未 ready 时也要能跑，才能查为什么没 ready）
    var NO_GUARD = { "ping": 1, "console.eval": 1 };
    if (!NO_GUARD[type] && !gameReady()) {
      return {
        ok: false,
        error: "not-ready",
        detail: "游戏还没进入可操作状态（需新游戏或读档）"
      };
    }

    try {
      var ret = fn(args || {});
      // 返回 Promise 的命令（如图片）直接透传，交给调用方 then
      if (ret && typeof ret.then === "function") return ret;
      return { ok: true, payload: ret };
    } catch (e) {
      return { ok: false, error: String((e && e.message) || e) };
    }
  }

  // ===== 5. 传输：WebSocket 客户端 =====
  var GAMEKEY = "zs2";
  var WS_URL = "ws://127.0.0.1:47412/bridge/" + encodeURIComponent(GAMEKEY);

  var sock = null;
  var backoff = 1000;
  function connect() {
      try {
          sock = new WebSocket(WS_URL);
      } catch (e) {
          w("WebSocket 构造失败: " + e);
          setTimeout(connect, backoff);
          return;
      }

      sock.onopen = function() {
        backoff = 1000;
        w("WS 已连接 " + WS_URL);
        try {
            sock.send(JSON.stringify({
                t: "hello",
                bridgeVersion: "0.3",
                gameKey: GAMEKEY,
                scene: sceneName(),
                ready: gameReady()
            }));
        } catch (e) { w("hello 发送失败: " + e);}
      };

      sock.onmessage = function(ev) {
        var m;
        try { m = JSON.parse(ev.data); } catch (e) { w("非法消息: " + ev.data); return; }

        // 协议心跳
        if (m.t === "ping") {
            try { sock.send("{\"t\":\"pong\"}"); } catch (e) {}
            return;
        }

        if (m.t !== "cmd") return;

        var pending;
        try { pending = exec(m.type, m.args); }
        catch (e) { pending = { ok: false, error: String((e && e.message) || e) }; }

        Promise.resolve(pending).then(function (r) {
            var out = { t: "result", id: m.id, ok: r.ok };

            if (r.ok) {
                out.payload = r.payload === undefined ? null : r.payload;
            }else {
                out.error = r.error;
                if (r.detail) out.detail = r.detail;
            }

            try { sock.send(JSON.stringify(out)); } catch (e) { w("回包发送失败: " + e); }
            if (m.type !== "ping") w("执行 " + m.type + " (" + m.id + ") -> " + (r.ok ? "ok" : r.error));
        }, function (e) {
            var out = { t: "result", id: m.id, ok: false, error: String((e && e.message) || e) };
            try { sock.send(JSON.stringify(out)); } catch (ex) { w("回包发送失败: " + ex); }
            w("执行 " + m.type + " (" + m.id + ") -> " + out.error);
        });
      }

      sock.onclose = function () {
        w("WS 断开，2 秒后重连");
        setTimeout(connect, backoff);
        backoff = Math.min(5000, backoff * 2);
      }

      sock.onerror = function () { /* onclose 会接管 */ };
  }

  w("=== bridge 启动(WS) " + location.href + " ===");
  connect();
})();
