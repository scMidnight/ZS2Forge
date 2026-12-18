/**
 * ZS2Forge 手机端悬浮面板 —— v4
 *
 * 壳 + 常用页的第一个功能：金币。
 * 这一版开始接游戏了，但只碰金币，其它页面还是占位。
 *
 * 金币走的是游戏自己的接口（gainGold），不是直接写 _gold，
 * 这样界面刷新、存档一致性都由游戏那边负责。
 */
(function () {
  'use strict';

  if (window.__zs2f) { return; }

  var MENUS = [
    { key: 'home',  label: '常用' },
    { key: 'item',  label: '物品' },
    { key: 'actor', label: '角色' },
    { key: 'baby',  label: '宝宝' },
    { key: 'map',   label: '地图' }
  ];

  var BALL_SIZE = 56;
  var EDGE = 14;

  // 倍率：带数值，单独存。
  // 开关和倍率这两块状态挂在 window 上，不做模块私有变量 —— 面板被重新注入（拆壳重载、
  // 或者真机 WebView 那边重新加载脚本）的时候，钩子还留在各个原型的身上，它读的是同一块
  // 状态，所以不会出现"钩子开着一击必杀、面板却显示关着"这种对不上的情况。
  // 面板自己重建时也是从 window 上把这块捡回来，跟你上次关面板前看到的一致。
  var RATE = window.__zs2fRATE || (window.__zs2fRATE = { on: false, exp: 1, gold: 1, drop: 1 });

  var CH = window.__zs2fCH || (window.__zs2fCH = {
    invincible: false, noEncounter: false, oneHit: false, bestDrop: false,
    noMp: false, noTp: false, speed: false, through: false,
    babyAlways: false, goldBaby: false, babyMutate: false, gachaFaithful: false, adBlock: false
  });

  // 面板重载时 window 上那份是旧的，新加的开关它没有，补一下默认值，
  // 不然读 CH.babyMutate 拿到 undefined，开关画出来是关的、点了也没反应
  if (CH.babyMutate === undefined) { CH.babyMutate = false; }
  if (CH.gachaFaithful === undefined) { CH.gachaFaithful = false; }

  // 游戏速度：一帧跑几遍，跟 PC 的 ×N 一个意思。
  // 这个是个数字不是对象，钩子里每帧都去 window 上取现成的，别用闭包里的旧值
  var SPEED_RATE = Math.max(1, Math.min(8, Number(window.__zs2sRate) || 1));
  window.__zs2sRate = SPEED_RATE;

  // 地图页的坐标轮询，离开那一页就掐掉
  var mapTimer = null;

  /* ===================== 游戏接口 ===================== */

  var API = {
    // 先把背包那个全局对象拿到，后面所有功能都从这里起步
    party: function () {
      return window.SyQvmuPtcZcjMZ20 || null;
    },

    gold: function () {
      var p = API.party();
      if (!p || typeof p.gold !== 'function') { return null; }
      return p.gold();
    },

    setGold: function (v) {
      var p = API.party();
      if (!p || typeof p.gainGold !== 'function') { return null; }
      var before = p.gold();
      var target = Math.max(0, Math.floor(Number(v) || 0));
      p.gainGold(target - before);
      return p.gold();
    },

    // 名望没单独的对象，就是游戏变量 98
    vars: function () {
      return window.VQ0a8SzOYhrM9cKD || null;
    },

    // 所有角色的容器，按 id 取人：actor(id)
    actors: function () {
      return window.IflmhSuQM2eKKjnd || null;
    },

    // ---- 角色 ----
    // 队员 id 在 party._actors 里，实例得用 $gameActors.actor(id) 取
    actorList: function () {
      var P = API.party();
      var G = API.actors();
      if (!P || !G) { return null; }
      var ids = P._actors || [];
      var out = [];
      ids.forEach(function (aid) {
        var a = G.actor(aid);
        if (!a) { return; }
        var sp = 0;
        try { sp = Math.max(0, Math.floor(Number(a.stsSp()) + 1e-6)); } catch (e) {}
        out.push({
          id: aid,
          name: a.name(),
          level: a.level,
          hp: a.hp, mhp: a.mhp,
          mp: a.mp, mmp: a.mmp,
          tp: a.tp,
          sp: sp
        });
      });
      return out;
    },

    actorParams: function (id) {
      var G = API.actors();
      var a = G && G.actor(Number(id));
      if (!a) { return null; }
      var out = [];
      for (var i = 0; i < 8; i++) { out.push(a.param(i)); }
      return out;
    },

    // field: level / hp / mp / sp
    setActorStat: function (id, field, value) {
      var G = API.actors();
      var a = G && G.actor(Number(id));
      if (!a) { return null; }
      var n = Math.floor(Number(value));
      if (!isFinite(n)) { return null; }

      if (field === 'level') {
        n = Math.max(1, Math.min(a.maxLevel(), n));
        if (typeof a.changeLevel === 'function') { a.changeLevel(n, false); }
        else { a._level = n; }
        return a.level;
      }
      if (field === 'hp') { a.setHp(Math.max(0, Math.min(a.mhp, n))); return a.hp; }
      if (field === 'mp') { a.setMp(Math.max(0, Math.min(a.mmp, n))); return a.mp; }
      if (field === 'sp') {
        // 插件没给 setter，就直接落 _stsSp，这个字段就是"手里还剩多少点"
        n = Math.max(0, n);
        if (typeof a.setStsSp === 'function') { a.setStsSp(n); } else { a._stsSp = n; }
        try { return Math.max(0, Math.floor(Number(a.stsSp()) + 1e-6)); } catch (e) { return n; }
      }
      return null;
    },

    // 参数不能直接写：param(i) = 基础值 + 装备天赋加成 + _paramPlus[i]
    // 只动增量，用目标减当前求差值，读回来还是游戏算出来的真值
    setActorParam: function (id, idx, value) {
      var G = API.actors();
      var a = G && G.actor(Number(id));
      if (!a) { return null; }
      idx = Number(idx);
      if (!(idx >= 0 && idx <= 7)) { return null; }
      var target = Math.floor(Number(value));
      if (!isFinite(target)) { return null; }

      if (!Array.isArray(a._paramPlus)) { a._paramPlus = [0, 0, 0, 0, 0, 0, 0, 0]; }
      var before = a.param(idx);
      a._paramPlus[idx] = (Number(a._paramPlus[idx]) || 0) + (target - before);

      // 上限被调低时把当前值压回去，别留 hp 比上限还高
      if (idx === 0 && a.hp > a.mhp) { try { a.setHp(a.mhp); } catch (e) {} }
      if (idx === 1 && a.mp > a.mmp) { try { a.setMp(a.mmp); } catch (e) {} }
      return a.param(idx);
    },

    // ---- 角色 · 技能 ----
    // 技能表就是 lkOv0nIyTtu78U9U，4700 条里 4288 条有名字
    skillTable: function () {
      return window.lkOv0nIyTtu78U9U || null;
    },

    // 技能分两拨：learned 是 _skills 里自己学到的，能删；
    // fixed 是 skills() 里除 _skills 之外冒出来的，角色数据 traits 里钉死的
    // （狗逍遥的 御剑术269 / 剑道天赋293 / 瘸腿294 就是），游戏里忘Skill删不掉
    actorSkills: function (id) {
      var G = API.actors();
      var a = G && G.actor(Number(id));
      if (!a) { return null; }
      var own = Array.isArray(a._skills) ? a._skills : [];
      var out = { learned: [], fixed: [] };
      var T = API.skillTable();

      a.skills().forEach(function (s) {
        if (!s) { return; }
        var row = {
          id: s.id, name: s.name, tag: API.skillTag(s),
          effects: API.noteLines(s, 'eff'), info: API.noteLines(s, 'info'),
        };
        if (own.indexOf(s.id) >= 0) { out.learned.push(row); }
        else { out.fixed.push(row); }
      });

      // 刚学会、_realSkills 还没重算的，兜底补进来，不然看着像没加上
      own.forEach(function (sid) {
        if (!sid) { return; }
        var hit = out.learned.some(function (x) { return x.id === sid; });
        if (hit) { return; }
        var s = T && T[sid];
        if (s && s.name) {
          out.learned.push({
            id: sid, name: s.name, tag: API.skillTag(s),
            effects: API.noteLines(s, 'eff'), info: API.noteLines(s, 'info'),
          });
        }
      });

      return out;
    },

    // 技能说明都写在 note 的 <pos=APs text=xxx size=16 ...> 里，
    // 但一行行混着两类东西：一类是"武器限制/伤害属性/命中类型/对象"这种使用条件，
    // 另一类才是真正要看的"效果/伤害/治疗/冷却"。以前不分，按顺序截前 3 条，
    // 结果前 3 条正好全是条件，真正的伤害那行永远被切掉 —— 看着就像"这技能没效果"。
    // 所以分成 eff（正主）和 info（条件），渲染时 eff 在上、info 缩成一行灰小字。
    noteGroup: {
      info: ['武器限制', '伤害属性', '命中类型', '对象'],
    },
    noteLines: function (obj, kind) {
      var out = [];
      String((obj && obj.note) || '').split('\n').forEach(function (l) {
        var m = l.match(/text=([^>]+?)\s+size=/);
        if (!m) { return; }
        var t = m[1].replace(/\\c\[[0-9a-z]+\]/g, '').trim();
        // note 里偶尔有换行写崩的脏数据，text 里又塞了一句 <pos=APs text=...，
        // 只留最后那截真正的文字
        if (t.indexOf('<pos') >= 0) { t = t.split('<pos=APs text=').pop().trim(); }
        if (!t || out.indexOf(t) >= 0) { return; }
        var key = t.indexOf(':') >= 0 ? t.split(':')[0] : '';
        var isInfo = API.noteGroup.info.indexOf(key) >= 0;
        if (kind === 'info' && !isInfo) { return; }
        if (kind === 'eff' && isInfo) { return; }
        out.push(t);
      });
      return out;
    },

    // 品质：技能 note 里的 <quality:N>。
    // 游戏里只用了 2/3/4/5/8 这五档，0 和 1 是没定档的（比如宝宝的核心技能撕咬就是 1），
    // PC 那边也只显示这五档，其余一律不显示徽章
    qualityTable: {
      2: { t: '优秀', c: '#4CC38A' },
      3: { t: '精良', c: '#5C9CE8' },
      4: { t: '史诗', c: '#B086E0' },
      5: { t: '神话', c: '#E08BFF' },
      8: { t: '不朽', c: '#E0B34C' },
    },
    skillQuality: function (s) {
      var m = String((s && s.note) || '').match(/<quality:(\d+)>/i);
      return API.qualityTable[m ? Number(m[1]) : 0] || null;
    },
    // 只要档位数字，0 表示没定档
    skillQualityRaw: function (s) {
      var m = String((s && s.note) || '').match(/<quality:(\d+)>/i);
      return m ? Number(m[1]) : 0;
    },

    // description 第一行固定是"战技(一阶)"这种分类行，从第二行起才是人话。
    // 有 21 个技能压根没写 pos 说明行，全靠这行兜底，不然界面上就是一个光秃秃的名字
    descLine: function (s) {
      return String((s && s.description) || '').split('\n').slice(1).join(' ').trim();
    },

    // stypeId 是技能类型表的索引：1 战技、2 魔法、3 特性，
    // 0 是引擎内置的攻击防御那些，4 是套装/宠物被动那一片，5 是羁绊
    skillTag: function (s) {
      var st = s.stypeId;
      if (st === 1) { return '战技'; }
      if (st === 2) { return '魔法'; }
      if (st === 3) { return '特性'; }
      if (st === 4) { return '被动'; }
      return '其它';
    },

    skillSearch: function (q, limit, skip, quality) {
      var T = API.skillTable();
      if (!T) { return []; }
      var kw = String(q || '').trim();
      // limit 传 0 就是不设上限，面板上要"全部列出来"，名字记不住的场景全靠它
      var numLimit = Number(limit);
      var max = numLimit > 0 ? numLimit : 5000;
      var ban = skip || [];
      var ql = Number(quality) || 0;
      var out = [];
      for (var i = 1; i < T.length && out.length < max; i++) {
        var s = T[i];
        if (!s || !s.name) { continue; }
        // 表里一堆 "-----" 占位行，名字全是横线的跳过
        if (/^[-—－\s]+$/.test(s.name)) { continue; }
        // 跟 PC 的 skill-export 一个口径：只认 1/2/3/4 这四类
        // （0 是引擎内置的攻击防御，5 是羁绊，都不是能单独学的）
        if (s.stypeId !== 1 && s.stypeId !== 2 && s.stypeId !== 3 && s.stypeId !== 4) { continue; }
        // 4 里混着技能树的中间节点，description 第一行写着"天赋"，
        // 那种是树上的格子、不是能直接学的东西，PC 那边也是这么剔的
        if (s.stypeId === 4 && String(s.description || '').split('\n')[0].indexOf('天赋') === 0) { continue; }
        // 作者自己标了"说明测试"的别放出来
        if (String(s.description || '').indexOf('说明测试') >= 0) { continue; }
        // 这个角色已经有了的，搜出来也没意义，直接不显示
        if (ban.indexOf(i) >= 0) { continue; }
        // 选了品质档就只留这档
        if (ql && API.skillQualityRaw(s) !== ql) { continue; }
        if (kw && s.name.indexOf(kw) < 0 && String(i) !== kw) { continue; }
        out.push({
          id: i, name: s.name, tag: API.skillTag(s),
          effects: API.noteLines(s, 'eff'), info: API.noteLines(s, 'info'),
          tip: API.descLine(s),
        });
      }
      return out;
    },

    // 学完必须清掉 _realSkills 缓存。skills() 是先看缓存再重算的，
    // 不清的话里面还躺着老数组，界面上看着像没生效
    learnSkill: function (actorId, skillId) {
      var G = API.actors();
      var a = G && G.actor(Number(actorId));
      if (!a || typeof a.learnSkill !== 'function') { return null; }
      var sid = Number(skillId);
      try { a.learnSkill(sid); } catch (e) { return null; }
      a._realSkills = null;
      var has = false;
      a.skills().forEach(function (s) { if (s && s.id === sid) { has = true; } });
      return has;
    },

    forgetSkill: function (actorId, skillId) {
      var G = API.actors();
      var a = G && G.actor(Number(actorId));
      if (!a || typeof a.forgetSkill !== 'function') { return null; }
      var sid = Number(skillId);
      try { a.forgetSkill(sid); } catch (e) { return null; }
      a._realSkills = null;
      var has = false;
      a.skills().forEach(function (s) { if (s && s.id === sid) { has = true; } });
      return !has;
    },

    // ---- 角色 · 装备 ----
    // 13 个槽，equipSlots() 就是 [1..13]，每个槽只认同一个 etypeId 的装备。
    // 槽里存的是 {_dataClass, _itemId}，_itemId 是基础数据 id，不是背包实例 id
    actorEquips: function (id) {
      var G = API.actors();
      var a = G && G.actor(Number(id));
      if (!a) { return null; }
      var slots = a.equipSlots();
      var cur = a.equips();
      var out = [];
      for (var i = 0; i < slots.length; i++) {
        var e = cur[i];
        out.push({
          slot: i,
          etype: slots[i],
          name: (e && e.name) ? e.name : ''
        });
      }
      return out;
    },

    // 装备详情。装备槽里那件就是一条独立数据（发放时新加的 id），
    // 改数值只动它自己，baseItemId 指的那个母版一点不碰
    equipDetail: function (actorId, slot) {
      var G = API.actors();
      var a = G && G.actor(Number(actorId));
      if (!a) { return null; }
      var etype = a.equipSlots()[Number(slot)];
      var e = a.equips()[Number(slot)];
      if (!e) { return { empty: true, etype: etype }; }

      var note = String(e.note || '');
      var qm = note.match(/<quality:(\d+)>/);
      return {
        empty: false,
        etype: etype,
        id: e.id,
        name: e.name,
        params: (e.params || []).slice(0, 8),
        slots: Number(e.upgradeSlots) || 0,
        desc: String(e.description || ''),
        effects: API.noteLines(e),
        quality: qm ? Number(qm[1]) : 0
      };
    },

    // 改装备自带的 8 项属性。装备加成是 _applyEquipProperty 里重算的，
    // 写完得喊它一声，不然角色面板上还是老数字
    setEquipParam: function (actorId, slot, idx, value) {
      var G = API.actors();
      var a = G && G.actor(Number(actorId));
      if (!a) { return null; }
      var e = a.equips()[Number(slot)];
      if (!e) { return null; }
      idx = Number(idx);
      if (!(idx >= 0 && idx <= 7)) { return null; }
      var v = Math.floor(Number(value));
      if (!isFinite(v)) { return null; }

      if (!Array.isArray(e.params)) { e.params = [0, 0, 0, 0, 0, 0, 0, 0]; }
      e.params[idx] = v;

      try { if (typeof a._applyEquipProperty === 'function') { a._applyEquipProperty(); } } catch (err) {}
      return e.params[idx];
    },

    // 改强化槽数。originalUpgradeSlots 是母版给的原始上限，跟着差值走，
    // 跟 PC 端 equip.set 里的算法一样
    setEquipSlots: function (actorId, slot, n) {
      var G = API.actors();
      var a = G && G.actor(Number(actorId));
      if (!a) { return null; }
      var e = a.equips()[Number(slot)];
      if (!e) { return null; }
      var want = Math.floor(Number(n));
      if (!isFinite(want) || want < 0) { return null; }

      var cur = Number(e.upgradeSlots) || 0;
      e.upgradeSlots = want;
      var orig = Number(e.originalUpgradeSlots);
      if (!isFinite(orig)) { orig = cur; }
      e.originalUpgradeSlots = Math.max(0, orig + (want - cur));
      return e.upgradeSlots;
    },

    // 系统对象。这个实例藏在闭包里，外面直接取不到，
    // 只能靠 hookGameSystem() 在游戏创建它的时候把 this 记下来
    gs: function () {
      return window.__zs2fGs || null;
    },

    fame: function () {
      var V = API.vars();
      if (!V || typeof V.value !== 'function') { return null; }
      var n = Number(V.value(98));
      return isFinite(n) ? Math.floor(n) : null;
    },

    setFame: function (v) {
      var V = API.vars();
      if (!V || typeof V.setValue !== 'function') { return null; }
      V.setValue(98, Math.max(0, Math.floor(Number(v) || 0)));
      return API.fame();
    },

    // 招募点是变量 99，跟名望不是一回事。没进过招募界面时它是 null，按 0 算
    recruit: function () {
      var V = API.vars();
      if (!V || typeof V.value !== 'function') { return null; }
      var n = Number(V.value(99));
      return isFinite(n) ? Math.floor(n) : null;
    },

    setRecruit: function (v) {
      var V = API.vars();
      if (!V || typeof V.setValue !== 'function') { return null; }
      V.setValue(99, Math.max(0, Math.floor(Number(v) || 0)));
      return API.recruit();
    },

    // 全队回满。宝宝不在这条里——它们的 mhp 恒为 1，recoverAll 对它们没意义
    recoverParty: function () {
      var p = API.party();
      if (!p || typeof p.members !== 'function') { return null; }
      var n = 0;
      p.members().forEach(function (a) {
        if (a && typeof a.recoverAll === 'function') { a.recoverAll(); n++; }
      });
      return n;
    },

    // 清冷却：三个招募私有计时 + 那串 _EventTime 归零
    // 只动这几个，_addActorPT / _addActorPT2 / _addActorJG 是招募名单，碰了会掉数据
    clearCd: function () {
      var gs = API.gs();
      if (!gs) { return null; }
      gs._PTadd = 0;
      gs._PTadd2 = 0;
      gs._JGadd = 0;
      var list = gs._EventTime || [];
      list.forEach(function (it) { if (it) { it[1] = 0; } });
      return list.length;
    },

    // 冷却表，给面板上显示用
    cdList: function () {
      var gs = API.gs();
      if (!gs) { return null; }
      var list = gs._EventTime || [];
      var out = [];
      list.forEach(function (it) {
        if (it && it[1] > 0) { out.push({ name: it[0], frames: it[1] }); }
      });
      return out;
    },

    // 恐惧：副本列表在 HY.Intance，值靠 IntanceFear 读、addFear 写，30 封顶
    fears: function () {
      var H = window.HY;
      if (!H || !H.Intance || typeof H.IntanceFear !== 'function') { return null; }
      return H.Intance.map(function (it) {
        var n = (it && it[0]) || '';
        var v = Number(H.IntanceFear(n));
        return { name: n, value: isFinite(v) ? v : -1 };
      });
    },

    setFear: function (name, v) {
      var H = window.HY;
      if (!H || typeof H.IntanceFear !== 'function' || typeof H.addFear !== 'function') { return null; }
      var target = Math.max(0, Math.min(30, Math.floor(Number(v) || 0)));
      var before = Number(H.IntanceFear(name));
      if (!isFinite(before) || before < 0) { return null; }
      var diff = target - before;
      if (diff !== 0) { H.addFear(name, diff); }
      return Number(H.IntanceFear(name));
    },

    // ---- 倍率 ----
    rate: function () {
      return { on: RATE.on, exp: RATE.exp, gold: RATE.gold, drop: RATE.drop };
    },

    setRate: function (v) {
      installHooks();
      if (v && v.on !== undefined) { RATE.on = !!v.on; }
      ['exp', 'gold', 'drop'].forEach(function (k) {
        if (v && v[k] !== undefined) {
          var n = Number(v[k]);
          if (isFinite(n) && n > 0) { RATE[k] = k === 'drop' ? Math.min(10, n) : n; }
        }
      });
      return API.rate();
    },

    // ---- 开关 ----
    cheats: function () { return CH; },

    setCheat: function (key, on) {
      if (!(key in CH)) { return null; }
      installHooks();
      CH[key] = !!on;
      // 抽卡保底靠一个扫窗口的定时器干活，关掉顺手撤掉，别留个东西在后台空转
      if (key === 'gachaFaithful') {
        if (CH[key]) { startGacha(); } else { stopGacha(); }
      }
      return CH[key];
    },

    // ---- 游戏速度 ----
    speed: function () { return SPEED_RATE; },

    setSpeed: function (n) {
      installHooks();
      var v = Math.floor(Number(n) || 1);
      SPEED_RATE = Math.max(1, Math.min(8, v));
      window.__zs2sRate = SPEED_RATE;
      return SPEED_RATE;
    },

    // ---- 免广告 ----
    // 把 TK.showTatuAd 换成：不发广告，直接走发奖；关掉时还原
    adBlock: function (on) {
      var T = window.TK;
      if (!T || typeof T.showTatuAd !== 'function') { return null; }
      if (!window.__zs2fOrigAd) { window.__zs2fOrigAd = T.showTatuAd; }

      if (on) {
        T.showTatuAd = function (adId, rewardEventId) {
          try { window.$.toaster({ message: '领取奖励成功！' }); } catch (e) {}
          var gt = window['lpmtzλknrTVUQpQq'];
          if (gt && typeof gt.reserveCommonEvent === 'function' &&
              typeof rewardEventId === 'number' && rewardEventId > 0) {
            gt.reserveCommonEvent(rewardEventId);
          }
          return true;
        };
      } else {
        T.showTatuAd = window.__zs2fOrigAd;
      }
      CH.adBlock = !!on;
      return CH.adBlock;
    },

    // ---- 背包物品 ----
    // 数量别直接写 _items：那里存的是一串带小数位的编码，整数部分才是个数，
    // 小数是物品实例的流水编号，硬写会把实例信息冲掉。跟 PC 一样走 numItems/gainItem。
    items: function () {
      var p = API.party();
      if (!p || typeof p.items !== 'function') { return null; }
      var list;
      try { list = p.items() || []; } catch (e) { return null; }
      return list.map(function (it) {
        var n = 0;
        try { n = p.numItems(it); } catch (e) {}
        var qm = String(it.note || '').match(/<quality:\s*(\d+)>/i);
        return {
          id: it.id,
          name: it.name || ('#' + it.id),
          count: n,
          quality: qm ? parseInt(qm[1], 10) : 0
        };
      });
    },

    setItemCount: function (id, target) {
      var p = API.party();
      if (!p || typeof p.items !== 'function') { return null; }
      var it = null;
      var list = p.items() || [];
      for (var i = 0; i < list.length; i++) {
        if (list[i].id === Number(id)) { it = list[i]; break; }
      }
      if (!it) { return null; }
      var before = p.numItems(it);
      var want = Math.max(0, Math.floor(Number(target) || 0));
      p.gainItem(it, want - before);
      return p.numItems(it);
    },

    // ---- 整张物品表（不只是背包里那几件）----
    // 表名是把游戏脚本拖下来看出来的：Yanfly 的 items() 里写死了这个变量
    itemCatalog: function () {
      var t = window.Vhp6EgPIHAgNJGAf;
      if (!t) { return null; }
      var p = API.party();
      var out = [];
      for (var i = 1; i < t.length; i++) {
        var it = t[i];
        if (!it || !it.name) { continue; }
        var n = 0;
        if (p) { try { n = p.numItems(it); } catch (e) {} }
        out.push({ id: i, name: it.name, count: n });
      }
      return out;
    },

    // 直接往背包里发，想发多少发多少
    giveItem: function (id, n) {
      var t = window.Vhp6EgPIHAgNJGAf;
      var it = t && t[Number(id)];
      var p = API.party();
      if (!it || !p) { return null; }
      var k = Math.floor(Number(n) || 0);
      if (k <= 0) { return p.numItems(it); }
      p.gainItem(it, k);
      return p.numItems(it);
    },

    // ---- 装备表：武器和护甲两张，id 段重叠，必须带 kind 分清 ----
    equipCatalog: function () {
      var w = window.battlevqcEJcJjId;
      var a = window.battlen5dUBfoCFF;
      var out = [];
      var i;
      if (w) { for (i = 1; i < w.length; i++) { if (w[i] && w[i].name) { out.push({ kind: 'w', id: i, name: w[i].name }); } } }
      if (a) { for (i = 1; i < a.length; i++) { if (a[i] && a[i].name) { out.push({ kind: 'a', id: i, name: a[i].name }); } } }
      return out;
    },

    // 走游戏自己的生成接口：每件都是独立实例，带自己的 id 和随机数值
    giveEquip: function (kind, id, n) {
      var db = (kind === 'a') ? window.battlen5dUBfoCFF : window.battlevqcEJcJjId;
      var base = db && db[Number(id)];
      var p = API.party();
      if (!base || !p) { return null; }
      var k = Math.max(1, Math.min(99, Math.floor(Number(n) || 1)));
      p.gainIndependentItem(base, k);
      return k;
    },

    // ---- 战斗：从战斗精灵表里拿敌人实例 ----
    battleEnemies: function () {
      var sp = window.__zs2fBattleSpriteset;
      if (!sp || !sp._enemySprites) { return null; }
      var out = [];
      sp._enemySprites.forEach(function (s) {
        if (s && s._battler) { out.push(s._battler); }
      });
      return out.length ? out : null;
    },

    // 宝宝压血：只压能抓的
    weakenBabies: function () {
      var ms = API.battleEnemies();
      if (!ms) { return null; }
      var n = 0;
      ms.forEach(function (m) {
        if (!m || m._canCatch !== true) { return; }
        if (typeof m.setHp !== 'function' || m.hp <= 1) { return; }
        m.setHp(1);
        n++;
      });
      return n;
    },

    // 全体压血：活着的全压
    weakenAll: function () {
      var ms = API.battleEnemies();
      if (!ms) { return null; }
      var n = 0;
      ms.forEach(function (m) {
        if (!m || m.hp <= 0) { return; }
        if (typeof m.setHp !== 'function' || m.hp <= 1) { return; }
        m.setHp(1);
        n++;
      });
      return n;
    },

    // ---- 宝宝 ----
    // 宝宝不在 party._actors 里，是 party._baobaos 单独记一串实例 id。
    // 实例自己的 _name 带 \i[2762] 这种图标码，模板得走 a.actor() 拿（classId 101、note 里带 BBBD）
    bbCleanName: function (a) {
      var n = String((a && a._name) || '');
      if (!n && a && typeof a.actor === 'function') { n = String((a.actor() || {}).name || ''); }
      return n.replace(/\\i\[\d+\]/g, '').trim();
    },

    // <BBBD:序列号:档数:权重...>，档数越高越稀罕，权重均值算体质，跟 PC 一个算法
    bbBbd: function (note) {
      var m = String(note || '').match(/<BBBD:([^>]*)>/i);
      if (!m) { return { tiers: 0, score: 0, text: '' }; }
      var parts = m[1].split(':').map(function (x) { return parseInt(x.trim(), 10) || 0; });
      var tiers = parts.length > 1 ? parts[1] : 0;
      var w = parts.slice(2);
      var sum = 0;
      w.forEach(function (k) { sum += k; });
      var avg = w.length ? sum / w.length : 0;
      return { tiers: tiers, score: tiers * 100 + Math.round(avg), text: m[1] };
    },

    bbList: function () {
      var P = API.party();
      var G = API.actors();
      if (!P || !G) { return []; }
      var out = [];
      (P._baobaos || []).forEach(function (id) {
        var a = G._data[id];
        if (!a) { return; }
        var tpl = (typeof a.actor === 'function') ? (a.actor() || {}) : {};
        var bbd = API.bbBbd(tpl.note);
        out.push({
          actorId: id,
          tplId: Number(a.baseid) || 0,
          name: API.bbCleanName(a),
          gold: !!a.isFlash,
          mut: (Number(a._battlerHue) || 0) !== 0,
          level: a._level || 1,
          tiers: bbd.tiers,
          score: bbd.score,
          learn: Math.floor(Number(a.BBLeranCount) || 0),
          skillCount: (a._skills || []).length,
        });
      });
      // 档数高的排前面
      out.sort(function (x, y) { return y.score - x.score || x.actorId - y.actorId; });
      return out;
    },

    // 宝宝技能对象也走 noteLines，跟人物技能一个解析，效果行/条件行分开
    bbSkillInfo: function (sid) {
      var T = API.skillTable();
      var s = T && T[sid];
      if (!s) { return { id: sid, name: '?', effects: [], info: [] }; }
      return {
        id: sid,
        name: s.name,
        quality: API.skillQuality(s),
        effects: API.noteLines(s, 'eff'),
        info: API.noteLines(s, 'info'),
        tip: API.descLine(s),
      };
    },

    bbDetail: function (id) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a) { return null; }
      var tpl = (typeof a.actor === 'function') ? (a.actor() || {}) : {};
      var bbd = API.bbBbd(tpl.note);
      var params = [];
      for (var p = 0; p < 8; p++) { params.push(typeof a.param === 'function' ? a.param(p) : 0); }
      var core = (a._bbSkill || []).map(API.bbSkillInfo);
      var skills = (a._skills || []).map(API.bbSkillInfo);
      return {
        actorId: a._actorId || Number(id),
        tplId: Number(a.baseid) || 0,
        name: API.bbCleanName(a),
        gold: !!a.isFlash,
        mut: (Number(a._battlerHue) || 0) !== 0,
        level: a._level || 1,
        learn: Math.floor(Number(a.BBLeranCount) || 0),
        learnRaw: Number(a.BBLeranCount) || 0,
        bbd: bbd,
        params: params,
        core: core,
        skills: skills,
      };
    },

    // 宠物被动池：PC 那边就是这么筛的 —— description 里写"宠物被动"的才算
    bbSkillPool: function (q, limit, skip, quality) {
      var T = API.skillTable();
      if (!T) { return []; }
      var kw = String(q || '').trim();
      var numLimit = Number(limit);
      var max = numLimit > 0 ? numLimit : 5000;
      var ban = skip || [];
      var ql = Number(quality) || 0;
      var out = [];
      for (var i = 1; i < T.length && out.length < max; i++) {
        var s = T[i];
        if (!s || !s.name) { continue; }
        if (String(s.description || '').indexOf('宠物被动') < 0) { continue; }
        if (ban.indexOf(i) >= 0) { continue; }
        if (ql && API.skillQualityRaw(s) !== ql) { continue; }
        if (kw && s.name.indexOf(kw) < 0 && String(i) !== kw) { continue; }
        out.push(API.bbSkillInfo(i));
      }
      return out;
    },

    // 加技能得 _skills 和 _realSkills 一起写，只写 _skills 战斗里放不出来（PC 踩过这个坑）
    bbLearn: function (id, sid) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a) { return null; }
      var n = Number(sid);
      if (!Array.isArray(a._skills)) { a._skills = []; }
      if (a._skills.indexOf(n) >= 0) { return false; }
      var s = API.skillTable()[n];
      if (!s) { return false; }
      a._skills.push(n);
      if (!Array.isArray(a._realSkills)) { a._realSkills = []; }
      var dup = false;
      a._realSkills.forEach(function (r) { if (r && r.id === n) { dup = true; } });
      if (!dup) { a._realSkills.push(s); }
      // 已学记录也补上，不然游戏里再吃一本同一个要诀照样收你一点技能点
      if (!a._BBLearn || typeof a._BBLearn !== 'object') { a._BBLearn = []; }
      a._BBLearn[n] = true;
      API.bbSyncPassive(a);
      return true;
    },

    // 游戏只在"吃魔兽要诀"那条路里给这两个标记赋值，而且是学的那一刻一次性写死，
    // 之后从来不回头补。工具直接塞 _skills 就绕过了那段，表现就是：卓尔不群挂着，
    // 宝宝照样按 _isMainSkill 放基础技能。所以学完/忘完都拿全量 _skills 重扫一遍。
    // 顺带 _applySkillProperty，硬甲术那类加属性的被动靠它才算得进去
    bbSyncPassive: function (a) {
      var tab = API.skillTable();
      var hx = null, jc = null;
      (a._skills || []).forEach(function (id) {
        var meta = (tab[id] && tab[id].meta) || {};
        if (meta.OnlyHX) { hx = true; }
        if (meta.OnlyJC) { jc = true; }
      });
      // 没有就别写 null，保持 undefined，别平白给每只宝宝多塞两个字段
      if (hx) { a._OnlyHX = true; } else if (a._OnlyHX) { a._OnlyHX = null; }
      if (jc) { a._OnlyJC = true; } else if (a._OnlyJC) { a._OnlyJC = null; }
      if (typeof a._applySkillProperty === 'function') {
        try { a._applySkillProperty(); } catch (e) {}
      }
    },

    bbForget: function (id, sid) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a) { return null; }
      var n = Number(sid);
      var j = (a._skills || []).indexOf(n);
      if (j < 0) { return false; }
      a._skills.splice(j, 1);
      for (var i = (a._realSkills || []).length - 1; i >= 0; i--) {
        if (a._realSkills[i] && a._realSkills[i].id === n) { a._realSkills.splice(i, 1); }
      }
      // 卸了被动得把标记收回来，不然宝宝还照老规矩出招
      API.bbSyncPassive(a);
      return true;
    },

    // 技能点存值 = 点数 × 1.0012，19 是天花板，填 20 游戏会把被动清空、点数读回 0
    bbSetPoint: function (id, n) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a) { return null; }
      var v = Math.floor(Number(n));
      if (!(v >= 0)) { return null; }
      if (v > 19) { v = 19; }
      a.BBLeranCount = v * 1.0012;
      return v;
    },

    // 成长值就是实例上的 _BBLevelUp，8 个位置。0/1 是血蓝，宝宝那两项恒为 0 也不参与，
    // 真正吃它的是 2~7：2 物攻 / 3 物防 / 4 魔攻 / 5 魔防 / 6 治疗效率 / 7 速度。
    // 注意 6、7 跟 param 是交叉的 —— 游戏把 6 号成长喂给治疗、7 号喂给速度，
    // 所以这边标签也得跟着成长走，不能照 param 的顺序摆。
    bbGrowth: function (id) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a || !a._BBLevelUp) { return null; }
      return a._BBLevelUp.slice(0, 8);
    },

    setBbGrowth: function (id, idx, v) {
      var G = API.actors();
      var a = G && G._data[Number(id)];
      if (!a || !a._BBLevelUp) { return null; }
      var i = Number(idx);
      var n = Number(v);
      if (!(i >= 0 && i < a._BBLevelUp.length)) { return null; }
      if (!isFinite(n) || n < 0) { return null; }
      // 两位小数够了，再细就是浮点噪声
      a._BBLevelUp[i] = Math.round(n * 100) / 100;
      return a._BBLevelUp[i];
    },

    /* ---- 地图 ----
     * $dataMap 在这个游戏里没挂到全局（混淆后扫不到），但每个 Game_Event 实例上有
     * event()，返回的就是 events[id] 那份定义（id/name/pages/x/y），所以不用去找 dataMap
     */

    gameMapRef: function () { return window.fOQwUaACF7sRyC00 || null; },
    playerRef: function () { return window.QtUvLUzWe8VPJnmN || null; },

    // 当前场景类名。这个游戏的类名没被混淆，Scene_Map / Scene_Menu / Scene_Battle 都是原样
    sceneName: function () {
      var SM = window.dataH3StQftI1iBc;
      if (!SM || !SM._scene || !SM._scene.constructor) { return ''; }
      return SM._scene.constructor.name || '';
    },

    // 事件名大多是 EV001 这种占位，作者习惯在正文里用 <名字> 打标签，
    // 跟 PC 的 TagName 一个规则：正文里第一个标签优先
    eventTagName: function (name, pages) {
      var rx = /<([^<>]{1,40})>/;
      var ps = pages || [];
      for (var i = 0; i < ps.length; i++) {
        var list = (ps[i] && ps[i].list) || [];
        for (var j = 0; j < list.length; j++) {
          var c = list[j];
          if (!c || c.code !== 401) { continue; }
          var m = rx.exec(String((c.parameters && c.parameters[0]) || ''));
          if (m) { return m[1].trim(); }
        }
      }
      return name;
    },

    mapInfo: function () {
      var G = API.gameMapRef(), P = API.playerRef();
      if (!G || !P || typeof G.mapId !== 'function') { return null; }
      var out = [];
      (G._events || []).forEach(function (e) {
        if (!e || e._erased) { return; }
        var def = null;
        try { def = e.event ? e.event() : null; } catch (x) {}
        if (!def) { return; }
        var idx = e._pageIndex;
        if (idx < 0) { return; }               // 隐藏页，玩家看不见
        var pg = (def.pages && def.pages[idx]) ? def.pages[idx] : null;
        var im = (pg && pg.image) || {};
        var chara = im.characterName || '';
        var tile = im.tileId || 0;
        if (!chara && !tile) { return; }       // 纯逻辑触发点，没立绘也没图块
        out.push({
          id: e._eventId,
          raw: def.name || '',
          name: API.eventTagName(def.name || '', def.pages),
          x: e._x, y: e._y,
          chara: chara,
          trigger: pg ? pg.trigger : -1,
        });
      });
      out.sort(function (a, b) { return a.id - b.id; });
      return {
        mapId: G.mapId(),
        mapName: (typeof G.displayName === 'function' ? G.displayName() : ''),
        px: P.x, py: P.y,
        events: out,
      };
    },

    // 跳转：PC 也是这套 —— 先试着落到旁边一格空格，四周都不行就直接落原坐标。
    // reserveTransfer 只是预约，下一帧才真的切图，所以跳完立刻读坐标还是旧的
    mapGoto: function (mapId, x, y) {
      var G = API.gameMapRef(), P = API.playerRef();
      if (!G || !P) { return { err: '先回到游戏地图里' }; }
      // 跟 PC 一样拦一下：在菜单/对话/战斗里预约转移，落地后的场景是错的
      var sc = API.sceneName();
      if (sc && sc !== 'Scene_Map') { return { err: '当前在 ' + sc + '，把菜单关掉回到地图再跳' }; }
      var mid = Number(mapId), tx = Number(x), ty = Number(y);
      if (!(mid > 0)) { return { err: '地图编号要正整数' }; }
      if (!(tx >= 0) || !(ty >= 0)) { return { err: 'X / Y 要 0 或正整数' }; }
      var landX = tx, landY = ty, face = 2;
      var dirs = [[0, 1, 8], [1, 0, 4], [0, -1, 2], [-1, 0, 6]];
      for (var i = 0; i < dirs.length; i++) {
        var nx = tx + dirs[i][0], ny = ty + dirs[i][1];
        var pass = false, occ = 1;
        try { pass = G.isPassable(nx, ny, 2); occ = G.eventsXy(nx, ny).length; } catch (e) {}
        if (pass && !occ) { landX = nx; landY = ny; face = dirs[i][2]; break; }
      }
      try { P.reserveTransfer(mid, landX, landY, face, 0); }
      catch (e) { return { err: '跳不过去：' + e.message }; }
      return { landX: landX, landY: landY, face: face };
    },

    eventDetail: function (id) {
      var G = API.gameMapRef();
      if (!G) { return null; }
      var e = null;
      (G._events || []).forEach(function (t) {
        if (t && t._eventId === Number(id)) { e = t; }
      });
      if (!e) { return null; }
      var def = null;
      try { def = e.event ? e.event() : null; } catch (x) {}
      if (!def) { return null; }
      return {
        id: Number(id),
        name: API.eventTagName(def.name || '', def.pages),
        raw: def.name || '',
        x: e._x, y: e._y,
        pages: (def.pages || []).map(function (pg) {
          return {
            trigger: pg.trigger,
            cond: pg.conditions || {},
            list: (pg.list || []).map(function (c) {
              return { code: c.code, indent: c.indent || 0, params: c.parameters || [] };
            }),
          };
        }),
      };
    },

    // MV 的指令码对照表，PC 那边 EventCommand.cs 也就是这二十来条，
    // 没覆盖的照样写"指令 N（未翻译）"，遇到再补
    triggerName: ['按确认键', '踩上去', '被事件碰', '自动执行', '并行处理'],

    condText: function (c) {
      if (!c) { return '无'; }
      var p = [];
      if (c.switch1Valid) { p.push('开关 ' + c.switch1Id + ' = ON'); }
      if (c.switch2Valid) { p.push('开关 ' + c.switch2Id + ' = ON'); }
      if (c.variableValid) { p.push('变量 ' + c.variableId + ' ≥ ' + c.variableValue); }
      if (c.selfSwitchValid) { p.push('独立开关 ' + (c.selfSwitchCh || '')); }
      if (c.itemValid) { p.push('持有物品 ' + c.itemId); }
      if (c.actorValid) { p.push('角色 ' + c.actorId + ' 在队伍'); }
      return p.length ? p.join(' 且 ') : '无';
    },

    cmdLine: function (code, prm, indent) {
      var S = function (i) {
        return (prm && prm.length > i) ? String(prm[i] == null ? '' : prm[i]) : '';
      };
      var N = function (i) {
        return (prm && prm.length > i) ? (Number(prm[i]) || 0) : 0;
      };
      var dim = function (t) { return { t: t, k: 'dim', ind: indent }; };
      var plain = function (t) { return { t: t, k: 'plain', ind: indent }; };
      var script = function (t) { return { t: t, k: 'script', ind: indent }; };
      var onoff = function (n) { return n === 0 ? 'ON' : 'OFF'; };

      switch (code) {
        case 0: return dim('（空）');
        case 101: return dim('显示文字');
        case 401: return plain('“' + S(0) + '”');
        case 102: {
          var opts = [];
          if (prm && prm.length && Array.isArray(prm[0])) { prm[0].forEach(function (o) { opts.push(String(o)); }); }
          return dim('显示选项：' + opts.join(' / '));
        }
        case 402: return dim('分支 [' + S(1) + ']');
        case 403: case 404: return dim('分支结束');
        case 111: {
          var ty = N(0);
          if (ty === 0) { return plain('if  开关 ' + N(1) + ' = ' + onoff(N(2))); }
          if (ty === 1) {
            var cmps = ['≥', '≤', '=', '≠', '>', '<'];
            var ci = N(2);
            var cmp = (ci >= 0 && ci < cmps.length) ? cmps[ci] : '?';
            var right = N(4) === 1 ? ('变量 ' + N(3)) : String(N(3));
            return plain('if  变量 ' + N(1) + ' ' + cmp + ' ' + right);
          }
          if (ty === 2) { return plain('if  独立开关 ' + S(1)); }
          if (ty === 4) { return plain('if  角色 ' + N(1) + ' 在队伍'); }
          if (ty === 6) { return plain('if  金钱 ≥ ' + N(1)); }
          if (ty === 12) { return script('if  脚本  ' + S(1)); }
          return dim('if  条件（type ' + ty + '，未翻译）');
        }
        case 411: return dim('否则');
        case 412: return dim('结束分支');
        case 355: return script('脚本  ' + S(0));
        case 221: return dim('（设置开关的占位）');
        case 222: return plain('设置开关 ' + N(1) + ' = ' + onoff(N(0)));
        case 121: return plain('开关 ' + N(0) + ' → ' + onoff(N(2)));
        case 122: {
          var ops = ['设为', '+=', '-=', '*=', '/=', '%='];
          var oi = N(2);
          return plain('变量 ' + N(0) + ' ' + (ops[oi] || '=') + ' ' + N(3));
        }
        case 230: return plain('恢复全部' + (N(0) === 1 ? ('（角色 ' + N(1) + '）') : '（全体）'));
        case 314: return plain('恢复 HP' + (N(0) === 1 ? ('（角色 ' + N(1) + '）') : '（全体）'));
        case 249: return plain('队列成员 ' + N(1) + (N(0) === 0 ? ' 入队' : ' 离队'));
        case 117: return plain('公共事件 #' + N(0));
        case 356: return script('插件命令  ' + S(0));
        case 201: return plain('转移 → 地图 ' + N(1) + ' (' + N(2) + ',' + N(3) + ')');
        case 108: return dim('等待 ' + N(0) + ' 帧');
        default: return dim('指令 ' + code + '（未翻译）');
      }
    }
  };

  // 名望等级不是存在存档里的，是拿这串阈值现算的，跟 PC 端那张表一致
  var FAME_CAPS = [500, 1500, 3000, 5000, 7500, 12000, 15000, 20000, 30000];

  function fameInfo(v) {
    var i;
    for (i = 0; i < FAME_CAPS.length; i++) {
      if (v < FAME_CAPS[i]) {
        return { lv: i + 1, floor: i === 0 ? 0 : FAME_CAPS[i - 1], cap: FAME_CAPS[i], max: false };
      }
    }
    return { lv: FAME_CAPS.length, floor: FAME_CAPS[FAME_CAPS.length - 1], cap: FAME_CAPS[FAME_CAPS.length - 1], max: true };
  }

  /* ===================== 样式 ===================== */

  var CSS = [
    // 悬浮球
    '#zs2f-ball{',
      'position:fixed;top:14px;width:56px;height:56px;border-radius:50%;',
      'background:',
        'radial-gradient(circle at 50% 120%,rgba(245,197,66,.18),rgba(245,197,66,0) 62%),',
        'radial-gradient(circle at 34% 26%,#2b2b3a 0%,#16161f 52%,#0a0a10 100%);',
      'border:1px solid rgba(245,197,66,.42);',
      'box-shadow:0 0 0 1px rgba(245,197,66,.07),0 0 18px rgba(245,197,66,.10),',
        '0 8px 22px rgba(0,0,0,.62),inset 0 1px 0 rgba(255,255,255,.07);',
      'z-index:999999;display:flex;align-items:center;justify-content:center;',
      'cursor:pointer;touch-action:none;user-select:none;-webkit-user-select:none;',
      '-webkit-tap-highlight-color:transparent;',
      'transition:left .24s cubic-bezier(.2,.85,.25,1),transform .14s ease;}',
    '#zs2f-ball::before{content:"";position:absolute;inset:4px;border-radius:50%;',
      'border:1px solid rgba(255,255,255,.045);pointer-events:none;}',
    '#zs2f-ball::after{content:"";position:absolute;left:18%;top:13%;width:30%;height:18%;',
      'border-radius:50%;background:linear-gradient(180deg,rgba(255,255,255,.22),rgba(255,255,255,0));',
      'filter:blur(1.5px);pointer-events:none;}',
    '#zs2f-ball.zs2f-down{transform:scale(.9);}',
    '#zs2f-ball.zs2f-tucked{opacity:.72;}',
    '#zs2f-ball.zs2f-hide{opacity:0;pointer-events:none;transform:scale(.86);}',
    '#zs2f-ball svg{position:relative;z-index:1;filter:drop-shadow(0 1px 2px rgba(0,0,0,.65));}',

    // 抽屉：贴左边一整条，右边故意留白，游戏画面还能看能点
    '#zs2f-drawer{',
      'position:fixed;left:0;top:0;bottom:0;width:min(470px,82vw);',
      'background:linear-gradient(180deg,rgba(26,26,38,.97),rgba(16,16,24,.98));',
      'border-right:1px solid rgba(58,58,80,.9);border-radius:0 20px 20px 0;',
      'box-shadow:18px 0 46px rgba(0,0,0,.55),inset 0 1px 0 rgba(255,255,255,.05);',
      'z-index:999998;overflow:hidden;',
      'transform:translateX(-104%);opacity:0;pointer-events:none;',
      'transition:transform .28s cubic-bezier(.2,.85,.25,1),opacity .22s ease;',
      '-webkit-backdrop-filter:blur(16px);backdrop-filter:blur(16px);',
      'display:flex;color:#E8E8F2;',
      'font-family:-apple-system,"PingFang SC","Microsoft YaHei",sans-serif;}',
    '#zs2f-drawer.on{transform:translateX(0);opacity:1;pointer-events:auto;}',

    // 关面板的叉，挂抽屉右上角，不跟着内容滚
    '#zs2f-x{position:absolute;top:10px;right:10px;width:32px;height:32px;z-index:3;',
      'display:flex;align-items:center;justify-content:center;',
      'border-radius:10px;border:1px solid rgba(245,197,66,.34);',
      'background:rgba(245,197,66,.10);color:#F5C542;',
      'box-shadow:0 4px 14px rgba(0,0,0,.42),inset 0 1px 0 rgba(255,255,255,.06);',
      'cursor:pointer;-webkit-tap-highlight-color:transparent;',
      'transition:background .12s,transform .12s;}',
    '#zs2f-x svg{width:13px;height:13px;}',
    '#zs2f-x:active{background:rgba(245,197,66,.22);transform:scale(.94);}',

    '#zs2f-nav{width:86px;flex:0 0 86px;display:flex;flex-direction:column;',
      'padding:10px 0;gap:1px;background:rgba(255,255,255,.014);',
      'border-right:1px solid rgba(58,58,80,.7);}',
    '#zs2f-nav .m{height:44px;display:flex;align-items:center;gap:7px;padding:0 11px;',
      'font-size:12px;color:#8C8CA6;cursor:pointer;position:relative;',
      '-webkit-tap-highlight-color:transparent;transition:color .15s,background .15s;}',
    '#zs2f-nav .m.on{color:#F5C542;background:rgba(245,197,66,.07);}',
    '#zs2f-nav .m.on::before{content:"";position:absolute;left:0;top:9px;bottom:9px;width:3px;',
      'border-radius:2px;background:linear-gradient(180deg,#FFE58A,#D9A62E);}',
    '#zs2f-nav .m .dot{width:6px;height:6px;border-radius:2px;background:currentColor;',
      'opacity:.6;flex:0 0 6px;}',

    '#zs2f-body{flex:1;min-width:0;padding:46px 13px 20px;overflow-y:auto;overflow-x:hidden;',
      '-webkit-overflow-scrolling:touch;scrollbar-width:thin;scrollbar-color:rgba(245,197,66,.18) transparent;}',
    '#zs2f-body::-webkit-scrollbar{width:4px;}',
    '#zs2f-body::-webkit-scrollbar-track{background:transparent;}',
    '#zs2f-body::-webkit-scrollbar-thumb{background:rgba(245,197,66,.2);border-radius:2px;}',
    '#zs2f-body::-webkit-scrollbar-thumb:hover{background:rgba(245,197,66,.36);}',
    '#zs2f-title{font-size:15px;font-weight:600;letter-spacing:.3px;',
      'color:#EDEDF7;margin-bottom:14px;}',

    // 卡片：一块功能一张卡，卡里只放控件，小标题全撤了
    '.zs2f-group{background:linear-gradient(180deg,rgba(255,255,255,.038),rgba(255,255,255,.016));',
      'border:1px solid rgba(255,255,255,.062);border-radius:13px;',
      'padding:12px 13px;margin-bottom:10px;}',
    '.zs2f-sec{font-size:12px;color:#8C8CA6;letter-spacing:.2px;margin:0 0 9px;}',

    // 金币/名望：上排标签+数，下排输入框和按钮，两段的左边缘永远对齐
    '.zs2f-row{display:flex;flex-direction:column;gap:6px;margin-bottom:12px;}',
    '.zs2f-row:last-child{margin-bottom:0;}',
    '.zs2f-row .zs2f-head{display:flex;align-items:baseline;gap:8px;min-width:0;}',
    '.zs2f-row .zs2f-ctrl{display:flex;align-items:center;gap:6px;}',
    '.zs2f-label{font-size:12.5px;color:#8C8CA6;letter-spacing:.2px;white-space:nowrap;}',
    // 32px 只够摆两个字，"招募点"三个字就被挤折行了，统一放宽到 42
    '.zs2f-row .zs2f-label{width:42px;flex:0 0 42px;}',
    '.zs2f-vals{display:flex;align-items:baseline;gap:6px;min-width:0;overflow:hidden;}',
    '.zs2f-value{font-size:16px;font-weight:600;color:#F5C542;',
      'font-variant-numeric:tabular-nums;letter-spacing:.4px;white-space:nowrap;}',
    '.zs2f-note{font-size:11px;color:#6E6E88;letter-spacing:.1px;white-space:nowrap;}',
    '.zs2f-row .zs2f-input{flex:1;min-width:0;height:31px;padding:0 10px;font-size:13px;border-radius:9px;}',
    '.zs2f-row .zs2f-btn{flex:0 0 auto;height:31px;padding:0 11px;font-size:12px;}',
    // 快捷操作：四格均分，不会最后一个被挤到第二行
    '.zs2f-acts{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:6px;}',
    '.zs2f-acts .zs2f-btn{height:31px;padding:0 4px;font-size:11.5px;}',
    // 手机上（390 屏抽屉只有 320，内容区 233）四个按钮并排会把字压成一片，改成 2×2
    '@media (max-width:440px){.zs2f-acts{grid-template-columns:repeat(2,minmax(0,1fr));}}',

    // 物品页：一件一行，右边挂数量，点一下展开编辑条
    '.zs2f-search{width:100%;height:32px;margin-bottom:9px;box-sizing:border-box;}',
    '.zs2f-list{display:flex;flex-direction:column;gap:3px;}',
    '.zs2f-item{display:flex;align-items:center;gap:8px;padding:9px 10px;',
      'border-radius:10px;border:1px solid transparent;cursor:pointer;',
      'background:rgba(255,255,255,.022);',
      '-webkit-tap-highlight-color:transparent;transition:background .12s,border-color .12s;}',
    '.zs2f-item.on{background:rgba(245,197,66,.10);border-color:rgba(245,197,66,.34);}',
    '.zs2f-item .nm{flex:1;min-width:0;font-size:13px;color:#DCDCE8;',
      'overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-item.on .nm{color:#F5C542;}',
    '.zs2f-item .ct{flex:0 0 auto;font-size:12.5px;color:#8C8CA6;',
      'font-variant-numeric:tabular-nums;}',
    '.zs2f-edit{display:flex;align-items:center;gap:6px;padding:8px 10px;margin:0 0 4px;',
      'border-radius:10px;background:rgba(245,197,66,.055);',
      'border:1px solid rgba(245,197,66,.22);}',
    '.zs2f-edit .cur{flex:0 0 auto;font-size:11.5px;color:#8C8CA6;}',
    '.zs2f-edit .zs2f-input{height:29px;font-size:13px;border-radius:8px;}',
    '.zs2f-edit .zs2f-btn{height:29px;padding:0 10px;font-size:12px;}',

    // 物品/装备切换
    '.zs2f-tabs{display:flex;gap:6px;margin-bottom:9px;}',
    '.zs2f-tab{flex:1;height:29px;border-radius:9px;cursor:pointer;',
      'display:flex;align-items:center;justify-content:center;font-size:12px;',
      'color:#8C8CA6;background:rgba(255,255,255,.04);border:1px solid rgba(255,255,255,.08);',
      '-webkit-tap-highlight-color:transparent;transition:color .12s,background .12s,border-color .12s;}',
    '.zs2f-tab.on{color:#F5C542;background:rgba(245,197,66,.12);border-color:rgba(245,197,66,.4);}',

    // 搜索框 + 清空叉
    '.zs2f-sbox{position:relative;display:flex;margin-bottom:9px;}',
    '.zs2f-sbox .zs2f-input{padding-right:34px;}',
    '.zs2f-sclear{position:absolute;right:6px;top:50%;transform:translateY(-50%);',
      'width:22px;height:22px;border-radius:7px;cursor:pointer;',
      'display:flex;align-items:center;justify-content:center;',
      'background:rgba(255,255,255,.07);color:#9C9CB4;',
      '-webkit-tap-highlight-color:transparent;}',
    '.zs2f-sclear svg{width:11px;height:11px;}',
    '.zs2f-sclear:active{background:rgba(245,197,66,.16);color:#F5C542;}',

    // 品质筛选：一小排 chip，选中的那档亮成金色
    '.zs2f-chips{display:flex;flex-wrap:wrap;gap:5px;margin:-2px 0 8px;}',
    '.zs2f-chip{flex:0 0 auto;padding:0 7px;height:22px;line-height:22px;border-radius:7px;',
      'font-size:10.5px;color:#8C8CA6;background:rgba(255,255,255,.04);',
      'border:1px solid rgba(255,255,255,.08);cursor:pointer;-webkit-tap-highlight-color:transparent;}',
    '.zs2f-chip.on{color:#F5C542;background:rgba(245,197,66,.12);border-color:rgba(245,197,66,.4);}',
    '.zs2f-note{font-size:9.5px;line-height:1.5;color:#63637A;margin:-3px 0 7px;}',

    // 装备行右边的武/防小标
    '.zs2f-item .flag{flex:0 0 auto;font-size:10px;padding:1px 5px;border-radius:5px;',
      'color:#9C9CB4;background:rgba(255,255,255,.07);}',

    // 角色页：一行一个数，标签 / 当前值 / 输入框 / 设为
    '.zs2f-select.zs2f-wide{width:100%;max-width:none;height:31px;margin-bottom:10px;}',
    '.zs2f-stat{display:grid;grid-template-columns:46px minmax(0,1fr) 46px 40px;',
      'gap:6px;align-items:center;margin-bottom:7px;}',

    // 技能：名字 + x 在一行，效果另起一行小字
    '.zs2f-et{font-size:10.5px;color:#8C8CA4;letter-spacing:.4px;margin:2px 0 8px;}',
    '.zs2f-skill{padding:5px 0 6px;}',
    '.zs2f-l1{display:flex;align-items:center;gap:6px;min-height:30px;}',
    '.zs2f-l1 .t{font-size:12px;color:#EDEDF7;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-l1 .tag{font-size:10px;color:#9C9CB4;flex:0 0 auto;}',
    '.zs2f-l1 .fix{flex:0 0 auto;font-size:9.5px;color:#7E7E96;background:rgba(255,255,255,.05);',
      'padding:1px 5px;border-radius:4px;}',
    // 品质小徽章：跟 PC 宝宝详情一个样，细边框 + 同色小字，颜色由 JS 按档位写上去。
    // 字号压到 8.5，比技能名（12）小一号，别抢主角
    '.zs2f-q{flex:0 0 auto;padding:0 3px;height:14px;line-height:12px;border-radius:3px;',
      'border:1px solid;font-size:8.5px;letter-spacing:.3px;opacity:.9;}',
    '.zs2f-l1 .sp{flex:1 1 auto;}',
    // 手机上手指要够大，30 的小方块比 17px 好点太多
    '.zs2f-sx{flex:0 0 auto;width:30px;height:30px;padding:0;border:none;border-radius:9px;',
      'background:rgba(255,255,255,.06);color:#9C9CB4;display:flex;align-items:center;justify-content:center;',
      'cursor:pointer;-webkit-tap-highlight-color:transparent;}',
    '.zs2f-sx:active{background:rgba(255,92,92,.2);color:#FF8A8A;}',
    '.zs2f-sx svg{width:11px;height:11px;pointer-events:none;}',
    // 技能说明分两层：上面是效果/伤害（亮一点、最多两行），
    // 下面是武器限制/属性/对象这些条件（灰小字、挤一行省略）
    '.zs2f-eff{font-size:10.5px;line-height:1.5;color:#B9B9CE;margin-top:2px;',
      'display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;overflow:hidden;}',
    '.zs2f-inf{font-size:9.5px;line-height:1.5;color:#63637A;margin-top:2px;',
      'white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}',
    // 宝宝页顶上那行「档数 / 体质 / 被动」，三项横排，比原来一整句更好扫
    '.zs2f-inf2{display:flex;gap:14px;font-size:10px;color:#8A8AA2;margin:1px 0 6px;}',
    '.zs2f-inf2 span{flex:0 0 auto;}',

    // 装备槽：槽名 / 装备名，整行可点
    '.zs2f-eq{display:grid;grid-template-columns:46px minmax(0,1fr);',
      'gap:8px;align-items:center;margin-bottom:8px;padding:6px 8px;border-radius:9px;cursor:pointer;}',
    '.zs2f-eq:hover{background:rgba(255,255,255,.055);}',
    '.zs2f-eq .sk{font-size:11px;color:#9C9CB4;}',
    '.zs2f-eq .nm{font-size:12px;color:#EDEDF7;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-eq .nm.empty{color:#6B6B84;}',

    // 通用操作行：标签 / 当前值 / 减 / 输入 / 加 / 设为
    '.zs2f-ctrl{display:flex;align-items:center;gap:5px;height:34px;}',
    '.zs2f-ctrl .k{flex:0 0 auto;width:58px;font-size:11px;color:#8C8CA6;white-space:nowrap;',
      'overflow:hidden;text-overflow:ellipsis;}',
    '.zs2f-ctrl .v{flex:1 1 auto;min-width:0;font-size:11.5px;color:#F5C542;text-align:right;',
      'white-space:nowrap;overflow:hidden;text-overflow:ellipsis;font-variant-numeric:tabular-nums;}',
    '.zs2f-ctrl .zs2f-mini{flex:0 0 52px;width:52px;height:26px;padding:0 3px;text-align:center;',
      'font-size:12px;color:#EDEDF7;font-variant-numeric:tabular-nums;}',
    '.zs2f-sb{flex:0 0 auto;width:26px;height:26px;padding:0;border:none;border-radius:6px;',
      'background:rgba(255,255,255,.08);color:#C8C8DC;font-size:14px;line-height:1;cursor:pointer;',
      '-webkit-tap-highlight-color:transparent;}',
    '.zs2f-sb:active{background:rgba(245,197,66,.3);color:#FFF;}',
    '.zs2f-go{flex:0 0 auto;height:26px;padding:0 9px;border:none;border-radius:6px;',
      'background:rgba(255,255,255,.08);color:#C8C8DC;font-size:11px;cursor:pointer;',
      '-webkit-tap-highlight-color:transparent;}',
    '.zs2f-go:active{background:rgba(245,197,66,.3);color:#FFF;}',

    // 装备详情弹窗，浮在抽屉里。高度跟着内容走，不留一大片空白
    '.zs2f-modal{position:absolute;left:8px;right:8px;top:50px;max-height:calc(100% - 68px);z-index:9;',
      'background:#171721;border:1px solid rgba(245,197,66,.22);border-radius:14px;',
      'box-shadow:0 14px 44px rgba(0,0,0,.6);display:flex;flex-direction:column;}',
    '.zs2f-modal .mh{display:flex;align-items:center;gap:8px;padding:11px 14px 10px;flex:0 0 auto;',
      'border-bottom:1px solid rgba(255,255,255,.055);}',
    '.zs2f-modal .mt{font-size:13px;color:#EDEDF7;font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-modal .ms{font-size:10px;color:#9C9CB4;flex:0 0 auto;padding-left:2px;}',
    '.zs2f-modal .mx{margin-left:auto;flex:0 0 auto;width:32px;height:32px;padding:0;border:none;border-radius:9px;',
      'background:rgba(255,255,255,.06);color:#C8C8DA;display:flex;align-items:center;justify-content:center;',
      'cursor:pointer;-webkit-tap-highlight-color:transparent;}',
    '.zs2f-modal .mx:active{background:rgba(255,255,255,.16);}',
    '.zs2f-modal .mx svg{width:11px;height:11px;pointer-events:none;}',
    '.zs2f-modal .mb{padding:0 14px 14px;overflow:auto;flex:1 1 auto;}',
    '.zs2f-modal .sect{font-size:10.5px;color:#8C8CA4;margin:8px 0 2px;}',
    '.zs2f-modal .desc{font-size:10.5px;color:#AEAEC2;line-height:1.6;white-space:pre-wrap;',
      'margin-top:8px;padding-top:8px;border-top:1px solid rgba(255,255,255,.045);}',

    '.zs2f-prow{display:grid;grid-template-columns:minmax(0,1fr) 46px;gap:8px;',
      'align-items:center;margin-bottom:5px;}',
    '.zs2f-prow .k{font-size:11px;color:#8C8CA4;}',
    '.zs2f-prow .v{font-size:12px;color:#EDEDF7;text-align:right;}',
    '.zs2f-prow .v.up{color:#F5C542;}',

    // 弹窗里的候选装备行：名字撑满，按钮固定宽
    '.zs2f-eqpick{display:grid;grid-template-columns:minmax(0,1fr) 58px;gap:8px;',
      'align-items:center;margin-bottom:6px;}',
    '.zs2f-eqpick .nm{font-size:12px;color:#EDEDF7;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-eqpick .zs2f-btn{height:24px;padding:0;font-size:11px;}',
    '.zs2f-stat:last-child{margin-bottom:0;}',
    '.zs2f-stat .k{font-size:11.5px;color:#8C8CA6;white-space:nowrap;}',
    '.zs2f-stat .v{font-size:13px;color:#F5C542;font-variant-numeric:tabular-nums;',
      'white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}',
    '.zs2f-stat .zs2f-mini{width:100%;height:27px;padding:0 2px;}',
    '.zs2f-stat .zs2f-btn{height:27px;padding:0 6px;font-size:11.5px;}',

    // 开关按钮：宽屏四列；手机上内容区只有 233px，四列每格 55px，「全队无敌」四个字
    // 加内边距正好顶爆，所以窄屏改三列、字号降半档
    '.zs2f-grid{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:6px;}',
    '.zs2f-tog{height:28px;padding:0 4px;border-radius:9px;cursor:pointer;',
      'display:flex;align-items:center;justify-content:center;',
      'border:1px solid rgba(255,255,255,.13);background:rgba(255,255,255,.055);',
      'color:#A8A8BE;font-size:11.5px;white-space:nowrap;',
      '-webkit-tap-highlight-color:transparent;transition:background .12s,border-color .12s,color .12s;}',
    '.zs2f-tog.on{border-color:rgba(245,197,66,.5);background:rgba(245,197,66,.13);color:#F5C542;}',
    // 媒体查询得放在上面两条之后，不然同特异性的 font-size 会被 .zs2f-tog 主流规则盖回去
    '@media (max-width:440px){.zs2f-grid{grid-template-columns:repeat(3,minmax(0,1fr));}',
      '.zs2f-tog{font-size:10.5px;}',
      // 参数行是"标签 − 输入 + 设为"，窄屏原尺寸会顶出去，把标签和输入框各收一点
      '.zs2f-ctrl{gap:4px;}',
      '.zs2f-ctrl .k{width:50px;font-size:10.5px;}',
      '.zs2f-ctrl .zs2f-mini{flex:0 0 44px;width:44px;}',
      '.zs2f-go{padding:0 6px;}}',

    // 一行挤好几个小控件的地方（倍率、恐惧）
    '.zs2f-inline{display:flex;align-items:center;flex-wrap:wrap;gap:6px;}',
    '.zs2f-tiny{font-size:11px;color:#8C8CA6;}',
    '.zs2f-mini{width:40px;height:28px;padding:0 4px;text-align:center;',
      'background:rgba(255,255,255,.045);border:1px solid rgba(58,58,80,.9);',
      'border-radius:8px;color:#EDEDF7;font-size:12px;outline:none;box-sizing:border-box;',
      'font-variant-numeric:tabular-nums;-webkit-appearance:none;}',
    '.zs2f-mini:focus{border-color:rgba(245,197,66,.5);background:rgba(245,197,66,.05);}',
    // 下拉：自己画三角，系统那个默认箭头太难看了
    '.zs2f-select{height:30px;padding:0 24px 0 10px;border-radius:9px;box-sizing:border-box;',
      'background-color:rgba(255,255,255,.055);',
      'background-image:url("data:image/svg+xml,%3Csvg xmlns=%27http://www.w3.org/2000/svg%27 width=%279%27 height=%276%27%3E%3Cpath d=%27M0%200l4.5%206%204.5-6z%27 fill=%27%239C9CB4%27/%3E%3C/svg%3E");',
      'background-repeat:no-repeat;background-position:right 9px center;',
      'border:1px solid rgba(58,58,80,.9);color:#EDEDF7;font-size:12.5px;',
      'outline:none;max-width:116px;-webkit-appearance:none;appearance:none;}',
    '.zs2f-select:focus{border-color:rgba(245,197,66,.5);}',
    // 拉开的选项列表默认是系统白底，不压一下根本看不清字
    '.zs2f-select option{background:#16161f;color:#EDEDF7;}',
    '.zs2f-input{flex:1;min-width:0;height:40px;background:rgba(255,255,255,.045);',
      'border:1px solid rgba(58,58,80,.9);border-radius:11px;color:#EDEDF7;font-size:14px;',
      'padding:0 12px;outline:none;box-sizing:border-box;',
      'font-variant-numeric:tabular-nums;-webkit-appearance:none;}',
    '.zs2f-input::placeholder{color:#5E5E78;}',
    '.zs2f-input:focus{border-color:rgba(245,197,66,.5);background:rgba(245,197,66,.05);}',
    '.zs2f-btn{height:40px;padding:0 15px;border-radius:11px;cursor:pointer;',
      'border:1px solid rgba(58,58,80,.9);background:rgba(255,255,255,.055);',
      'color:#C9C9DA;font-size:13px;white-space:nowrap;',
      '-webkit-tap-highlight-color:transparent;transition:background .12s,border-color .12s;}',
    '.zs2f-btn:active{background:rgba(255,255,255,.1);}',
    '.zs2f-btn.primary{background:rgba(245,197,66,.13);border-color:rgba(245,197,66,.46);',
      'color:#F5C542;}',
    '.zs2f-btn.primary:active{background:rgba(245,197,66,.22);}',
    '.zs2f-toast{position:absolute;left:50%;bottom:22px;transform:translateX(-50%);',
      'background:rgba(20,20,30,.94);border:1px solid rgba(245,197,66,.45);',
      'color:#F5C542;font-size:12px;padding:7px 14px;border-radius:9px;',
      'opacity:0;pointer-events:none;transition:opacity .18s;white-space:nowrap;}',
    '.zs2f-toast.on{opacity:1;}',

    // 地图页：顶上 地名 / id / 坐标 / 刷新 一行挤下
    '.zs2f-mhead{display:flex;align-items:center;gap:8px;}',
    '.zs2f-mhead .nm{flex:0 0 auto;max-width:140px;font-size:13px;color:#EDEDF7;',
      'overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-mhead .mid{flex:0 0 auto;font-size:10px;color:#6E6E88;}',
    '.zs2f-mhead .pos{flex:1 1 auto;min-width:0;text-align:right;font-size:11px;color:#F5C542;',
      'font-variant-numeric:tabular-nums;}',
    // 跳转：地图 / X / Y 三个窄输入 + 一个跳
    '.zs2f-goline{display:flex;align-items:center;gap:5px;}',
    '.zs2f-goline .lab{flex:0 0 auto;font-size:10.5px;color:#8C8CA6;}',
    '.zs2f-goline .zs2f-mini{flex:0 0 auto;}',
    // 事件行：名字 + 坐标一行，编号/触发/立绘缩成小字挂下面
    '.zs2f-mrow{padding:7px 8px;border-radius:9px;cursor:pointer;}',
    '.zs2f-mrow:hover{background:rgba(255,255,255,.055);}',
    '.zs2f-mrow .l1{display:flex;align-items:center;gap:8px;}',
    '.zs2f-mrow .nm{flex:1 1 auto;min-width:0;font-size:12px;color:#EDEDF7;',
      'overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
    '.zs2f-mrow .pos{flex:0 0 auto;font-size:10.5px;color:#F5C542;font-variant-numeric:tabular-nums;}',
    '.zs2f-mrow .m2{font-size:9.5px;color:#63637A;margin-top:1px;',
      'white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}',
    // 事件指令：等宽小字，脚本行金色，正文亮一点
    '.zs2f-cmd{font-family:Consolas,Menlo,monospace;font-size:10px;line-height:1.6;',
      'white-space:pre-wrap;word-break:break-all;}',
    '.zs2f-cmd.dim{color:#84849C;}',
    '.zs2f-cmd.plain{color:#C2C2D6;}',
    '.zs2f-cmd.script{color:#E8B75C;}',
    '.zs2f-cmd.sec{font-family:inherit;font-size:11px;font-weight:600;color:#EDEDF7;margin:12px 0 3px;}',
    '.zs2f-mjump{flex:0 0 auto;height:26px;padding:0 9px;border-radius:6px;border:1px solid rgba(245,197,66,.34);',
      'background:rgba(245,197,66,.1);color:#F5C542;font-size:11px;cursor:pointer;',
      '-webkit-tap-highlight-color:transparent;}',

    // 占位页
    '.zs2f-sub{font-size:12px;color:#6E6E88;line-height:1.8;}'
  ].join('');

  /* ===================== 状态 ===================== */

  var ball, drawer, nav, bodyEl, titleEl, toastEl;
  var isOpen = false;
  var side = 'left';
  var tucked = true;
  var current = 'home';
  var toastTimer = null;

  /* ===================== 基础 ===================== */

  function injectStyle() {
    if (document.getElementById('zs2f-style')) { return; }
    var s = document.createElement('style');
    s.id = 'zs2f-style';
    s.textContent = CSS;
    document.head.appendChild(s);
  }

  function el(tag, cls, text) {
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (text !== undefined) { n.textContent = text; }
    return n;
  }

  // 一行通用操作：标签 / 当前值 / 减 / 输入 / 加 / 设为
  // 减和加点了立刻生效，输入框要按"设为"或回车才提交。
  // 以前输入框挂了 blur 直接提交，提交又重画整个弹窗，那个 removeChild 就正好撞在
  // 失焦回调里，浏览器不干，直接抛错。现在不重画、也不再自动提交。
  // noVal 是给弹窗用的：输入框里已经是当前值，左边再挂个同样的金色数字纯属重复。
  function ctrlRow(label, cur, apply, fmt, noVal, step) {
    var r = el('div', 'zs2f-ctrl');
    r.appendChild(el('div', 'k', label));

    var state = { cur: Number(cur) };
    // 步长默认 1，成长值那边传 0.1 进来
    var st = Number(step) || 1;
    var vEl = null;
    if (!noVal) {
      vEl = el('div', 'v', fmt ? fmt(state.cur) : String(state.cur));
      r.appendChild(vEl);
    }

    var minus = el('button', 'zs2f-sb', '−');
    var inp = el('input', 'zs2f-mini');
    inp.type = 'text';
    inp.inputMode = st < 1 ? 'decimal' : 'numeric';
    inp.value = String(state.cur);
    inp.autocomplete = 'off';
    var plus = el('button', 'zs2f-sb', '+');
    var go = el('button', 'zs2f-go', '设为');

    function commit(next) {
      var got = apply(next);
      if (got === null || got === undefined) { inp.value = String(state.cur); return; }
      state.cur = Number(got);
      if (vEl) { vEl.textContent = fmt ? fmt(state.cur) : String(state.cur); }
      inp.value = String(state.cur);
    }

    minus.addEventListener('click', function (ev) { ev.stopPropagation(); commit(state.cur - st); });
    plus.addEventListener('click', function (ev) { ev.stopPropagation(); commit(state.cur + st); });
    go.addEventListener('click', function (ev) {
      ev.stopPropagation();
      var raw = String(inp.value || '').trim();
      if (!raw || raw === '-') { inp.value = String(state.cur); return; }
      commit(Number(raw));
    });
    inp.addEventListener('keydown', function (ev) {
      if (ev.key === 'Enter') { ev.preventDefault(); go.click(); }
    });

    r.appendChild(minus);
    r.appendChild(inp);
    r.appendChild(plus);
    r.appendChild(go);
    return r;
  }

  function toast(msg) {
    if (!toastEl) { return; }
    toastEl.textContent = msg;
    toastEl.classList.add('on');
    if (toastTimer) { clearTimeout(toastTimer); }
    toastTimer = setTimeout(function () { toastEl.classList.remove('on'); }, 1600);
  }

  /* ===================== 页面 ===================== */

  // 一行数字控件：标签 / 当前值 / 可选小字 / 输入框 / 增加 / 设为
  // 金币、名望、以后所有的数值都走这里，长得一模一样
  function makeNumRow(opt) {
    var row = el('div', 'zs2f-row');

    // 上排：标签 + 当前值 + 备注；下排：输入框 + 两个按钮
    var head = el('div', 'zs2f-head');
    head.appendChild(el('div', 'zs2f-label', opt.label));

    // 数值和后面那串小字绑在一块，小字再长也不会把数值挤歪
    var vals = el('div', 'zs2f-vals');
    var cur0 = opt.get();
    var val = el('div', 'zs2f-value', cur0 === null ? '—' : fmt(cur0));
    vals.appendChild(val);

    var note = null;
    if (opt.note) {
      note = el('div', 'zs2f-note', opt.note(cur0));
      vals.appendChild(note);
    }
    head.appendChild(vals);
    row.appendChild(head);

    var ctrl = el('div', 'zs2f-ctrl');
    var input = el('input', 'zs2f-input');
    input.type = 'text';
    input.inputMode = 'numeric';
    input.placeholder = '数量';
    input.autocomplete = 'off';
    ctrl.appendChild(input);

    var btnAdd = el('button', 'zs2f-btn', '增加');
    var btnSet = el('button', 'zs2f-btn', '设为');
    ctrl.appendChild(btnAdd);
    ctrl.appendChild(btnSet);
    row.appendChild(ctrl);

    function paint(n) {
      val.textContent = fmt(n);
      if (note) { note.textContent = opt.note(n); }
    }

    function readNum() {
      var raw = String(input.value || '').replace(/[,，\s]/g, '');
      if (!raw) { toast('先填个数'); return null; }
      var n = Number(raw);
      if (!isFinite(n)) { toast('填个数字'); return null; }
      return Math.floor(n);
    }

    function apply(n) {
      if (n === null) { return; }
      var next = opt.set(n);
      if (next === null) { toast('改不了'); return; }
      paint(next);
      input.value = '';
      toast(opt.label + '现在是 ' + fmt(next));
    }

    btnAdd.addEventListener('click', function () {
      var n = readNum();
      if (n === null) { return; }
      var cur = opt.get();
      if (cur === null) { toast('还没连上游戏'); return; }
      apply(cur + n);
    });

    btnSet.addEventListener('click', function () {
      apply(readNum());
    });

    return row;
  }

  // 开关按钮，亮着就是开着
  function makeToggle(label, getFn, setFn) {
    var b = el('button', 'zs2f-tog' + (getFn() ? ' on' : ''), label);
    b.addEventListener('click', function () {
      var v = setFn(!getFn());
      b.classList.toggle('on', !!v);
    });
    return b;
  }

  function renderHome() {
    if (!API.party()) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '游戏还没进去，先读个档。'));
      return;
    }

    // ---- 数值：金币 / 名望 / 倍率 ----
    var gNum = el('div', 'zs2f-group');
    gNum.appendChild(makeNumRow({ label: '金币', get: API.gold, set: API.setGold }));
    gNum.appendChild(makeNumRow({
      label: '名望',
      get: API.fame,
      set: API.setFame,
      note: function (v) {
        if (v === null) { return ''; }
        var f = fameInfo(v);
        return f.max ? '满级' : f.lv + '级 ' + (v - f.floor) + '/' + f.cap;
      }
    }));

    // 招募点是变量 99，单独一条。面板每次重画都现读，游戏里花掉点数，
    // 把抽屉关掉再开就是新的，不用单独做刷新按钮
    gNum.appendChild(makeNumRow({
      label: '招募点',
      get: API.recruit,
      set: API.setRecruit
    }));

    // 倍率那一行：经验 / 金钱 / 掉落 / 启用，挤在一条线上
    var rateRow = el('div', 'zs2f-inline');

    function rateItem(label, key) {
      var box = el('div', 'zs2f-inline');
      box.appendChild(el('span', 'zs2f-tiny', label));
      var inp = el('input', 'zs2f-mini');
      inp.type = 'text';
      inp.inputMode = 'decimal';
      inp.value = String(API.rate()[key]);
      inp.addEventListener('change', function () {
        var n = Number(inp.value);
        if (!isFinite(n) || n <= 0) { inp.value = String(API.rate()[key]); return; }
        var o = {};
        o[key] = n;
        inp.value = String(API.setRate(o)[key]);
      });
      box.appendChild(inp);
      box.appendChild(el('span', 'zs2f-tiny', '倍'));
      return box;
    }

    rateRow.appendChild(rateItem('经验', 'exp'));
    rateRow.appendChild(rateItem('金钱', 'gold'));
    rateRow.appendChild(rateItem('掉落', 'drop'));

    var rateTog = el('button', 'zs2f-tog' + (RATE.on ? ' on' : ''), RATE.on ? '已启用' : '启用');
    rateTog.addEventListener('click', function () {
      var cur = API.setRate({ on: !RATE.on });
      rateTog.textContent = cur.on ? '已启用' : '启用';
      rateTog.classList.toggle('on', cur.on);
    });
    rateRow.appendChild(rateTog);

    gNum.appendChild(rateRow);
    bodyEl.appendChild(gNum);

    // ---- 开关 ----
    var gCheat = el('div', 'zs2f-group');
    var grid = el('div', 'zs2f-grid');

    var CHEATS = [
      ['全队无敌', 'invincible'],
      ['不遇敌', 'noEncounter'],
      ['一击必杀', 'oneHit'],
      ['稀有掉落', 'bestDrop'],
      ['免MP', 'noMp'],
      ['免TP', 'noTp'],
      ['移速×2', 'speed'],
      ['穿墙', 'through'],
      ['宝宝必现', 'babyAlways'],
      ['宝宝必金', 'goldBaby'],
      ['宝宝变异', 'babyMutate'],
      ['抽卡保底', 'gachaFaithful']
    ];

    CHEATS.forEach(function (it) {
      grid.appendChild(makeToggle(it[0], function () { return CH[it[1]]; }, function (v) {
        return API.setCheat(it[1], v);
      }));
    });

    // 免广告走的是另一条接口，跟上面那批开关不在一张表里
    grid.appendChild(makeToggle('免广告', function () { return CH.adBlock; }, function (v) {
      var r = API.adBlock(v);
      return r === null ? false : r;
    }));

    gCheat.appendChild(grid);
    bodyEl.appendChild(gCheat);

    // ---- 副本恐惧 ----
    var fears = API.fears();
    if (fears && fears.length) {
      var gFear = el('div', 'zs2f-group');

      var fRow = el('div', 'zs2f-inline');
      fRow.appendChild(el('div', 'zs2f-label', '副本恐惧'));
      var sel = el('select', 'zs2f-select');
      fears.forEach(function (f) {
        var o = el('option', null, f.name);
        o.value = f.name;
        sel.appendChild(o);
      });
      fRow.appendChild(sel);

      var fVal = el('div', 'zs2f-value', '—');
      fRow.appendChild(fVal);
      fRow.appendChild(el('div', 'zs2f-tiny', '/30'));

      var fInp = el('input', 'zs2f-mini');
      fInp.type = 'text';
      fInp.inputMode = 'numeric';
      fRow.appendChild(fInp);

      function refreshFear() {
        var list = API.fears() || [];
        for (var i = 0; i < list.length; i++) {
          if (list[i].name === sel.value) {
            fVal.textContent = list[i].value < 0 ? '—' : String(list[i].value);
            return;
          }
        }
        fVal.textContent = '—';
      }
      refreshFear();
      sel.addEventListener('change', refreshFear);

      var fSet = el('button', 'zs2f-btn', '设为');
      fSet.addEventListener('click', function () {
        var raw = String(fInp.value || '').replace(/[^\d]/g, '');
        if (!raw) { toast('先填个数'); return; }
        var v = API.setFear(sel.value, Number(raw));
        if (v === null) { toast('读不到这个副本'); return; }
        fVal.textContent = String(v);
        fInp.value = '';
        toast(sel.value + ' 恐惧 = ' + v);
      });
      fRow.appendChild(fSet);

      gFear.appendChild(fRow);
      bodyEl.appendChild(gFear);
    }

    // ---- 快捷操作 ----
    var gAct = el('div', 'zs2f-group');
    var acts = el('div', 'zs2f-acts');

    var btnRecover = el('button', 'zs2f-btn', '全队恢复');
    btnRecover.addEventListener('click', function () {
      var n = API.recoverParty();
      if (n === null) { toast('还没连上游戏'); return; }
      toast(n ? '回了 ' + n + ' 个' : '队伍是空的');
    });
    acts.appendChild(btnRecover);

    var btnWB = el('button', 'zs2f-btn', '宝宝压血');
    btnWB.addEventListener('click', function () {
      var n = API.weakenBabies();
      if (n === null) { toast('得在战斗里'); return; }
      toast(n ? '压了 ' + n + ' 只' : '场上没有能抓的');
    });
    acts.appendChild(btnWB);

    var btnWA = el('button', 'zs2f-btn', '全体压血');
    btnWA.addEventListener('click', function () {
      var n = API.weakenAll();
      if (n === null) { toast('得在战斗里'); return; }
      toast(n ? '压了 ' + n + ' 只' : '场上没有活着的');
    });
    acts.appendChild(btnWA);

    var btnCd = el('button', 'zs2f-btn', '清冷却');
    btnCd.addEventListener('click', function () {
      var n = API.clearCd();
      if (n === null) { toast('系统对象还没逮到'); return; }
      toast('清了 ' + n + ' 个冷却位');
    });
    acts.appendChild(btnCd);

    gAct.appendChild(acts);
    bodyEl.appendChild(gAct);
  }

  function renderItem() {
    if (!API.party()) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '游戏还没进去，先读个档。'));
      return;
    }

    // 物品 / 装备 两个页签
    var tabs = el('div', 'zs2f-tabs');
    var tabItem = el('div', 'zs2f-tab on', '物品');
    var tabEq = el('div', 'zs2f-tab', '装备');
    tabs.appendChild(tabItem);
    tabs.appendChild(tabEq);
    bodyEl.appendChild(tabs);

    // 搜索框右边挂个叉，输入了才露出来
    var sbox = el('div', 'zs2f-sbox');
    var search = el('input', 'zs2f-input');
    search.type = 'text';
    search.placeholder = '搜名字';
    search.autocomplete = 'off';
    var sClear = el('div', 'zs2f-sclear');
    sClear.innerHTML =
      '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
        '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
      '</svg>';
    sClear.style.display = 'none';
    sbox.appendChild(search);
    sbox.appendChild(sClear);
    bodyEl.appendChild(sbox);

    var listBox = el('div', 'zs2f-list');
    bodyEl.appendChild(listBox);

    var mode = 'item';
    var keyword = '';
    var picked = null;
    var itemData = null;
    var equipData = null;

    function items() {
      if (!itemData) { itemData = API.itemCatalog() || []; }
      return itemData;
    }
    function equips() {
      if (!equipData) { equipData = API.equipCatalog() || []; }
      return equipData;
    }

    function draw() {
      while (listBox.firstChild) { listBox.removeChild(listBox.firstChild); }

      var kw = keyword.trim();
      var rows;

      if (mode === 'item') {
        var all = items();
        if (kw) {
          rows = all.filter(function (x) { return x.name.indexOf(kw) >= 0; }).slice(0, 60);
        } else {
          // 没搜的时候先把背包里已经有的摆出来
          rows = all.filter(function (x) { return x.count > 0; });
        }
      } else {
        if (!kw) {
          listBox.appendChild(el('div', 'zs2f-sub', '输个名字搜，装备有八千多条'));
          return;
        }
        rows = equips().filter(function (x) { return x.name.indexOf(kw) >= 0; }).slice(0, 60);
      }

      if (!rows.length) {
        listBox.appendChild(el('div', 'zs2f-sub', kw ? '没搜到' : '背包是空的'));
        return;
      }

      rows.forEach(function (x) {
        var key = (mode === 'equip' ? x.kind : 'i') + ':' + x.id;
        var row = el('div', 'zs2f-item' + (picked === key ? ' on' : ''));
        row.appendChild(el('div', 'nm', x.name));
        if (mode === 'equip') {
          row.appendChild(el('div', 'flag', x.kind === 'a' ? '防' : '武'));
        } else {
          row.appendChild(el('div', 'ct', '有 ' + x.count));
        }
        row.addEventListener('click', function () {
          picked = (picked === key) ? null : key;
          draw();
        });
        listBox.appendChild(row);

        // 选中的这一条底下铺编辑栏，填数量直接发
        if (picked === key) {
          var edit = el('div', 'zs2f-edit');
          edit.appendChild(el('div', 'cur', mode === 'item' ? ('现有 ' + x.count) : '发几件'));

          var inp = el('input', 'zs2f-input');
          inp.type = 'text';
          inp.inputMode = 'numeric';
          inp.value = '1';
          inp.autocomplete = 'off';
          edit.appendChild(inp);

          var go = el('button', 'zs2f-btn', '发放');
          go.addEventListener('click', function () {
            var raw = String(inp.value || '').replace(/[^\d]/g, '');
            if (!raw) { toast('先填个数'); return; }

            if (mode === 'item') {
              var got = API.giveItem(x.id, Number(raw));
              if (got === null) { toast('这个发不了'); return; }
              if (projectItemCount(x.id, got)) { x.count = got; }
              toast(x.name + ' 现在有 ' + got);
            } else {
              var n = API.giveEquip(x.kind, x.id, Number(raw));
              if (n === null) { toast('这个发不了'); return; }
              toast('发了 ' + n + ' 件 ' + x.name);
            }
            draw();
          });
          edit.appendChild(go);

          listBox.appendChild(edit);
          setTimeout(function () { try { inp.focus(); inp.select(); } catch (e) {} }, 0);
        }
      });
    }

    function projectItemCount(id, n) {
      var all = items();
      for (var i = 0; i < all.length; i++) {
        if (all[i].id === id) { all[i].count = n; return true; }
      }
      return false;
    }

    function switchTab(k) {
      mode = k;
      picked = null;
      // 换页签顺手把搜索词清掉，不然拿"药水"去搜装备会一件都搜不出来
      search.value = '';
      keyword = '';
      sClear.style.display = 'none';
      tabItem.classList.toggle('on', k === 'item');
      tabEq.classList.toggle('on', k === 'equip');
      draw();
    }

    tabItem.addEventListener('click', function () { switchTab('item'); });
    tabEq.addEventListener('click', function () { switchTab('equip'); });

    search.addEventListener('input', function () {
      keyword = search.value;
      picked = null;
      sClear.style.display = keyword ? 'flex' : 'none';
      draw();
    });

    sClear.addEventListener('click', function () {
      search.value = '';
      keyword = '';
      picked = null;
      sClear.style.display = 'none';
      draw();
      try { search.focus(); } catch (e) {}
    });

    draw();
  }

  function renderActor() {
    if (!API.party()) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '游戏还没进去，先读个档。'));
      return;
    }

    var list = API.actorList() || [];
    if (!list.length) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '队伍里没人'));
      return;
    }

    var sel = el('select', 'zs2f-select zs2f-wide');
    list.forEach(function (x) {
      var o = el('option', null, x.name + ' · ' + x.level + ' 级');
      o.value = String(x.id);
      sel.appendChild(o);
    });
    bodyEl.appendChild(sel);

    // 属性 / 技能 / 装备 三个页签
    var tabs = el('div', 'zs2f-tabs');
    var tabAttr = el('div', 'zs2f-tab on', '属性');
    var tabSkill = el('div', 'zs2f-tab', '技能');
    var tabEquip = el('div', 'zs2f-tab', '装备');
    tabs.appendChild(tabAttr);
    tabs.appendChild(tabSkill);
    tabs.appendChild(tabEquip);
    bodyEl.appendChild(tabs);

    var holder = el('div');
    bodyEl.appendChild(holder);

    var curId = list[0].id;
    var mode = 'attr';
    var PARAM_NAMES = ['生命上限', '魔法上限', '攻击', '防御', '魔攻', '魔防', '速度', '治疗效果'];
    // 13 个槽对应 etypeId 1..13
    var EQUIP_NAMES = ['武器', '副手', '头部', '盔甲', '裤子', '护手', '鞋子', '腰带', '项链', '戒指', '宝物', '护符', '灵魂石'];

    function pick(id) {
      for (var i = 0; i < list.length; i++) { if (list[i].id === id) { return list[i]; } }
      return null;
    }

    // 技能页、装备页各自有一块展开区，切换人或者切页签时整块重画
    function clearAll() {
      while (holder.firstChild) { holder.removeChild(holder.firstChild); }
    }

    function redraw() {
      clearAll();
      // 弹窗挂在抽屉上不在 holder 里，切页签或者切人时得手动摘掉
      var old = drawer.querySelector('.zs2f-modal');
      if (old && old.parentNode) { old.parentNode.removeChild(old); }
      if (mode === 'attr') { drawAttr(); }
      else if (mode === 'skill') { drawSkill(); }
      else { drawEquip(); }
    }

    function drawAttr() {
      var a = pick(curId);
      if (!a) { return; }

      // ---- 基础：当前血魔 / 天赋点。等级不给改，会连带重算经验和学技能 ----
      var g1 = el('div', 'zs2f-group');

      g1.appendChild(ctrlRow('生命', a.hp, function (n) {
        var v = API.setActorStat(curId, 'hp', n);
        if (v === null) { toast('改不动'); return null; }
        a.hp = v;
        toast('生命 → ' + v);
        return v;
      }, function (v) { return v + ' / ' + a.mhp; }));

      g1.appendChild(ctrlRow('魔法', a.mp, function (n) {
        var v = API.setActorStat(curId, 'mp', n);
        if (v === null) { toast('改不动'); return null; }
        a.mp = v;
        toast('魔法 → ' + v);
        return v;
      }, function (v) { return v + ' / ' + a.mmp; }));

      g1.appendChild(ctrlRow('天赋点', a.sp, function (n) {
        var v = API.setActorStat(curId, 'sp', n);
        if (v === null) { toast('改不动'); return null; }
        a.sp = v;
        toast('天赋点 → ' + v);
        return v;
      }));

      holder.appendChild(g1);

      // ---- 参数：8 项，只挪增量，不动基础表 ----
      var g2 = el('div', 'zs2f-group');
      var params = API.actorParams(curId) || [];

      PARAM_NAMES.forEach(function (nm, i) {
        g2.appendChild(ctrlRow(nm, params[i] === undefined ? 0 : params[i], function (n) {
          var v = API.setActorParam(curId, i, n);
          if (v === null) { toast('改不动'); return null; }
          params[i] = v;
          toast(nm + ' → ' + v);
          return v;
        }));
      });

      holder.appendChild(g2);
    }

    // ---- 技能页：上面是已学的，下面是搜技能表往里学 ----
    function drawSkill() {
      var g1 = el('div', 'zs2f-group');
      var all = API.actorSkills(curId) || { learned: [], fixed: [] };
      var learned = all.learned || [];
      var fixed = all.fixed || [];

      function skillRow(s, canForget) {
        var r = el('div', 'zs2f-skill');

        var l1 = el('div', 'zs2f-l1');
        l1.appendChild(el('div', 't', s.name));

        if (canForget) {
          var x = el('button', 'zs2f-sx');
          x.title = '忘了这个技能';
          x.setAttribute('aria-label', '忘了这个技能');
          x.innerHTML =
            '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
              '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
            '</svg>';
          x.addEventListener('click', function () {
            var ok = API.forgetSkill(curId, s.id);
            if (ok === null) { toast('忘不掉'); return; }
            if (!ok) { toast('游戏不让忘'); return; }
            toast('忘了 ' + s.name);
            redraw();
          });
          l1.appendChild(x);
        }

        l1.appendChild(el('div', 'sp'));
        if (!canForget) { l1.appendChild(el('div', 'fix', '固定')); }
        l1.appendChild(el('div', 'tag', s.tag));
        r.appendChild(l1);

        if (s.effects && s.effects.length) {
          r.appendChild(el('div', 'zs2f-eff', s.effects.slice(0, 3).join(' · ')));
        }
        if (s.info && s.info.length) {
          r.appendChild(el('div', 'zs2f-inf', s.info.join(' · ')));
        }
        if (!(s.effects && s.effects.length) && !(s.info && s.info.length) && s.tip) {
          r.appendChild(el('div', 'zs2f-eff', s.tip));
        }

        return r;
      }

      g1.appendChild(el('div', 'zs2f-et', '已学' + (learned.length ? ' · ' + learned.length : '')));
      if (!learned.length) {
        g1.appendChild(el('div', 'zs2f-sub', '这个角色还没学技能'));
      }
      learned.forEach(function (s) { g1.appendChild(skillRow(s, true)); });

      if (fixed.length) {
        g1.appendChild(el('div', 'zs2f-et', '固定技能'));
        g1.appendChild(el('div', 'zs2f-sub', '不可修改'));
        fixed.forEach(function (s) { g1.appendChild(skillRow(s, false)); });
      }

      holder.appendChild(g1);

      // 搜技能
      var g2 = el('div', 'zs2f-group');
      var sbox = el('div', 'zs2f-sbox');
      var search = el('input', 'zs2f-input');
      search.type = 'text';
      search.placeholder = '搜技能名，四千多条';
      search.autocomplete = 'off';
      var sClear = el('div', 'zs2f-sclear');
      sClear.innerHTML =
        '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
          '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
        '</svg>';
      sbox.appendChild(search);
      sbox.appendChild(sClear);
      g2.appendChild(sbox);

      // 品质分类：技能 note 里带 <quality:N>，只认游戏真用的 2/3/4/5/8 这五档
      var chips = el('div', 'zs2f-chips');
      var CHIP_QUAL = [[0, '全部'], [2, '优秀'], [3, '精良'], [4, '史诗'], [5, '神话'], [8, '不朽']];
      var useQual = 0;
      function markChips() {
        for (var ci = 0; ci < chips.children.length; ci++) {
          chips.children[ci].className = 'zs2f-chip' + (CHIP_QUAL[ci][0] === useQual ? ' on' : '');
        }
      }
      CHIP_QUAL.forEach(function (pair) {
        var c = el('div', 'zs2f-chip' + (useQual === pair[0] ? ' on' : ''), pair[1]);
        c.addEventListener('click', function () { useQual = pair[0]; markChips(); refill(); });
        chips.appendChild(c);
      });
      g2.appendChild(chips);
      g2.appendChild(el('div', 'zs2f-note', '已经学会的不会出现在下面'));

      var hitBox = el('div');
      g2.appendChild(hitBox);
      holder.appendChild(g2);

      var kw = '';

      // 这个角色身上已经有的技能（学到的 + 天生固定），搜索里不再重复出现
      var haveIds = learned.concat(fixed).map(function (s) { return s.id; });

      function refill() {
        while (hitBox.firstChild) { hitBox.removeChild(hitBox.firstChild); }
        // 不搜的时候全量铺出来（名字记不住就只能挨个翻）；搜的时候收窄到 80，免得每敲一个字重建上千行
        var rows = API.skillSearch(kw, kw ? 80 : 0, haveIds, useQual);
        if (!rows.length) {
          hitBox.appendChild(el('div', 'zs2f-sub',
            kw ? '没搜到' : (useQual ? '这个品质没剩下能学的' : '能学的都学完了')));
          return;
        }
        rows.forEach(function (s) {
          var r = el('div', 'zs2f-skill');

          var l1 = el('div', 'zs2f-l1');
          l1.appendChild(el('div', 't', s.name));
          l1.appendChild(el('div', 'tag', s.tag));
          l1.appendChild(el('div', 'sp'));

          var go = el('button', 'zs2f-btn', '学');
          go.style.flex = '0 0 auto';
          go.style.height = '24px';
          go.style.padding = '0 10px';
          go.style.fontSize = '11px';
          go.addEventListener('click', function () {
            var ok = API.learnSkill(curId, s.id);
            if (ok === null) { toast('学不了'); return; }
            if (!ok) { toast('没学上'); return; }
            toast('学会了 ' + s.name);
            redraw();
          });
          l1.appendChild(go);
          r.appendChild(l1);

          if (s.effects && s.effects.length) {
            r.appendChild(el('div', 'zs2f-eff', s.effects.slice(0, 3).join(' · ')));
          }
          if (s.info && s.info.length) {
            r.appendChild(el('div', 'zs2f-inf', s.info.join(' · ')));
          }
          if (!(s.effects && s.effects.length) && !(s.info && s.info.length) && s.tip) {
            r.appendChild(el('div', 'zs2f-eff', s.tip));
          }

          hitBox.appendChild(r);
        });
      }

      search.addEventListener('input', function () {
        kw = search.value;
        sClear.style.display = kw ? 'flex' : 'none';
        refill();
      });

      sClear.addEventListener('click', function () {
        search.value = '';
        kw = '';
        sClear.style.display = 'none';
        refill();
        try { search.focus(); } catch (e) {}
      });

      sClear.style.display = 'none';
      refill();
    }

    // ---- 装备页：13 个槽，点"换"在下面展开这一槽的背包装备 ----
    function drawEquip() {
      // 弹窗常驻在抽屉里，切人 / 切页签时先摘掉
      function killModal() {
        var old = drawer.querySelector('.zs2f-modal');
        if (old && old.parentNode) { old.parentNode.removeChild(old); }
      }

      function closeModal() {
        killModal();
        redraw();
      }

      function drawBody() {
        clearAll();
        killModal();

        var eqs = API.actorEquips(curId) || [];
        var g = el('div', 'zs2f-group');

        eqs.forEach(function (e) {
          var r = el('div', 'zs2f-eq');
          r.appendChild(el('div', 'sk', EQUIP_NAMES[e.etype - 1] || ('槽' + (e.slot + 1))));
          r.appendChild(el('div', 'nm' + (e.name ? '' : ' empty'), e.name || '空'));
          r.addEventListener('click', function () { openModal(e); });
          g.appendChild(r);
        });

        holder.appendChild(g);
      }

      function openModal(slotInfo) {
        killModal();

        var d = API.equipDetail(curId, slotInfo.slot);
        if (!d) { return; }

        var box = el('div', 'zs2f-modal');
        // 面板的点击不能透到游戏里
        box.addEventListener('click', function (ev) { ev.stopPropagation(); });

        var hd = el('div', 'mh');
        hd.appendChild(el('div', 'mt', d.empty ? '空着' : d.name));
        hd.appendChild(el('div', 'ms', EQUIP_NAMES[slotInfo.etype - 1] || ('槽' + (slotInfo.slot + 1))));

        var x = el('button', 'mx');
        x.innerHTML =
          '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
            '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/>' +
          '</svg>';
        x.addEventListener('click', function () { closeModal(); });
        hd.appendChild(x);
        box.appendChild(hd);

        var bd = el('div', 'mb');
        box.appendChild(bd);

        if (!d.empty) {
          // 每项一行：标签 / 当前值 / 减 / 输入 / 加 / 设为。
          // 改完只更新这一行，不重画弹窗，免得输入框在焦点里被拆掉
          var labels = ['生命上限', '魔法上限', '攻击', '防御', '魔攻', '魔防', '速度', '治疗效果'];
          labels.forEach(function (nm, i) {
            bd.appendChild(ctrlRow(nm, Number(d.params[i] || 0), function (v) {
              var got = API.setEquipParam(curId, slotInfo.slot, i, v);
              if (got === null) { toast('改不动'); return null; }
              toast(nm + ' → ' + got);
              return got;
            }, null, true));
          });

          var slotRow = ctrlRow('强化槽数', d.slots, function (v) {
            if (v < 0) { toast('不能是负数'); return null; }
            var got = API.setEquipSlots(curId, slotInfo.slot, v);
            if (got === null) { toast('改不动'); return null; }
            toast('强化槽 → ' + got);
            return got;
          }, null, true);
          slotRow.style.marginTop = '4px';
          slotRow.style.borderTop = '1px solid rgba(255,255,255,.045)';
          slotRow.style.paddingTop = '4px';
          bd.appendChild(slotRow);

          // 说明和效果并成一小段，不单开标题占地方
          var txt = [];
          if (d.desc) { txt.push(d.desc); }
          if (d.effects && d.effects.length) { txt.push(d.effects.join(' · ')); }
          if (txt.length) { bd.appendChild(el('div', 'desc', txt.join('\n'))); }
        }

        // 不换装了，空槽只提示一句
        if (d.empty) {
          bd.appendChild(el('div', 'sect', '空槽'));
          bd.appendChild(el('div', 'zs2f-sub', '空槽没有属性可改，去物品页发装备'));
        }

        drawer.appendChild(box);
      }

      drawBody();
    }

    function switchTab(k) {
      mode = k;
      tabAttr.classList.toggle('on', k === 'attr');
      tabSkill.classList.toggle('on', k === 'skill');
      tabEquip.classList.toggle('on', k === 'equip');
      redraw();
    }

    tabAttr.addEventListener('click', function () { switchTab('attr'); });
    tabSkill.addEventListener('click', function () { switchTab('skill'); });
    tabEquip.addEventListener('click', function () { switchTab('equip'); });

    sel.addEventListener('change', function () {
      curId = Number(sel.value);
      redraw();
    });

    redraw();
  }

  // ---- 宝宝页 ----
  // 只列已经抓到的（party._baobaos），没抓的不在名册里，跟 PC 一致
  function renderBaby() {
    var list = API.bbList() || [];

    if (!list.length) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '还一只都没抓，先去抓一只。'));
      return;
    }

    var sel = el('select', 'zs2f-select zs2f-wide');
    list.forEach(function (b) {
      var o = el('option', '', b.name + (b.gold ? ' · 金' : '') + ' · ' + b.level + '级');
      o.value = String(b.actorId);
      sel.appendChild(o);
    });
    bodyEl.appendChild(sel);

    // 属性 / 技能 / 装备 三个页签
    var tabs = el('div', 'zs2f-tabs');
    var tabAttr = el('div', 'zs2f-tab on', '属性');
    var tabSkill = el('div', 'zs2f-tab', '技能');
    var tabEquip = el('div', 'zs2f-tab', '装备');
    tabs.appendChild(tabAttr);
    tabs.appendChild(tabSkill);
    tabs.appendChild(tabEquip);
    bodyEl.appendChild(tabs);

    var curBB = list[0].actorId;
    var mode = 'attr';
    var PARAM_NAMES = ['生命上限', '魔法上限', '攻击', '防御', '魔攻', '魔防', '速度', '治疗效果'];
    // 槽名按 etypeId 排，跟角色页那张表是同一套
    var EQUIP_NAMES = ['武器', '副手', '头部', '盔甲', '裤子', '护手', '鞋子', '腰带', '项链', '戒指', '宝物', '护符', '灵魂石'];

    var holder = el('div');
    bodyEl.appendChild(holder);

    function skillRow(s, canForget, isFixed) {
      var r = el('div', 'zs2f-skill');

      var l1 = el('div', 'zs2f-l1');
      l1.appendChild(el('div', 't', s.name));
      // 品质跟 PC 宝宝详情一样挂在名字后面，0/1 那种没定档的就不出
      if (s.quality) {
        var qb = el('div', 'zs2f-q', s.quality.t);
        qb.style.color = s.quality.c;
        qb.style.borderColor = s.quality.c;
        l1.appendChild(qb);
      }
      if (canForget) {
        var x = el('button', 'zs2f-sx');
        x.title = '扔了这个被动';
        x.setAttribute('aria-label', '扔了这个被动');
        x.innerHTML =
          '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
            '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
          '</svg>';
        x.addEventListener('click', function () {
          var ok = API.bbForget(curBB, s.id);
          if (ok === null) { toast('改不动'); return; }
          if (!ok) { toast('本来就没这个'); return; }
          toast('扔了 ' + s.name);
          redraw();
        });
        l1.appendChild(x);
      }
      l1.appendChild(el('div', 'sp'));
      if (isFixed) { l1.appendChild(el('div', 'fix', '固定')); }
      r.appendChild(l1);

      if (s.effects && s.effects.length) {
        r.appendChild(el('div', 'zs2f-eff', s.effects.slice(0, 3).join(' · ')));
      }
      if (s.info && s.info.length) {
        r.appendChild(el('div', 'zs2f-inf', s.info.join(' · ')));
      }
      if (!(s.effects && s.effects.length) && !(s.info && s.info.length) && s.tip) {
        r.appendChild(el('div', 'zs2f-eff', s.tip));
      }
      return r;
    }

    function clearAll() { while (holder.firstChild) { holder.removeChild(holder.firstChild); } }

    function killModal() {
      var old = drawer.querySelector('.zs2f-modal');
      if (old && old.parentNode) { old.parentNode.removeChild(old); }
    }

    function redraw() {
      clearAll();
      killModal();
      if (mode === 'attr') { drawAttr(); }
      else if (mode === 'skill') { drawSkill(); }
      else { drawEquip(); }
    }

    // ---- 属性页：8 项参数 ----
    // 口径跟 PC 的 bb.param.set 一样：只挪 _paramPlus 里的增量，职业等级表那些基础值
    // 一点不碰，读回来还是游戏自己算出来的真值。跟角色页 setActorParam 同一个函数，直接复用
    function drawAttr() {
      clearAll();
      killModal();

      var d = API.bbDetail(curBB);
      if (!d) {
        holder.appendChild(el('div', 'zs2f-sub', '这只读不出来'));
        return;
      }

      // 宝宝不用改血蓝，0/1 两项直接跳过，只留攻防魔攻魔防速度幸运这 6 项
      var g1 = el('div', 'zs2f-group');
      var params = d.params;
      PARAM_NAMES.forEach(function (nm, i) {
        if (i < 2) { return; }
        g1.appendChild(ctrlRow(nm, params[i] === undefined ? 0 : params[i], function (n) {
          var v = API.setActorParam(curBB, i, n);
          if (v === null) { toast('改不动'); return null; }
          params[i] = v;
          toast(nm + ' → ' + v);
          return v;
        }));
      });
      holder.appendChild(g1);

      // ---- 成长值：只管以后升级涨多少，当前的属性一点不动 ----
      // 下标 6、7 跟上面那 6 项的标签是交叉的（6 喂治疗、7 喂速度），
      // 这里按"成长实际喂给谁"来命名，别照 param 顺序抄
      var grow = API.bbGrowth(curBB);
      if (grow) {
        var g2 = el('div', 'zs2f-group');
        g2.appendChild(el('div', 'zs2f-et', '成长'));
        var growNames = ['', '', '物攻', '物防', '魔攻', '魔防', '治疗效率', '速度'];
        growNames.forEach(function (nm, i) {
          if (!nm) { return; }
          g2.appendChild(ctrlRow(nm, Number(grow[i] === undefined ? 0 : grow[i]), function (n) {
            var v = API.setBbGrowth(curBB, i, n);
            if (v === null) { toast('改不动'); return null; }
            toast(nm + '成长 → ' + v);
            return v;
          }, null, false, 0.1));
        });
        g2.appendChild(el('div', 'zs2f-sub', '改完只影响下一次升级，当前属性不变'));
        holder.appendChild(g2);
      }
    }

    // ---- 技能页：技能点 + 核心 + 被动 + 搜宠物被动池 ----
    function drawSkill() {
      clearAll();
      killModal();

      var d = API.bbDetail(curBB);
      if (!d) {
        holder.appendChild(el('div', 'zs2f-sub', '这只读不出来'));
        return;
      }

      var g0 = el('div', 'zs2f-group');
      g0.appendChild(ctrlRow('技能点', d.learn, function (n) {
        var v = API.bbSetPoint(curBB, n);
        if (v === null) { toast('改不动'); return null; }
        if (Number(n) > 19) { toast('最多 19，再高游戏会把被动清空'); }
        else { toast('技能点 → ' + v); }
        return v;
      }, function (v) { return v + ' 点'; }));
      holder.appendChild(g0);

      // ---- 核心技能：天生的，不给删 ----
      if (d.core.length) {
        var g1 = el('div', 'zs2f-group');
        g1.appendChild(el('div', 'zs2f-et', '核心技能'));
        d.core.forEach(function (s) { g1.appendChild(skillRow(s, false, true)); });
        holder.appendChild(g1);
      }

      // ---- 已学被动：能扔 ----
      var g2 = el('div', 'zs2f-group');
      g2.appendChild(el('div', 'zs2f-et', '被动' + (d.skills.length ? ' · ' + d.skills.length : '')));
      if (!d.skills.length) {
        g2.appendChild(el('div', 'zs2f-sub', '还没学被动'));
      }
      d.skills.forEach(function (s) { g2.appendChild(skillRow(s, true)); });
      holder.appendChild(g2);

      // ---- 学新的：只在宠物被动池里找 ----
      var g3 = el('div', 'zs2f-group');
      var sbox = el('div', 'zs2f-sbox');
      var search = el('input', 'zs2f-input');
      search.type = 'text';
      search.placeholder = '搜宠物被动';
      search.autocomplete = 'off';
      var sClear = el('div', 'zs2f-sclear');
      sClear.innerHTML =
        '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
          '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
        '</svg>';
      sClear.style.display = 'none';
      sbox.appendChild(search);
      sbox.appendChild(sClear);
      g3.appendChild(sbox);

      // 品质分类跟角色页同一套档位
      var chips = el('div', 'zs2f-chips');
      var CHIP_QUAL = [[0, '全部'], [2, '优秀'], [3, '精良'], [4, '史诗'], [5, '神话'], [8, '不朽']];
      var useQual = 0;
      function markChips() {
        for (var ci = 0; ci < chips.children.length; ci++) {
          chips.children[ci].className = 'zs2f-chip' + (CHIP_QUAL[ci][0] === useQual ? ' on' : '');
        }
      }
      CHIP_QUAL.forEach(function (pair) {
        var c = el('div', 'zs2f-chip' + (useQual === pair[0] ? ' on' : ''), pair[1]);
        c.addEventListener('click', function () { useQual = pair[0]; markChips(); refill(); });
        chips.appendChild(c);
      });
      g3.appendChild(chips);
      g3.appendChild(el('div', 'zs2f-note', '已经学过的被动不会出现在下面'));

      var hitBox = el('div');
      g3.appendChild(hitBox);
      holder.appendChild(g3);

      var haveIds = d.skills.map(function (s) { return s.id; });
      var kw = '';

      function refill() {
        while (hitBox.firstChild) { hitBox.removeChild(hitBox.firstChild); }
        var rows = API.bbSkillPool(kw, kw ? 80 : 0, haveIds, useQual);
        if (!rows.length) {
          hitBox.appendChild(el('div', 'zs2f-sub',
            kw ? '没搜到' : (useQual ? '这个品质没有能学的被动' : '宠物被动都学完了')));
          return;
        }
        rows.forEach(function (s) {
          var r = skillRow(s, false);
          var go = el('button', 'zs2f-btn', '学');
          go.style.flex = '0 0 auto';
          go.style.height = '24px';
          go.style.padding = '0 10px';
          go.style.fontSize = '11px';
          go.addEventListener('click', function (ev) {
            ev.stopPropagation();
            var ok = API.bbLearn(curBB, s.id);
            if (ok === null) { toast('改不动'); return; }
            if (!ok) { toast('已经有了'); return; }
            toast('学了 ' + s.name);
            redraw();
          });
          r.querySelector('.zs2f-l1').appendChild(go);
          hitBox.appendChild(r);
        });
      }

      search.addEventListener('input', function () {
        kw = search.value;
        sClear.style.display = kw ? 'flex' : 'none';
        refill();
      });
      sClear.addEventListener('click', function () {
        search.value = '';
        kw = '';
        sClear.style.display = 'none';
        refill();
        try { search.focus(); } catch (e) {}
      });

      refill();
    }

    // ---- 装备页：宝宝职业 101 就 3 个槽，武器(etype1) / 盔甲(etype4) / 宝物(etype11) ----
    // 这块 PC 那边还没做，是按引擎 equipSlots() 推的。候选清单不按 canEquip 过滤，
    // 不然宝宝职业只认 wtypeId 14 的武器，武器槽永远空
    function drawEquip() {
      clearAll();
      killModal();

      var eqs = API.actorEquips(curBB) || [];
      var g = el('div', 'zs2f-group');

      eqs.forEach(function (e) {
        var r = el('div', 'zs2f-eq');
        r.appendChild(el('div', 'sk', EQUIP_NAMES[e.etype - 1] || ('槽' + (e.slot + 1))));
        r.appendChild(el('div', 'nm' + (e.name ? '' : ' empty'), e.name || '空'));
        r.addEventListener('click', function () { openEquipModal(e); });
        g.appendChild(r);
      });
      holder.appendChild(g);

      var worn = 0;
      eqs.forEach(function (e) { if (e.name) { worn++; } });
      if (!worn) {
        holder.appendChild(el('div', 'zs2f-sub', '点有装备的槽可以改属性'));
      }
    }

    function openEquipModal(slotInfo) {
      killModal();

      var d = API.equipDetail(curBB, slotInfo.slot);
      if (!d) { toast('这一格读不出来'); return; }

      var box = el('div', 'zs2f-modal');
      // 面板里的点击别透到游戏
      box.addEventListener('click', function (ev) { ev.stopPropagation(); });

      var hd = el('div', 'mh');
      hd.appendChild(el('div', 'mt', d.empty ? '空着' : d.name));
      hd.appendChild(el('div', 'ms', EQUIP_NAMES[slotInfo.etype - 1] || ('槽' + (slotInfo.slot + 1))));

      var x = el('button', 'mx');
      x.innerHTML =
        '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
          '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/>' +
        '</svg>';
      x.addEventListener('click', function () { killModal(); });
      hd.appendChild(x);
      box.appendChild(hd);

      var bd = el('div', 'mb');
      box.appendChild(bd);

      if (!d.empty) {
        // 每项一行，输入框里就是当前值，左边不再挂重复的金色数字
        PARAM_NAMES.forEach(function (nm, i) {
          bd.appendChild(ctrlRow(nm, Number(d.params[i] || 0), function (v) {
            var got = API.setEquipParam(curBB, slotInfo.slot, i, v);
            if (got === null) { toast('改不动'); return null; }
            toast(nm + ' → ' + got);
            return got;
          }, null, true));
        });

        var slotRow = ctrlRow('强化槽数', d.slots, function (v) {
          if (v < 0) { toast('不能是负数'); return null; }
          var got = API.setEquipSlots(curBB, slotInfo.slot, v);
          if (got === null) { toast('改不动'); return null; }
          toast('强化槽 → ' + got);
          return got;
        }, null, true);
        slotRow.style.marginTop = '4px';
        slotRow.style.borderTop = '1px solid rgba(255,255,255,.045)';
        slotRow.style.paddingTop = '4px';
        bd.appendChild(slotRow);

        var txt = [];
        if (d.desc) { txt.push(d.desc); }
        if (d.effects && d.effects.length) { txt.push(d.effects.join(' · ')); }
        if (txt.length) { bd.appendChild(el('div', 'desc', txt.join('\n'))); }
      } else {
        bd.appendChild(el('div', 'sect', '空槽'));
        bd.appendChild(el('div', 'zs2f-sub', '空槽没有属性可改，去物品页发装备'));
      }

      drawer.appendChild(box);
    }

    function switchTab(k) {
      mode = k;
      tabAttr.classList.toggle('on', k === 'attr');
      tabSkill.classList.toggle('on', k === 'skill');
      tabEquip.classList.toggle('on', k === 'equip');
      redraw();
    }

    tabAttr.addEventListener('click', function () { switchTab('attr'); });
    tabSkill.addEventListener('click', function () { switchTab('skill'); });
    tabEquip.addEventListener('click', function () { switchTab('equip'); });

    sel.addEventListener('change', function () {
      curBB = Number(sel.value);
      redraw();
    });

    redraw();
  }

  function renderMap() {
    var info = API.mapInfo();
    if (!info) {
      bodyEl.appendChild(el('div', 'zs2f-sub', '现在不在游戏地图里（菜单 / 战斗中），回到地图再刷新一次。'));
      return;
    }

    function killModal() {
      var old = drawer.querySelector('.zs2f-modal');
      if (old && old.parentNode) { old.parentNode.removeChild(old); }
    }

    // ---- 当前位置：地名 / id / 坐标 / 刷新挤一行 ----
    var g0 = el('div', 'zs2f-group');
    var head = el('div', 'zs2f-mhead');
    head.appendChild(el('div', 'nm', info.mapName || '未知地图'));
    head.appendChild(el('div', 'mid', 'id ' + info.mapId));
    var posEl = el('div', 'pos', info.px + ',' + info.py);
    head.appendChild(posEl);
    var rf = el('button', 'zs2f-go', '刷新');
    rf.addEventListener('click', function () { render(); });
    head.appendChild(rf);
    g0.appendChild(head);
    bodyEl.appendChild(g0);

    // 站桩时也要跟着走动更新，省得一直点刷新
    mapTimer = setInterval(function () {
      var P = API.playerRef();
      if (!P) { return; }
      posEl.textContent = P.x + ',' + P.y;
    }, 1200);

    // ---- 跳转：地图 / X / Y + 跳 ----
    var g1 = el('div', 'zs2f-group');
    g1.appendChild(el('div', 'zs2f-et', '跳转'));

    // 地图编号和坐标就用普通输入框，不带那两根上下小箭头
    function mkNum(v, w) {
      var i = el('input', 'zs2f-mini');
      i.type = 'text';
      i.setAttribute('inputmode', 'numeric');
      i.value = String(v);
      i.style.width = w + 'px';
      // 改成 text 之后浏览器不管过滤了，自己剔非数字
      i.addEventListener('input', function () {
        var s = i.value.replace(/[^\d]/g, '');
        if (s !== i.value) { i.value = s; }
      });
      return i;
    }

    var mIn = mkNum(info.mapId, 54);
    var xIn = mkNum(info.px, 46);
    var yIn = mkNum(info.py, 46);

    var line = el('div', 'zs2f-goline');
    line.appendChild(el('div', 'lab', '地图'));
    line.appendChild(mIn);
    line.appendChild(el('div', 'lab', 'X'));
    line.appendChild(xIn);
    line.appendChild(el('div', 'lab', 'Y'));
    line.appendChild(yIn);

    var go = el('button', 'zs2f-btn', '跳');
    go.style.height = '28px';
    go.style.padding = '0 12px';
    go.style.fontSize = '12px';
    go.style.marginLeft = 'auto';
    go.style.flex = '0 0 auto';
    go.addEventListener('click', function () {
      var r = API.mapGoto(mIn.value, xIn.value, yIn.value);
      if (r.err) { toast(r.err); return; }
      toast('预约到地图 ' + mIn.value + '，落地 (' + r.landX + ',' + r.landY + ')');
      // reserveTransfer 是预约，等它真切完图再重拉一次表
      setTimeout(function () { render(); }, 1600);
    });
    line.appendChild(go);
    g1.appendChild(line);
    bodyEl.appendChild(g1);

    // ---- 事件列表 + 搜索 ----
    var g2 = el('div', 'zs2f-group');
    g2.appendChild(el('div', 'zs2f-et', '事件 · ' + info.events.length));

    var sbox = el('div', 'zs2f-sbox');
    var search = el('input', 'zs2f-input');
    search.type = 'text';
    search.placeholder = '搜事件名 / 立绘';
    search.autocomplete = 'off';
    var sClear = el('div', 'zs2f-sclear');
    sClear.innerHTML =
      '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
        '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
      '</svg>';
    sClear.style.display = 'none';
    sbox.appendChild(search);
    sbox.appendChild(sClear);
    g2.appendChild(sbox);

    var listBox = el('div');
    g2.appendChild(listBox);
    bodyEl.appendChild(g2);

    var kw = '';

    function fill() {
      while (listBox.firstChild) { listBox.removeChild(listBox.firstChild); }
      var q = String(kw).trim();
      var rows = q ? info.events.filter(function (e) {
        return e.name.indexOf(q) >= 0 || e.chara.indexOf(q) >= 0;
      }) : info.events;
      if (!rows.length) {
        listBox.appendChild(el('div', 'zs2f-sub', q ? '没搜到' : '这张图没有能点的事件'));
        return;
      }
      rows.forEach(function (e) {
        var r = el('div', 'zs2f-mrow');
        var l1 = el('div', 'l1');
        l1.appendChild(el('div', 'nm', e.name));
        l1.appendChild(el('div', 'pos', e.x + ',' + e.y));
        r.appendChild(l1);
        // 第二行小字：编号 · 触发方式 · 立绘名。
        // 以 ! 开头的是图块素材（!$Dungeon_Statue1 这种），不是人物立绘，不往这儿塞
        var m2 = ['#' + e.id];
        if (e.trigger >= 0) { m2.push(API.triggerName[e.trigger] || ('触发' + e.trigger)); }
        if (e.chara && e.chara.charAt(0) !== '!') { m2.push(e.chara); }
        r.appendChild(el('div', 'm2', m2.join(' · ')));
        r.addEventListener('click', function () { openEvent(e); });
        listBox.appendChild(r);
      });
    }

    function openEvent(e) {
      var d = API.eventDetail(e.id);
      if (!d) { toast('这个事件读不出来'); return; }
      killModal();

      var m = el('div', 'zs2f-modal');
      m.style.top = '50px';

      var h = el('div', 'mh');
      h.appendChild(el('div', 'mt', d.name || '(未命名)'));
      h.appendChild(el('div', 'ms', '#' + d.id + ' @ ' + d.x + ',' + d.y));

      var jp = el('button', 'zs2f-mjump', '跳到这儿');
      jp.addEventListener('click', function (ev) {
        ev.stopPropagation();
        mIn.value = String(info.mapId);
        xIn.value = String(d.x);
        yIn.value = String(d.y);
        var r = API.mapGoto(info.mapId, d.x, d.y);
        if (r.err) { toast(r.err); return; }
        killModal();
        toast('落地 (' + r.landX + ',' + r.landY + ')');
        setTimeout(function () { render(); }, 1600);
      });
      h.appendChild(jp);

      var mx = el('button', 'mx');
      mx.setAttribute('aria-label', '关闭');
      mx.innerHTML =
        '<svg viewBox="0 0 12 12" fill="none" aria-hidden="true">' +
          '<path d="M3 3 L9 9 M9 3 L3 9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>' +
        '</svg>';
      mx.addEventListener('click', function () { killModal(); });
      h.appendChild(mx);
      m.appendChild(h);

      var b = el('div', 'mb');
      d.pages.forEach(function (pg, i) {
        b.appendChild(el('div', 'zs2f-cmd sec',
          '第 ' + (i + 1) + ' 页 · ' + (API.triggerName[pg.trigger] || ('触发' + pg.trigger)) +
          ' · 条件：' + API.condText(pg.cond)));
        if (!pg.list.length) {
          b.appendChild(el('div', 'zs2f-cmd dim', '（这一页没有指令）'));
          return;
        }
        pg.list.forEach(function (c) {
          var ln = API.cmdLine(c.code, c.params, c.indent);
          var n = el('div', 'zs2f-cmd ' + ln.k);
          // 缩进用空格，复制出去还带着层级
          n.textContent = new Array(ln.ind * 2 + 1).join(' ') + ln.t;
          b.appendChild(n);
        });
      });
      m.appendChild(b);
      drawer.appendChild(m);
    }

    search.addEventListener('input', function () {
      kw = search.value;
      sClear.style.display = kw ? 'flex' : 'none';
      fill();
    });
    sClear.addEventListener('click', function () {
      search.value = '';
      kw = '';
      sClear.style.display = 'none';
      fill();
      try { search.focus(); } catch (e) {}
    });

    fill();
  }

  function renderStub(name) {
    bodyEl.appendChild(el('div', 'zs2f-sub', name + '页还在做，先放个位置。'));
  }

  var PAGES = {
    home:  renderHome,
    item:  renderItem,
    actor: renderActor,
    baby:  renderBaby,
    map:   renderMap
  };

  function fmt(n) {
    return String(Math.floor(Number(n) || 0)).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  }

  function render() {
    // 换页先把上一页留下的轮询掐掉，地图页会自己重新起一个
    if (mapTimer) { clearInterval(mapTimer); mapTimer = null; }
    // 清空内容区。标题不带进面板了，页签本身就说明了在哪一页
    while (bodyEl.firstChild) { bodyEl.removeChild(bodyEl.firstChild); }

    var fn = PAGES[current];
    if (fn) { fn(); }
  }

  function select(key) {
    current = key;
    var items = nav.querySelectorAll('.m');
    for (var i = 0; i < items.length; i++) {
      items[i].classList.toggle('on', items[i].dataset.key === key);
    }
    var m = null;
    for (var j = 0; j < MENUS.length; j++) { if (MENUS[j].key === key) { m = MENUS[j]; } }
    titleEl.textContent = m ? m.label : key;
    render();
  }

  /* ===================== 开合 ===================== */

  function placeBall() {
    var w = ball.offsetWidth || BALL_SIZE;
    var x;
    if (side === 'left') {
      x = tucked ? -w / 2 : EDGE;
    } else {
      x = tucked ? (window.innerWidth - w / 2) : (window.innerWidth - w - EDGE);
    }
    ball.style.left = x + 'px';
    ball.classList.toggle('zs2f-tucked', tucked);
  }

  function show() {
    isOpen = true;
    tucked = false;
    placeBall();
    render();
    drawer.classList.add('on');
    // 面板开着的时候球让位，关掉靠右上角那个叉
    ball.classList.add('zs2f-hide');
  }

  function close() {
    isOpen = false;
    drawer.classList.remove('on');
    ball.classList.remove('zs2f-hide');
    tucked = true;
    placeBall();
  }

  function toggle() {
    if (isOpen) { close(); } else { show(); }
  }

  /* ===================== 构建 ===================== */

  function makeBall() {
    ball = document.createElement('div');
    ball.id = 'zs2f-ball';
    ball.innerHTML =
      '<svg width="26" height="26" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
        '<path d="M13.2 3.6 L20.4 10.8 L18 13.2 L10.8 6 Z" ' +
          'stroke="#F5C542" stroke-width="1.5" stroke-linejoin="round"/>' +
        '<path d="M11.9 6.9 L4.4 14.4 V17.6 H7.6 L15.1 10.1" ' +
          'stroke="#F5C542" stroke-width="1.5" stroke-linejoin="round" stroke-linecap="round"/>' +
      '</svg>';
  }

  function makeDrawer() {
    drawer = document.createElement('div');
    drawer.id = 'zs2f-drawer';

    nav = document.createElement('div');
    nav.id = 'zs2f-nav';
    MENUS.forEach(function (m, i) {
      var item = el('div', 'm' + (i === 0 ? ' on' : ''));
      item.dataset.key = m.key;
      var dot = el('span', 'dot');
      var txt = el('span', null, m.label);
      item.appendChild(dot);
      item.appendChild(txt);
      item.addEventListener('click', function () { select(m.key); });
      nav.appendChild(item);
    });

    bodyEl = document.createElement('div');
    bodyEl.id = 'zs2f-body';

    titleEl = document.createElement('div');
    titleEl.id = 'zs2f-title';
    titleEl.textContent = '常用';

    toastEl = el('div', 'zs2f-toast');

    // 叉挂抽屉上，不跟内容一起滚
    var xBtn = el('div', 'zs2f-x');
    xBtn.id = 'zs2f-x';
    xBtn.innerHTML =
      '<svg viewBox="0 0 14 14" fill="none" aria-hidden="true">' +
        '<path d="M2.6 2.6 L11.4 11.4 M11.4 2.6 L2.6 11.4" ' +
          'stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/>' +
      '</svg>';
    xBtn.addEventListener('click', function () { close(); });

    drawer.appendChild(nav);
    drawer.appendChild(bodyEl);
    drawer.appendChild(xBtn);
    drawer.appendChild(toastEl);
  }

  function blockEvents(node) {
    var types = [
      'pointerdown', 'pointermove', 'pointerup', 'pointercancel',
      'touchstart', 'touchmove', 'touchend',
      'mousedown', 'mousemove', 'mouseup',
      'click', 'dblclick', 'wheel'
    ];
    types.forEach(function (t) {
      node.addEventListener(t, function (e) { e.stopPropagation(); }, { passive: false });
    });
  }

  function bindBall() {
    var drag = { on: false, moved: false, sx: 0, sy: 0, ox: 0, oy: 0 };

    ball.addEventListener('pointerdown', function (e) {
      drag.on = true;
      drag.moved = false;
      drag.sx = e.clientX;
      drag.sy = e.clientY;
      if (tucked) { tucked = false; placeBall(); }
      var r = ball.getBoundingClientRect();
      drag.ox = r.left;
      drag.oy = r.top;
      ball.classList.add('zs2f-down');
      try { ball.setPointerCapture(e.pointerId); } catch (err) {}
    });

    ball.addEventListener('pointermove', function (e) {
      if (!drag.on) { return; }
      var dx = e.clientX - drag.sx;
      var dy = e.clientY - drag.sy;
      if (Math.abs(dx) > 6 || Math.abs(dy) > 6) { drag.moved = true; }
      var w = ball.offsetWidth;
      var h = ball.offsetHeight;
      var x = Math.max(-w + 12, Math.min(window.innerWidth - 12, drag.ox + dx));
      var y = Math.max(6, Math.min(window.innerHeight - h - 6, drag.oy + dy));
      ball.style.left = x + 'px';
      ball.style.top = y + 'px';
    });

    ball.addEventListener('pointerup', function () {
      if (!drag.on) { return; }
      drag.on = false;
      ball.classList.remove('zs2f-down');

      if (!drag.moved) {
        var r0 = ball.getBoundingClientRect();
        side = (r0.left + r0.width / 2 >= window.innerWidth / 2) ? 'right' : 'left';
        toggle();
        return;
      }

      var r = ball.getBoundingClientRect();
      side = (r.left + r.width / 2 < window.innerWidth / 2) ? 'left' : 'right';
      tucked = !isOpen;
      placeBall();
    });

    ball.addEventListener('pointercancel', function () {
      drag.on = false;
      ball.classList.remove('zs2f-down');
      if (!isOpen) { tucked = true; placeBall(); }
    });
  }

  // 把 $gameSystem 逮住。这货是闭包里的私有变量，名字取不到，
  // 只能在游戏 new 它（initialize）或存档读档的时候，把 this 记下来
  function hookGameSystem() {
    var C = window.Game_System;
    if (!C || !C.prototype) { return false; }
    if (C.prototype.__zs2fGsHooked) { return true; }
    C.prototype.__zs2fGsHooked = 1;

    var init = C.prototype.initialize;
    if (typeof init === 'function') {
      C.prototype.initialize = function () {
        window.__zs2fGs = this;
        return init.apply(this, arguments);
      };
    }

    // 存档、读档再各补一道，别的时机撞上也能抓到
    ['onBeforeSave', 'onAfterLoad'].forEach(function (m) {
      var orig = C.prototype[m];
      if (typeof orig !== 'function') { return; }
      C.prototype[m] = function () {
        window.__zs2fGs = this;
        return orig.apply(this, arguments);
      };
    });

    return true;
  }

  // 把要动手脚的那批函数一次装好，装过就留标记跳过
  // 角色类、队伍类从现成实例上取；敌人类只能等进战斗，见 hookEnemyClass
  function installHooks() {
    var p = API.party();

    var ActorCls = null;
    try {
      var ms = p && p.members ? p.members() : null;
      if (ms && ms.length) { ActorCls = ms[0].constructor; }
    } catch (e) {}

    // 全队无敌：掉血请求直接吞掉
    if (ActorCls && ActorCls.prototype && !ActorCls.prototype.__zs2fInv) {
      var gainHp = ActorCls.prototype.gainHp;
      if (typeof gainHp === 'function') {
        ActorCls.prototype.gainHp = function (v) {
          if (CH.invincible && this.isActor && this.isActor() && v < 0) { return; }
          return gainHp.apply(this, arguments);
        };
        ActorCls.prototype.__zs2fInv = 1;
      }
    }

    // 经验倍率：只放正数，掉经验照原样
    if (ActorCls && ActorCls.prototype && !ActorCls.prototype.__zs2fExp) {
      var gainExp = ActorCls.prototype.gainExp;
      if (typeof gainExp === 'function') {
        ActorCls.prototype.gainExp = function (v) {
          var n = Number(v) || 0;
          if (RATE.on && n > 0 && RATE.exp !== 1) { n = Math.round(n * RATE.exp); }
          return gainExp.call(this, n);
        };
        ActorCls.prototype.__zs2fExp = 1;
      }
    }

    // 免 MP / 免 TP：在角色原型上面两层，那儿才是管技能消耗的基类
    if (ActorCls && ActorCls.prototype) {
      var base = Object.getPrototypeOf(Object.getPrototypeOf(ActorCls.prototype));
      if (base && typeof base.paySkillCost === 'function' && !base.__zs2fCost) {
        var pay = base.paySkillCost;
        base.paySkillCost = function (skill) {
          if (this.isActor && this.isActor()) {
            if (CH.noMp && CH.noTp) { return; }
            if (CH.noMp) { this._tp -= this.skillTpCost(skill); return; }
            if (CH.noTp) { this._mp -= this.skillMpCost(skill); return; }
          }
          return pay.apply(this, arguments);
        };
        base.__zs2fCost = 1;
      }
      if (base && typeof base.canPaySkillCost === 'function' && !base.__zs2fCostCan) {
        var canPay = base.canPaySkillCost;
        base.canPaySkillCost = function (skill) {
          if (this.isActor && this.isActor()) {
            if (CH.noMp && CH.noTp) { return true; }
            if (CH.noMp) { return this._tp >= this.skillTpCost(skill); }
            if (CH.noTp) { return this._mp >= this.skillMpCost(skill); }
          }
          return canPay.apply(this, arguments);
        };
        base.__zs2fCostCan = 1;
      }
    }

    // 金钱倍率：走队伍的 gainGold
    if (p && p.constructor && p.constructor.prototype && !p.constructor.prototype.__zs2fGold) {
      var gainGold = p.constructor.prototype.gainGold;
      if (typeof gainGold === 'function') {
        p.constructor.prototype.gainGold = function (amount) {
          var n = Number(amount) || 0;
          if (RATE.on && n > 0 && RATE.gold !== 1) { n = Math.round(n * RATE.gold); }
          return gainGold.call(this, n);
        };
        p.constructor.prototype.__zs2fGold = 1;
      }
    }

    // 不遇敌
    var PC = window.Game_Player;
    if (PC && PC.prototype && typeof PC.prototype.canEncounter === 'function' && !PC.prototype.__zs2fNoEnc) {
      var canEnc = PC.prototype.canEncounter;
      PC.prototype.canEncounter = function (v) {
        if (CH.noEncounter) { return false; }
        return canEnc.apply(this, arguments);
      };
      PC.prototype.__zs2fNoEnc = 1;
    }

    // 移速、穿墙：只认玩家自己，别把 NPC 和事件一起动了
    // isPlayer() 这版被混淆掉了（实测玩家身上根本没这个函数），用类判断最保险
    var CBC = window.Game_CharacterBase;
    var PlayerClass = window.Game_Player;

    function isPlayerChar(c) {
      if (!PlayerClass) { return false; }
      try { return c instanceof PlayerClass; } catch (e) { return false; }
    }

    if (CBC && CBC.prototype) {
      var cb = CBC.prototype;

      if (typeof cb.realMoveSpeed === 'function' && !cb.__zs2fSpd) {
        var realSpd = cb.realMoveSpeed;
        cb.realMoveSpeed = function () {
          var v = realSpd.apply(this, arguments);
          if (CH.speed && isPlayerChar(this)) { return v + 1; }
          return v;
        };
        cb.__zs2fSpd = 1;
      }

      if (typeof cb.isThrough === 'function' && !cb.__zs2fThru) {
        var isThru = cb.isThrough;
        cb.isThrough = function () {
          if (CH.through && isPlayerChar(this)) { return true; }
          return isThru.apply(this, arguments);
        };
        cb.__zs2fThru = 1;
      }
    }

    // 游戏速度：场景基类每帧多跑几遍，渲染还是 60 帧
    var SceneBase = window.Scene_Map ? Object.getPrototypeOf(window.Scene_Map.prototype).constructor : null;
    if (SceneBase && SceneBase.prototype && typeof SceneBase.prototype.update === 'function' && !SceneBase.prototype.__zs2fRate) {
      var upd = SceneBase.prototype.update;
      SceneBase.prototype.update = function () {
        var r = upd.apply(this, arguments);
        // 速度每帧从 window 上取，面板重载过也能对上（闭包里那个数字可能已经旧了）
        var rate = Number(window.__zs2sRate) || 1;
        for (var i = 1; i < rate; i++) {
          // 同一帧别让确认键触发两次，方向键按住照样生效
          try { window.Input._latestButton = null; } catch (e) {}
          upd.apply(this, arguments);
        }
        // 顺手盯着战斗精灵表，一进战斗就把敌人类逮住
        if (this._spriteset && this._spriteset._enemySprites) {
          window.__zs2fBattleSpriteset = this._spriteset;
          hookEnemyClass();
          // 必现 / 必金 / 变异三样一起走这一遍补，单独调谁都会漏
          if (CH.babyAlways || CH.goldBaby || CH.babyMutate) { paintBabyFlags(this._spriteset); }
        } else {
          window.__zs2fBattleSpriteset = null;
        }
        return r;
      };
      SceneBase.prototype.__zs2fRate = 1;
    }

    // 面板重载过一次的话，CH 是 window 上捡回来的，开关还亮着但定时器没了，
    // 这里补起。本身幂等，重复调用不会起两个
    if (CH.gachaFaithful) { startGacha(); }
  }

  // 敌人类没有全局名，只能从战斗里第一个敌人的 constructor 上取
  function hookEnemyClass() {
    var sp = window.__zs2fBattleSpriteset;
    if (!sp || !sp._enemySprites) { return; }
    var e = null;
    for (var i = 0; i < sp._enemySprites.length; i++) {
      var s = sp._enemySprites[i];
      if (s && s._battler) { e = s._battler; break; }
    }
    if (!e) { return; }
    var EC = e.constructor;
    // 版本号当标记：逻辑改过就把版本抬一级，老页面里不用刷也能重装
    var ENEMY_HOOK_VER = 'v2';
    if (!EC || !EC.prototype || EC.prototype.__zs2fEnemy === ENEMY_HOOK_VER) { return; }
    EC.prototype.__zs2fEnemy = ENEMY_HOOK_VER;

    // 一击必杀：把掉血量直接拉到满血那么多
    // 这游戏装了 Olivia 的 BattleImpact，gainHp 被它包过一层，所以只能改传进去的数
    var gainHp = EC.prototype.gainHp;
    if (typeof gainHp === 'function') {
      EC.prototype.gainHp = function (v) {
        var n = Number(v) || 0;
        if (CH.oneHit && n < 0) { n = -this.mhp; }
        return gainHp.call(this, n);
      };
    }

    // 掉落：稀有改 100% + 件数倍率，两条必须链在一起，不能互相覆盖
    var dropItems = EC.prototype.makeDropItems;
    if (typeof dropItems === 'function') {
      EC.prototype.makeDropItems = function () {
        var list;
        if (CH.bestDrop) {
          var all = (this.enemy && this.enemy().dropItems) || [];
          var candidates = all.filter(function (d) { return d.kind >= 1; });
          if (!candidates.length) { return []; }
          var max = 0;
          candidates.forEach(function (d) { if (d.denominator > max) { max = d.denominator; } });
          var saved = all.map(function (d) { return d.denominator; });
          all.forEach(function (d) { if (d.kind >= 1 && d.denominator === max) { d.denominator = 1; } });
          try { list = dropItems.apply(this, arguments); }
          finally { all.forEach(function (d, i) { d.denominator = saved[i]; }); }
        } else {
          list = dropItems.apply(this, arguments);
        }

        var n = Math.round(RATE.drop);
        if (RATE.on && n > 1 && list && list.length) {
          var out = [];
          for (var i = 0; i < list.length; i++) {
            for (var k = 0; k < n; k++) { out.push(list[i]); }
          }
          return out;
        }
        return list;
      };
    }

    // 宝宝必现 + 必金：都必须赶在 setup 里定
    // 战斗光效是精灵创建时读 isFlash 的（金=Particles、银=Command_4），事后改字段看不到金光
    // 捕捉成功时 CopyBaoBao 会把 isFlash 复制给新宝宝，所以这里定成金，抓到的就是金
    // 只写字段，不动原函数，免得踩它那几个 SceneManager.exit 的防篡改检查
    var setup = EC.prototype.setup;
    if (typeof setup === 'function') {
      EC.prototype.setup = function () {
        var r = setup.apply(this, arguments);
        try {
          var en = this.enemy ? this.enemy() : null;
          var canBB = en && en.note && en.note.indexOf('<BBData:') >= 0;
          if (canBB) {
            if (CH.babyAlways) { this._canCatch = true; }
            if (CH.goldBaby && this._canCatch) { this.isFlash = '金'; }
            // 变异只看 _battlerHue 是不是 0，把 huePlugins 写成非 0 就成立。
            // 具体染成什么颜色交给游戏自己渲染，工具不挑色（PC 那边也是这么定的）
            if (CH.babyMutate && this._canCatch) { this.huePlugins = MUTATE_HUE; }
          }
        } catch (e) {}
        return r;
      };
    }
  }

  // 变异用的色相角。非 0 就算变异，45 是 PC 一直在用的那个值
  var MUTATE_HUE = 45;

  // 必现、必金、变异这三样其实都压在 _canCatch 上，而变异写进去之后
  // 游戏那边会把 _canCatch 重置掉 —— 一重置必金也跟着废（金的第一道门也是它）。
  // 所以 setup 里写一次不够，进战斗后每帧按顺序重压一遍：
  // 先保证能抓，再补金，最后补色相。三样互不依赖时序，谁被重置下一帧就回来
  function paintBabyFlags(sp) {
    if (!sp || !sp._enemySprites) { return; }

    if (CH.babyAlways) {
      sp._enemySprites.forEach(function (s) {
        var b = s && s._battler;
        if (!b) { return; }
        if (b._canCatch !== true) { b._canCatch = true; }
      });
    }

    if (CH.goldBaby) { refreshGoldAura(sp); }

    if (CH.babyMutate) {
      sp._enemySprites.forEach(function (s) {
        var b = s && s._battler;
        if (!b || !b._canCatch) { return; }
        if (Number(b.huePlugins) === MUTATE_HUE) { return; }
        b.huePlugins = MUTATE_HUE;
      });
    }
  }

  // 宝宝必金：光效参数是精灵创建时读 isFlash 定下的，晚写只能改数据改不了画面
  // 所以只要怪能抓、但光效还不是 Particles，就把字段补成金并重载精灵光效
  // 重载成功后 aura_effect[1] 就是 Particles，条件不成立，不会每帧重复加载
  function refreshGoldAura(sp) {
    if (!sp || !sp._enemySprites) { return; }
    sp._enemySprites.forEach(function (s) {
      var b = s && s._battler;
      if (!b || !b._canCatch) { return; }
      var plane = s.aura_plane_b;
      var okAura = !plane || !plane.aura_effect || plane.aura_effect[1] === 'Particles';
      if (b.isFlash === '金' && okAura) { return; }
      b.isFlash = '金';
      try { if (plane && plane.loadFiles) { plane.loadFiles(s); } } catch (e) {}
    });
  }

  /* ---- 抽卡保底 ----
   * 泰文、泰勒那两个三选一窗口，三个候选的角色 id 就摆在窗口的 _data 里，
   * 画面和最后入队读的是同一份，所以改 _data 等于同时改了显示和结果。
   * 三个 Sprite_WinBattler 只是副本，改它没用，窗口一 refresh 就按 _data 设回去。
   * _reroll 是"还在闪"的开关，_index = -1 表示滚动中不接受选择，两样都得收拾干净，
   * 不然窗口会卡死在点不动的状态。鲍勃那套（AddActorMenuJG）三个一起买，不碰。
   */
  var gachaTimer = null;

  function actorQ(id) {
    var G = API.actors();
    var d = G && G._data && G._data[Number(id)];
    if (!d || !d.name) { return null; }
    var m = String(d.note || '').match(/<Actorquality:\s*(\d+)>/i);
    return m ? Number(m[1]) : 0;
  }

  function allActorIds() {
    var G = API.actors();
    var out = [];
    var data = (G && G._data) || [];
    for (var i = 1; i < data.length; i++) {
      if (data[i] && data[i].name) { out.push(i); }
    }
    return out;
  }

  // 从最高档往下找，第一个还有"没拥有"的档就是这次该保底的档。
  // 不朽抽完了自然会轮到神圣，不用单独写死
  function bestQPool() {
    var P = API.party();
    var owned = (P && P._actors) || [];
    for (var q = 6; q >= 1; q--) {
      var pool = allActorIds().filter(function (id) {
        return actorQ(id) === q && owned.indexOf(id) < 0;
      });
      if (pool.length) { return { q: q, pool: pool }; }
    }
    return null;
  }

  function fixGachaWindow(win) {
    if (!win._data || win._data.length !== 3) { return; }
    if (win.__zs2GachaDone) {
      // 接管过一次了，后面只负责别让它重新滚起来
      if (win._reroll) { win._reroll = false; }
      return;
    }
    win.__zs2GachaDone = 1;

    // 先把空槽换成合法角色，不换的话 refresh 出来就是黑块（$dataActors[0] 是 null）
    var all = allActorIds();
    for (var s = 0; s < 3; s++) {
      if (actorQ(win._data[s]) === null) {
        win._data[s] = all[Math.floor(Math.random() * all.length)];
      }
    }

    var best = bestQPool();
    if (best) {
      // 最高档只留一个，多出来的一律换成普通角色
      var others = all.filter(function (id) { return best.pool.indexOf(id) < 0; });
      var slots = [];
      for (var j = 0; j < 3; j++) {
        if (best.pool.indexOf(win._data[j]) >= 0) { slots.push(j); }
      }
      while (slots.length > 1) {
        win._data[slots.pop()] = others[Math.floor(Math.random() * others.length)];
      }
      // 一个都没有就随机塞一个，注意别塞成槽里已经有的
      if (!slots.length) {
        var left = best.pool.filter(function (id) { return win._data.indexOf(id) < 0; });
        if (left.length) {
          win._data[Math.floor(Math.random() * 3)] = left[Math.floor(Math.random() * left.length)];
        }
      }
    }

    win._reroll = false;
    try { if (win.refresh) { win.refresh(); } } catch (e) {}
    if (win._index < 0) {
      win._index = 0;
      if (typeof win.select === 'function') { win.select(0); }
    }
    win.active = true;
    if (typeof win.activate === 'function') { win.activate(); }
  }

  function scanGacha() {
    var SM = window.dataH3StQftI1iBc;
    var sc = SM && SM._scene;
    if (!sc) { return; }
    (function walk(node) {
      if (!node) { return; }
      try {
        var cn = node.constructor && node.constructor.name;
        // 只认泰勒、泰文。鲍勃是 Window_AddActorMenuJG，名字带 JG，不会被这两条匹配到
        if (cn === 'Window_AddActorMenu' || cn === 'Window_AddActorMenu2') {
          fixGachaWindow(node);
        }
        var kids = node.children;
        if (kids) { for (var i = 0; i < kids.length; i++) { walk(kids[i]); } }
      } catch (e) {}
    })(sc);
  }

  // 50ms 扫一次：游戏一秒才换一个人，压得住，也不至于卡
  function startGacha() {
    if (gachaTimer) { return true; }
    gachaTimer = setInterval(function () {
      try { scanGacha(); } catch (e) {}
    }, 50);
    return true;
  }

  function stopGacha() {
    if (gachaTimer) {
      clearInterval(gachaTimer);
      gachaTimer = null;
    }
  }

  // 面板可能比游戏脚本先跑，Game_System 这个类还没定义，所以得等一会儿再装
  function waitGameSystem() {
    if (hookGameSystem()) { return; }
    var tries = 0;
    var t = setInterval(function () {
      tries++;
      if (hookGameSystem() || tries > 1200) { clearInterval(t); }
    }, 50);
  }

  function boot() {
    injectStyle();
    makeBall();
    makeDrawer();
    document.body.appendChild(drawer);
    document.body.appendChild(ball);
    blockEvents(ball);
    blockEvents(drawer);
    bindBall();

    tucked = true;
    side = 'left';
    placeBall();
    render();
    waitGameSystem();

    // 游戏脚本可能还没起来，等角色类现身了再装钩子
    var hookTries = 0;
    var hookTimer = setInterval(function () {
      hookTries++;
      if (API.party() || hookTries > 1200) {
        clearInterval(hookTimer);
        installHooks();
      }
    }, 50);

    window.__zs2f = {
      show: show,
      close: close,
      toggle: toggle,
      goto: select,
      menus: MENUS,
      api: API,
      refresh: render
    };
  }

  if (document.body) {
    boot();
  } else {
    document.addEventListener('DOMContentLoaded', boot);
  }
})();

