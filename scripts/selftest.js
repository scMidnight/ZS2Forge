// 只读自检：把桥上的读命令挨个调一遍，看新版兼容情况
var out = [];
var OUT = "D:/dev/projects/ZS2Forge/ZS2Forge/bin/Debug/net10.0-windows/data/selftest.txt";
function L(s) { out.push(String(s)); }

function brief(v) {
  if (v === null || v === undefined) return "null";
  if (typeof v !== "object") return String(v);
  if (Array.isArray(v)) return "数组 " + v.length + " 项";
  var keys = Object.keys(v);
  var head = keys.slice(0, 6).map(function (k) {
    var x = v[k];
    var t = Array.isArray(x) ? "[" + x.length + "]" : (x && typeof x === "object" ? "{…}" : String(x));
    return k + "=" + t;
  }).join(", ");
  return "{" + head + (keys.length > 6 ? ", …共" + keys.length + "键" : "") + "}";
}

function test(name, args) {
  var t0 = Date.now();
  try {
    var r = H[name](args || {});
    L("ok   " + name + "  (" + (Date.now() - t0) + "ms)  " + brief(r));
  } catch (e) {
    L("FAIL " + name + "  → " + e.message);
  }
}

try {
  L("场景=" + (ZS.stage ? ZS.stage.constructor.name : "null"));
  L("");

  test("ping");
  test("gold.get");
  test("item.catalog");
  test("equip.bag");
  test("actor.roster");

  var id = 3;
  try { if ($gameParty && $gameParty._actors && $gameParty._actors.length) id = $gameParty._actors[0]; } catch (e) {}
  L("");
  L("（下面用角色 id=" + id + " 试）");
  test("actor.info", { id: id });
  test("actor.detail", { id: id });
  test("actor.skill.list", { id: id });
  // 这个命令必须带 index（0~7），之前漏了，跑出来是 FAIL
  test("actor.param.plus.get", { id: id, index: 0 });
  test("talent.state", { id: id });
  test("equip.detail", { id: id });

  L("");
  test("map.info");
  test("switch.list");
  test("var.list");
  test("save.slots");

  require("fs").writeFileSync(OUT, out.join("\n"), "utf8");
  "ok: selftest.txt (" + out.length + " 行)";
} catch (e) {
  try { require("fs").writeFileSync(OUT, out.join("\n") + "\nFATAL " + e.message, "utf8"); } catch (e2) {}
  "fail: " + e.message;
}
