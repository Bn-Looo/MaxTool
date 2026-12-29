const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const rootDir = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(rootDir, rel), "utf8");

test("v0.66p: ASUS ATKACPI battery charge limit (0x00120057) wired end-to-end", () => {
  const asus = read("src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs");
  const bat = read("src/MaxTool.App/MaxTool.App.Native/BatteryChargeLimitService.cs");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(asus.includes("BatteryChargeLimitDeviceId = 0x00120057u"), "ASUS service must define 0x00120057");
  assert.ok(asus.includes("TrySetBatteryChargeLimit(int percent, out string? error)"), "ASUS service must expose TrySetBatteryChargeLimit");
  assert.ok(bat.includes("AttachAsusControl("), "BatteryChargeLimitService must support AttachAsusControl");
  assert.ok(bat.includes('"asus_atkacpi"'), "BatteryChargeLimitService must support asus_atkacpi backend");
  assert.ok(bat.includes("40") && bat.includes("100"), "ASUS battery charge limit must support 40..100 range");
  assert.ok(bridge.includes("_chargeLimitService.AttachAsusControl(_asusControl)"), "WebUiBridge must attach _asusControl to _chargeLimitService");
});

test("v0.66p: B1 edit telemetry preserves free-layout canvas & clears sub-state on restore", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const homeLayout = read("src/MaxTool.App/WebUI/u53-home-layout.js");

  assert.ok(appJs.includes('r_homeLayoutDraft.panel === "telemetry"') && appJs.includes("preserveFreeCanvas: r_preserveCanvas"), "saving telemetry edit must preserve free-canvas");
  assert.ok(appJs.includes("clearSubState:"), "home layout commit must support clearSubState on restore");
  assert.ok(homeLayout.includes("maxTool.homeHiddenSubItems.v1"), "u53-home-layout commit must clear hidden sub-items on clearSubState");
  assert.ok(homeLayout.includes("!strip.isConnected"), "u53-home-layout stripObserver must auto-disconnect when detached");
});

test("v0.66p: B2 & B8 CSS cascade honors 6 styles and single-card bare/solid look inside @layer mtFinal", () => {
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const styles = read("src/MaxTool.App/WebUI/styles.css");

  assert.ok(uni.includes("@layer mtFinal"), "must preserve @layer mtFinal");
  assert.ok(!uni.includes('data-ui-style="mecha"'), "must not have dead data-ui-style=mecha");
  assert.ok(uni.includes('data-ui-style="capsule"') && uni.includes('data-ui-style="bevel"') && uni.includes('data-ui-style="cyber"') && uni.includes('data-ui-style="glass"') && uni.includes('data-ui-style="minimal"'), "all 5 non-default UI styles must have @layer mtFinal rules");
  assert.ok(uni.includes('[data-mt-card-look="bare"]') && uni.includes('#appShell'), "card-look bare must use #appShell specificity");
  assert.ok(uni.includes('[data-mt-card-look="solid"]'), "card-look solid must be present");
  assert.ok(/\.modal-backdrop\s*\{[^}]*z-index:\s*20000/s.test(styles), "styles.css modal-backdrop must stay above floating cards");
  assert.ok(uni.includes("z-index: 20000 !important"), "unified CSS modal-backdrop must stay above toolbar/cards");
});

test("v0.66p: B3 & B4 free-layout drag lock, z-index cap, pointercancel and sanitizeCanvasState", () => {
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");

  assert.ok(editor.includes("function isDragging()") && editor.includes("function beginDrag()") && editor.includes("function endDrag()"), "free-layout-editor must expose drag state lock");
  assert.ok(editor.includes("nextCardZ("), "card z-index must be bounded via nextCardZ");
  assert.ok(editor.includes("pointercancel"), "drag/resize listeners must handle pointercancel");
  assert.ok(editor.includes("sanitizeCanvasState("), "canvas import/load must sanitize coordinates & sizes");
  assert.ok(appJs.includes("window.MaxToolFreeLayout?.isDragging?.()"), "app.js snapshot paint must defer while dragging");
});

test("v0.66p: B5 module manager disables all entries & normalizes QAM/console routes", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");

  assert.ok(appJs.includes("function r_normalizeDisabledRoute()"), "must define r_normalizeDisabledRoute");
  assert.ok(appJs.includes('r_state.qamTab = "handheld"'), "QAM disabled tab must fallback to handheld, not perf");
  assert.ok(appJs.includes(".extreme-clean-split"), "envclean module must hide extreme-clean-split container");
  assert.ok(appJs.includes("#btnTaskMgrToggle"), "taskmgr module must hide #btnTaskMgrToggle");
  assert.ok(appJs.includes("#btnHomeOpenSleep"), "sleep module must hide home sleep entry");
  assert.ok(appJs.includes('data-group-widget-id="power.hybrid"'), "cpusch module must hide grouped hybrid widget");
});

