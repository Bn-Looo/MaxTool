const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("Backend layout-state.json dual-backup RPCs and NoticeWindow live opacity refresh are wired", () => {
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const noticeSvc = read("src/MaxTool.App/MaxTool.App/NoticeService.cs");
  const noticeWin = read("src/MaxTool.App/MaxTool.App/NoticeWindow.cs");

  assert.ok(bridge.includes('case "loadUiLayoutBackup":') && bridge.includes('case "saveUiLayoutBackup":'), "WebUiBridge must expose loadUiLayoutBackup & saveUiLayoutBackup RPCs");
  assert.ok(bridge.includes('"layout-state.json"') && bridge.includes("IsAllowedUiLayoutBackupKey"), "WebUiBridge must persist whitelisted keys to layout-state.json");
  assert.ok(bridge.includes("uiCardOpacityPercent != _configState.UiCardOpacityPercent"), "WebUiBridge.SaveSettings must notify NoticeAppearanceChanged on opacity changes");
  assert.ok(noticeSvc.includes("ResolveNoticeOpacity") && noticeWin.includes("double opacity = double.NaN"), "NoticeService & NoticeWindow must derive and refresh live notice opacity");
});

test("Free-layout editor supports cross-row compact sub-item packing, dynamic empty-row collapse, and automatic disk backup hydration", () => {
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const u53 = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  const app = read("src/MaxTool.App/WebUI/app.js");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  assert.ok(editor.includes(".ac-linkage-right:not(.ac-hybrid-right)"), "power.boost selector must stay row-independent across cross-row moves");
  assert.ok(editor.includes("crossRowPack") && editor.includes("itemRow") && editor.includes("rowItems") && editor.includes("is-drop-row-slot"), "free-layout-editor must support cross-row compact sub-item packing");
  assert.ok(editor.includes("mt-row-packed-3") && editor.includes("data-charge-slim") || editor.includes("dataset.chargeSlim"), "free-layout-editor must track packed multi-item rows and slim battery card state");
  assert.ok(editor.includes("scheduleDiskBackup") && editor.includes("hydrateFromDiskBackupOnce") && editor.includes("saveUiLayoutBackup") && editor.includes("loadUiLayoutBackup"), "free-layout-editor must sync layout backup to disk and auto-hydrate on empty localStorage");
  assert.ok(app.includes("window.__maxtoolRpc = r_rpc") && u53.includes("scheduleDiskBackup"), "app.js and u53-home-layout.js must wire RPC and disk backup triggers");
  assert.ok(enUs.includes("松手并排塞入这一行") && enUs.includes("Release to pack into this row"), "en-US.js must translate cross-row packing labels");
});

test("Unified CSS fixes battery charge card layout, unbloats smart-fps slot, adapts light-mode popovers, and Dual IME scales key labels", () => {
  const css = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const gpIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");

  assert.ok(css.includes('[data-home-card="charge"][data-charge-slim="1"]') && css.includes("flex-direction: column !important;"), "Battery charge card must stack cleanly by default and form a gapless slim bar when short");
  assert.ok(css.includes('[data-home-card="power"] .ac-smart-fps-slot') && css.includes("width: fit-content !important;"), "Smart-FPS slot must hug its button without a bloated empty box");
  assert.ok(css.includes('body[data-tone="light"] .mt-free-add-menu') && css.includes('body[data-tone="light"] .mt-scale-pill'), "Light theme must style free-layout menus and pills with bright backgrounds");
  assert.ok(css.includes('[data-home-card="charge"]:not([hidden])') && css.includes('[data-home-card][hidden]'), "CSS must never override [hidden] on battery charge card or telemetry strip");
  assert.ok(touchIme.includes("body.maxtool-host .t9-key .main { font-size: calc("), "Touch IME keycap fonts must scale with --ime-font-scale");
  assert.ok(gpIme.includes("body.maxtool-host .gk { font-size: calc("), "Gamepad IME keycap fonts must scale with --ime-font-scale");
});

test("CPU boost stays single-row compact across row moves, sub-items support free corner scaling, and toolbox/enhance tile badges stay anchored to buttons", () => {
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const css = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");

  assert.ok(css.includes(".ac-linkage-right, .ac-stage-left") && css.includes("flex-direction: row !important;"), "All 6 compact power sub-items must enforce row-independent single-line inline-flex");
  assert.ok(css.includes(".ac-boost-inline .seg-btn") && css.includes("min-height: 22px !important;"), "CPU boost segmented buttons must stay compact on one line");
  assert.ok(css.includes(".ac-toolbox-card, .ac-enhance-card") && css.includes("body[data-theme] .mt-qam-tile-editable"), "All tile buttons (including toolbox & enhance) must set position:relative & overflow:visible so X badges stay on each button");
  assert.ok(editor.includes("subScales") && editor.includes("attachSubResizeHandle") && editor.includes("mt-sub-resize") && editor.includes("eco.steady"), "Sub-items and tile buttons must support per-item free scaling (60%-135%) and cover eco card rows");
});
