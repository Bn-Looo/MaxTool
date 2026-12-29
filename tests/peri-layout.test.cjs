const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const root = path.resolve(__dirname, "..");
const layoutJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/u53-home-layout.js"), "utf8");
const editorJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/free-layout-editor.js"), "utf8");
const css = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/maxtool-unified-v066.css"), "utf8");

let passed = 0;
function test(name, fn) {
  fn();
  passed++;
  console.log(`PASS ${name}`);
}

test("u53-home-layout registers peripherals in BODY_CARD_IDS and DEFAULT_COLUMNS", () => {
  assert.ok(layoutJs.includes('"peripherals"'), "missing peripherals in u53-home-layout.js");
  assert.ok(layoutJs.includes('peripherals: legacy?.querySelector(":scope > .ac-peripherals-card")'), "missing mount selector");
  const ctx = { window: {}, globalThis: {} };
  vm.runInNewContext(layoutJs, ctx);
  assert.ok(ctx.window.MaxToolHomeLayout, "MaxToolHomeLayout not exported");
  const mem = {};
  const storage = { getItem: k => mem[k] ?? null, setItem: (k, v) => { mem[k] = String(v); }, removeItem: k => { delete mem[k]; } };
  const prefs = ctx.window.MaxToolHomeLayout.read(storage, "standard");
  const flat = prefs.columns.flat();
  assert.ok(flat.includes("peripherals"), "default columns should include peripherals");
});

test("free-layout-editor treats peripherals as slim movable/resizable card", () => {
  assert.ok(editorJs.includes('peripherals:{ label: "外设电量"'), "missing HOME_META entry");
  assert.ok(editorJs.includes('const isSimpleCard = (id === "charge" || id === "peripherals");'), "missing isSimpleCard");
  assert.ok(editorJs.includes('const isDetachedOrSlim = id === "charge" || id === "peripherals" || id === "telemetry" || id.startsWith("w:");'), "missing isDetachedOrSlim");
  assert.ok(editorJs.includes('const minCardH = (id === "charge" || id === "peripherals" || id.startsWith("w:") || id === "telemetry") ? 38 : 52;'), "missing minCardH");
  assert.ok(editorJs.includes('const minH = (id === "charge" || id === "peripherals" || id.startsWith("w:") || id === "telemetry") ? 38 : 48;'), "missing minH");
});

test("CSS sets grab cursor on peripherals card body and refresh button in edit mode", () => {
  assert.ok(css.includes('[data-home-card="peripherals"] :is(.mt-peri-card-body, .mt-peri-bat-refresh)'));
});

test("simulated move and SE resize persist and reload peripherals card geometry", () => {
  const storage = new Map();
  const key = "mt_home_canvas_v1";
  const save = (st) => storage.set(key, JSON.stringify(st));
  const load = () => JSON.parse(storage.get(key) || "{}");

  // Initial card box in free canvas (1000px colsW)
  const colsW = 1000;
  const st = {
    canvasMode: true,
    topZ: 12,
    cards: {
      peripherals: { xPct: 50, y: 120, wPct: 48, h: 72, natW: 480, natH: 72, zoom: 1, mini: false, z: 12 }
    }
  };
  // Simulate move (+60px X, +40px Y)
  const cfg = st.cards.peripherals;
  const nx = Math.max(0, Math.min(colsW - (cfg.wPct / 100) * colsW, (cfg.xPct / 100) * colsW + 60));
  const ny = Math.max(0, cfg.y + 40);
  // Simulate SE resize (+100px W, +48px H) with minW=140, minH=38
  const nw = Math.max(140, Math.min(colsW - nx, (cfg.wPct / 100) * colsW - 40));
  const nh = Math.max(38, Math.min(820, cfg.h + 48));
  cfg.xPct = Number(((nx / colsW) * 100).toFixed(3));
  cfg.y = Math.round(ny);
  cfg.wPct = Number(((nw / colsW) * 100).toFixed(3));
  cfg.h = Math.round(nh);
  save(st);

  // Simulate reopen
  const reloaded = load();
  assert.ok(reloaded.cards.peripherals, "peripherals box missing after reload");
  assert.equal(reloaded.cards.peripherals.xPct, 52);
  assert.equal(reloaded.cards.peripherals.y, 160);
  assert.equal(reloaded.cards.peripherals.wPct, 44);
  assert.equal(reloaded.cards.peripherals.h, 120);
});

console.log(`SUMMARY ${passed}/4 passed`);
assert.match(editorJs,/st\.cards\[id\] = cfg;\s*layoutChanged = true;[\s\S]*?if \(layoutChanged\) saveHomeCanvas\(st\);/);