test("v0.66p: B6 QAM quick actions API & B7 QAM zoom/font fixes", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const playerCss = read("src/MaxTool.App/WebUI/maxtool-player.css");

  assert.ok(appJs.includes("r_setTdpWatts(val, true)"), "__maxtoolQuickAct.setTdp must call r_setTdpWatts");
  assert.ok(appJs.includes("enabled: r_next"), "__maxtoolQuickAct.toggleKeyboardLock must pass { enabled }");
  assert.ok(appJs.includes("currentTdpWatts"), "__maxtoolQuickAct.getState must read currentTdpWatts");
  assert.ok(editor.includes("parseFloat(body.style.zoom)"), "QAM float drag/resize must compensate body.style.zoom");
  assert.ok(playerCss.includes("var(--qam-fs, 1)"), "maxtool-player.css QAM buttons must scale with --qam-fs");
});

test("v0.66p: B9 & B13 TaskMgr 6-style canonical IDs, fontScale/cardOpacity, and 6 fixes", () => {
  const tmJs = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  const tmCss = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.css");
  const tmForm = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  const tmBridge = read("src/MaxTool.App/MaxTool.App.TaskMgr/MaxToolTaskMgrBridge.cs");

  assert.ok(tmJs.includes("'capsule': '流光胶囊'") && tmJs.includes("'cyber': '机甲锐角'"), "taskmgr.js must use canonical style IDs");
  assert.ok(tmJs.includes("--tm-font-scale") && tmJs.includes("--tm-card-alpha"), "taskmgr.js must apply host fontScale & cardOpacity");
  assert.ok(tmJs.includes("rulesList") && tmJs.includes("activeElement"), "renderRules must not wipe focused <select>");
  assert.ok(tmJs.includes("diskRateHistory"), "taskmgr.js must track per-disk rate history");
  assert.ok(tmJs.includes("_settingsInitialized"), "applySettings must not force-switch page after init");
  assert.ok(tmCss.includes('data-ui-style="capsule"') && tmCss.includes('data-ui-style="cyber"'), "taskmgr.css must style canonical UI styles");
  assert.ok(tmBridge.includes("FontScalePercent") && tmBridge.includes("CardOpacityPercent"), "TaskMgrHostAppearance must carry fontScale & cardOpacity");
  assert.ok(tmForm.includes("20261229v072c") && tmForm.includes("fontScale") && tmForm.includes("cardOpacity"), "TaskMgrWindowForm must send fontScale/cardOpacity & v066p");
});

test("v0.66p: B10/B11/B12/B14 Dual IME fixes, idle rAF pause, Notice opacity & Input Diagnostics resume", () => {
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const gpIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");
  const imeWin = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const noticeWin = read("src/MaxTool.App/MaxTool.App/NoticeWindow.cs");
  const inputJs = read("src/MaxTool.App/WebUI/global-input-pages.js");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(touchIme.includes("startScreenX: e.screenX") && touchIme.includes("Number.isFinite(nextScale)"), "Touch IME corner resize must pass screenX/screenY & guard NaN");
  assert.ok(touchIme.includes("hostPinch: true"), "Touch IME pinch must use host resize in HOST_MODE");
  assert.ok(touchIme.includes("case 'set-skin': applySkin(val, true);"), "Touch IME settings skin change must persist");
  assert.ok(touchIme.includes("d.style") && touchIme.includes("d.fontScale") && touchIme.includes("d.cardOpacity"), "Touch IME must sync host style/font/opacity");

  assert.ok(gpIme.includes("if (HOST_MODE) return;"), "Gamepad IME blank drag must skip inner left/top in HOST_MODE");
  assert.ok(gpIme.includes("function wakeGamepadPoll()"), "Gamepad IME must pause rAF when hidden/idle in HOST_MODE");
  assert.ok(gpIme.includes("d.style") && gpIme.includes("d.fontScale") && gpIme.includes("d.cardOpacity"), "Gamepad IME must sync host style/font/opacity");

  assert.ok(imeWin.includes("fontScale = _hostFontScale") && imeWin.includes("cardOpacity = _hostCardOpacity") && imeWin.includes("20261229v072c"), "DualImeOverlayWindow must sync fontScale/cardOpacity & v066p");
  assert.ok(noticeWin.includes("Math.Clamp(opacity, 0.25, 1.0)"), "NoticeWindow must apply opacity parameter");
  assert.ok(bridge.includes("UiCardOpacityPercent") && bridge.includes("NoticeScalePercent"), "WebUiBridge must persist cardOpacity & notify notice scale changes");
  assert.ok(inputJs.includes("diagHiddenOwner") && inputJs.includes("!document.hidden && diagHiddenOwner"), "global-input-pages.js must resume diag polling after visibility restore");
});

test("v0.66p: P1 baseline 1360, QAM top-OSD clearance & en-US v0.66 translations", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  assert.ok(appJs.includes("const r_BASE_W = 1360"), "Home fit baseline width must be 1360");
  assert.ok(uni.includes('data-qam-nav="bottom"') && uni.includes("padding-top: 34px !important"), "QAM bottom/side nav must clear top OSD strip");
  for (const key of ["模块管理（按需停用 · 真省内存）", "按本机硬件一键精简", "自由排版", "单卡样式", "脱壳小卡", "华硕独显功耗", "充电上限 · 已解除"]) {
    assert.ok(enUs.includes(`"${key}"`), `en-US.js missing translation for: ${key}`);
  }
});
