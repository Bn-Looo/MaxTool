const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("v0.67 backend audit fixes (MT2106-001/003/004/005/006/007/011/012/013/014/019)", () => {
  const saveCs = read("src/MaxTool.Core/MaxTool.Core.Saves/SaveGameService.cs");
  assert.ok(saveCs.includes("MT2106-001 (P0)"), "SaveGameService must guard same-root/same-leaf nested subfolders");
  assert.ok(saveCs.includes("string.Equals(srcNorm, dstNorm, StringComparison.OrdinalIgnoreCase)"), "SaveGameService must skip stripping on identical src/dst root");

  const mainCs = read("src/MaxTool.App/MaxTool.App/MainWindow.cs");
  assert.ok(mainCs.includes("MT2106-006") && mainCs.includes("HideStartupFallback();\r\n\t\tRevealWebViewIfReady();") || mainCs.includes("HideStartupFallback();\n\t\tRevealWebViewIfReady();"), "MainWindow must hide fallback before RevealWebViewIfReady");

  const qamCs = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  assert.ok(qamCs.includes("HideWithoutRestoringGame(restoreController: true)"), "QamWindow CheckViewAsync must hide stuck blank QAM and release controller mute");

  const imeCs = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  assert.ok(imeCs.includes("MT2106-019") && imeCs.includes("_wantVisible = false;"), "DualImeOverlayWindow must abort Show when core.Navigate throws");

  const sysCs = read("src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs");
  assert.ok(sysCs.includes("SetBrightnessFastVerified") && sysCs.includes("MT2106-003"), "SystemControlService must return nullable verified flag on missing WMI readback");

  const tmCs = read("src/MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs");
  assert.ok(tmCs.includes("TryGetReplaceSystemTaskMgrState(out bool enabled, out string? error)"), "TaskMgrEngine must expose tri-state registry read");

  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridgeCs.includes("MT2106-004") && bridgeCs.includes("MT2106-005"), "WebUiBridge must validate CoreParking ResetAll and tri-state TaskMgr registry before disabling modules");
  assert.ok(bridgeCs.includes("MT2106-011") && bridgeCs.includes("WrapAiBusinessResult(await CheckAppUpdateAsync"), "AI check_app_update must wrap inner ok:false");
  assert.ok(bridgeCs.includes("MT2106-012") && bridgeCs.includes("sampleValid = hasSample"), "AI get_status must report nullable fields and sampleValid");
  assert.ok(bridgeCs.includes("MT2106-013") && bridgeCs.includes("全局轮盘未开启"), "AI toggle_global_wheel must reject when wheel or gamepad module is disabled");
  assert.ok(bridgeCs.includes("MT2106-014") && bridgeCs.includes("_configState.CpuEppIndex = prevEppIndex;"), "SetCpuEpp must roll back in-memory value on persist failure");
  assert.ok(bridgeCs.includes("NormalizeQamFontScale(int v) => Math.Clamp(v <= 0 ? 100 : v, 75, 150)"), "QamFontScalePercent must support continuous 75-150 range");
});

test("v0.67 frontend audit fixes + 4 UX improvements (MT2106-002/008/009/010/015/016/017/018/020/021/022)", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const uniCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const tmJs = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  assert.ok(!uniCss.includes("\r\n"), "maxtool-unified-v066.css must stay pure LF");
  assert.ok(uniCss.includes(".mt-lbl-toggle:not(.mt-cap-seg):not(.on):not(.active):hover"), "MT2106-015: light/dark hover must exclude active/on state");
  assert.ok(uniCss.includes("font-size: calc(11px * var(--qam-fs, 1)) !important;"), "MT2106-008: QAM merged chips/capsules must scale with --qam-fs");
  assert.ok(uniCss.includes(".mt-sleep-receipt[data-standby-507]") && uniCss.includes("border-radius: 10px !important;"), "Sleep 507 box must lock 10px radius against capsule 999px");
  assert.ok(uniCss.includes(".ac-av-refresh-inline .seg-btn") && uniCss.includes("text-overflow: clip !important;"), "Refresh bar buttons must wrap text tightly without truncation");

  assert.ok(appJs.includes("MT2106-002") && appJs.includes("r_hkRes?.registered === false"), "MT2106-002: hotkey toggle must catch errors and verify registered");
  assert.ok(appJs.includes("MT2106-009") && !appJs.includes('document.getElementById("toggleLinkage")?.addEventListener("click", () => r_big.click())'), "MT2106-009: blank area of #btnLinkageBig must not toggle linkage");
  assert.ok(appJs.includes("MT2106-010") && appJs.includes("弹窗提示设置保存失败："), "MT2106-010: r_noticePref must handle RPC failure");
  assert.ok(appJs.includes('体感模拟 (鼠标 / 摇杆)'), "MT2106-017: QAM gyro switch must use halfwidth parens matching en-US.js");
  assert.ok(appJs.includes('data-icc-close data-i18n-en="Close"'), "MT2106-018: ICC close button must translate to Close");
  assert.ok(appJs.includes('r_hb.classList.toggle("on", r_uiNow.on)') && appJs.includes('el.classList.toggle("on", on)'), "MT2106-020: silent HDR/IME/TaskMgr sync must clear both .on and .active");
  assert.ok(appJs.includes("MT2106-021") && appJs.includes("r_cardOpacityPendingWrites"), "MT2106-021: card opacity must advance confirmed baseline on every ok save");
  assert.ok(appJs.includes('aria-pressed="${!!r_snap_6.touchImeOpen}"') && appJs.includes('aria-pressed="${!!r_snap_6.gamepadImeOpen}"'), "MT2106-022: Dual IME buttons must expose aria-pressed");

  // User UX #2, #3 & Battery Care capsule + unified inline numeric inputs
  assert.ok(appJs.includes('id="apQamFontScaleRange"') && appJs.includes('id="apQamWidthRange"') && appJs.includes('id="apRcRadiusRange"'), "Appearance must use continuous range sliders for QAM font, QAM width & rounded corner radius");
  assert.ok(appJs.includes("[0, 50, 100].map(v => `<button type=\"button\" class=\"pill-btn small ${r_volOk") && appJs.includes("[0, 50, 100].map(v => `<button type=\"button\" class=\"pill-btn small ${r_briOk"), "Home volume & brightness presets must be 0%/50%/100%");
  assert.ok(appJs.includes("const r_QAM_AV_MIN_BRIGHTNESS = 0;"), "Brightness min must allow 0% cleanly");
  assert.ok(appJs.includes('mt-power-capsule mt-charge-capsule') && appJs.includes('data-charge-custom-edit="1"') && appJs.includes('>电池检测<'), "Battery Care must use unified capsule with 90%, Custom inline edit, and Battery Check");
  assert.ok(uniCss.includes(".mt-charge-capsule") && uniCss.includes(".mt-inline-num-inp") && uniCss.includes(".lb-input, .num-edit-input, .mt-inline-num-inp"), "Unified 6-style CSS must sync Battery Care capsule and all inline edit inputs");

  // MT2106-016: TaskMgr preserves raw process names in English
  assert.ok(tmJs.includes('data-no-i18n="1"') && tmJs.includes("closest?.('[data-no-i18n=\"1\"], .proc-title')"), "MT2106-016: TaskMgr i18n walker must skip raw process data cells");

  // Verify en-US.js translates Bat/AC QAM meta and new slider labels
  const ctx = { window: {} };
  vm.runInNewContext(enUs, ctx);
  const en = ctx.window.MaxTool_I18N_LOCALES["en-US"];
  assert.ok(en.exact["体感模拟 (鼠标 / 摇杆)"], "en-US exact dict must cover QAM gyro label");
  assert.ok(en.patterns.some(([re, rep]) => re.test("电池25W · 插电55W") && "电池25W · 插电55W".replace(re, rep) === "Bat 25W · AC 55W"), "en-US patterns must translate QAM Bat/AC meta");
});

test("v0.67b Home dedupe, 5 new optional cards, Battery Care dotted hover, unified 20px inputs & 6-style parity", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const u53Js = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const uniCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  // 1. Dedupe & quick lock screen
  assert.ok(appJs.includes('id="btnHomeWifiToggle"') && appJs.includes('r_rpc("toggleOfflineWifi", {})'), "Home locks card must wire Wi-Fi toggle via toggleOfflineWifi");
  assert.ok(appJs.includes('data-toolbox="lock_screen"') && appJs.includes('id="btnHomeCleanMem"'), "Home toolbox must keep btnHomeCleanMem and add lock_screen");
  assert.ok(bridgeCs.includes('"lock_screen"') && bridgeCs.includes("LockWorkStationNative"), "WebUiBridge must support lock_screen toolbox action");

  // 2. All 5 optional Home cards registered & wired
  for (const id of ["egpu", "framegen", "quickapps", "cpupower", "asusrog"]) {
    assert.ok(u53Js.includes(`["${id}",`), `u53-home-layout must define card ${id}`);
    assert.ok(freeJs.includes(`${id}:`), `free-layout-editor must register card ${id}`);
    assert.ok(appJs.includes(`ac-${id}-card`), `app.js must render ac-${id}-card`);
  }
  assert.ok(appJs.includes('r_rpc("toggleFrayxel"') && appJs.includes('r_rpc("setFrayxelConfig"') && appJs.includes("r_settings_5.customQuickActions"), "FrameGen & QuickApps cards must use real RPC/setting keys");

  // 3. Battery Care no '自定义' text + dotted hover + exact 20px equal inline inputs + 6-style capsule parity
  assert.ok(!appJs.includes('自定义 <b class="mt-charge-num-val">'), "Battery Care custom segment must omit '自定义' prefix text");
  assert.ok(uniCss.includes(".mt-charge-custom-seg:hover .mt-charge-num-val") && uniCss.includes("border-bottom: 1.5px dotted currentColor"), "Battery Care & linkage inline numbers must show dotted hover underline");
  assert.ok(uniCss.includes("height: 20px !important;") && uniCss.includes("max-height: 20px !important;"), "All 3 inline edit inputs must match exact 20px height");
  assert.ok(uniCss.includes("#mainView .ac-freq-num,") && uniCss.includes(".ac-modal-x,") && uniCss.includes('body[data-theme][data-ui-style="capsule"] :is('), "Capsule style must cover CPU freq badge & modal close button");
});
