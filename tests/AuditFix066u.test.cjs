"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("v0.66u P0 screenshot fixes: top telemetry strip [hidden] beats display:flex & QAM -1W/+1W stays horizontal without clipping", () => {
  const css = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const qamCs = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  // 1. Top telemetry strip cell must NOT force display:flex on [hidden] cells
  assert.ok(
    css.includes(".ac-strip .ac-strip-cell:not([hidden])") &&
      css.includes("body[data-theme].mode-console #mainView .ac-home .ac-strip .ac-strip-cell[hidden]"),
    "maxtool-unified-v066.css must guard .ac-strip-cell with :not([hidden]) and include equal-specificity [hidden] display:none"
  );
  assert.ok(
    css.includes("grid-template-columns: repeat(var(--mtp-strip-cols-two, 6), minmax(0, 1fr)) !important;"),
    "narrow <=1180px telemetry strip must honor --mtp-strip-cols-two instead of hardcoded 6"
  );

  // 2. QAM sub-item visibility must toggle data-sub-hidden instead of wiping inline display:flex
  assert.ok(
    !freeJs.includes('b.style.display = isHid ? "none" : ""'),
    "applyQamSubDragAndOrder must never wipe inline style.display on QAM sub-blocks"
  );
  assert.ok(
    freeJs.includes('b.setAttribute("data-sub-hidden", "1")') &&
      css.includes('body[data-theme].mode-qam #mainView .qam-section [data-sub-hidden="1"]'),
    "QAM hidden sub-blocks must use data-sub-hidden attribute backed by CSS display:none"
  );
  assert.ok(
    appJs.includes('class="qam-step-slider-row"') && css.includes(".qam-step-slider-row:not([hidden]):not([data-sub-hidden=\"1\"])"),
    "QAM TDP & manual fan step-slider rows must carry .qam-step-slider-row flex class"
  );

  // 3. QAM narrow/compact anti-clipping, WebView2 zoom pin & resume before layout
  assert.ok(
    css.includes("container-name: qam-main") &&
      css.includes('@container qam-main (max-width: 345px)') &&
      css.includes('body[data-theme].mode-qam:is([data-qam-width="320"], [data-qam-width="280"])'),
    "QAM narrow anti-clipping must fire on both container query and width data-attribute"
  );
  assert.ok(
    css.includes("grid-auto-flow: column !important") && css.includes("grid-auto-columns: minmax(0, 1fr) !important"),
    "QAM top/bottom rail must use auto-flow columns so disabled tabs leave no gap"
  );
  assert.ok(
    qamCs.includes("SyncWebViewScaleAndResize") && qamCs.includes("ZoomFactor = 1.0") &&
      bridgeCs.includes("IsZoomControlEnabled = false") && bridgeCs.includes("IsPinchZoomEnabled = false"),
    "QamWindow and WebUiBridge must pin QAM ZoomFactor=1.0, disable accidental zoom, and sync resize after width changes"
  );
});

test("v0.66u backend safety fixes: Ultra mem mode serialization, suspend race re-check, disabled modules teardown/re-enable, save bundle ok & Mode key live diag", () => {
  const mainCs = read("src/MaxTool.App/MaxTool.App/MainWindow.cs");
  const appCs = read("src/MaxTool.App/MaxTool.App/App.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const dualImeCs = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const saveCs = read("src/MaxTool.Core/MaxTool.Core.Saves/SaveGameService.cs");
  const inputHubCs = read("src/MaxTool.App/MaxTool.App.Native/InputHubService.cs");
  const progCs = read("src/MaxTool.App/MaxTool.App/Program.cs");

  assert.ok(mainCs.includes("_recreateTask") && mainCs.includes("internal bool IsUnloadedForLowMem") && mainCs.includes("RootGrid.Children.Remove(previous)"), "MainWindow must serialize RecreateWebViewAsync and detach disposed WebView2");
  assert.ok(appCs.includes("!_mainWindow.IsUnloadedForLowMem"), "App.cs must guard ConsoleWebView.Focus() when unloaded for low memory");
  assert.ok(bridgeCs.includes("bool becameVisible = postTok != token") && dualImeCs.includes("&& core.IsSuspended)\r\n\t\t\t\t\t\t{\r\n\t\t\t\t\t\t\tcore.Resume();") || (bridgeCs.includes("bool becameVisible = postTok != token") && /await core\.TrySuspendAsync\(\);[\s\S]{0,260}core\.Resume\(\);/.test(dualImeCs)), "Suspend timers must re-check visibility immediately after await TrySuspendAsync()");
  assert.ok(bridgeCs.includes("_frayxelService.Stop();") && !bridgeCs.includes("_frayxelService.Toggle(null, null, null)"), "Disabling gamecenter must call _frayxelService.Stop()");
  // The old literal else-if forced immediate unmute even with another overlay owner.
  // Exercise the production ownership predicate and tie it to the actual three output sinks.
  const transition = /if \(prevSet\.Contains\("gamepad"\) != nextSet\.Contains\("gamepad"\)\)\s*\{([^}]+)\}/.exec(bridgeCs)?.[1] || "";
  for (const call of ["SetGamepadModuleDisabled", "_virtualControllerService.ApplySettings", "_joyConService?.ApplySettings", "SyncGyroEffectiveProfile", "SyncGamepadImeMuteState"]) assert.ok(transition.includes(call), call);
  const sync=bridgeCs.slice(bridgeCs.indexOf("private void SyncGamepadImeMuteState()"),bridgeCs.indexOf("private void ReleaseGamepadImeMuteIfIdle()"));
  assert.match(sync,/else\s*\{\s*ReleaseGamepadImeMuteIfIdle\(\)/);
  const release = bridgeCs.slice(bridgeCs.indexOf("private void ReleaseGamepadImeMuteIfIdle()"),bridgeCs.indexOf("private void DisposeGlobalInputTools()"));
  assert.match(release,/if \(Round2InputPolicy\.CanUnmute\(IsModuleDisabled\("gamepad"\), gamepadImeOverlay\?\.IsOpen \?\? false, _qamPresented && _configState\.MuteGameGamepadInOverlay\)\)\s*\{/);
  for (const sink of ["_virtualControllerService.", "_gyroService.", "_joyConService?."]) assert.ok(release.includes(sink + "SetOverlayInputMuted(muted: false)"), sink);
  const inputPolicy = read("src/MaxTool.App/MaxTool.App.Native/Round2InputPolicy.cs");
  const expr = /bool CanUnmute\(bool disabled, bool imeOwns, bool qamOwns\)\s*=>\s*([^;]+);/.exec(inputPolicy)?.[1];
  assert.ok(expr && !expr.replace(/disabled|imeOwns|qamOwns|[\s!&|()]/g,""), "pure three-owner predicate only");
  const canUnmute = new Function("disabled","imeOwns","qamOwns","return ("+expr+");");
  for(const disabled of [false,true])for(const imeOwns of [false,true])for(const qamOwns of [false,true])
    assert.equal(canUnmute(disabled,imeOwns,qamOwns),!disabled&&!imeOwns&&!qamOwns, "enabled + idle must restore; other owners must stay muted");
  assert.ok(bridgeCs.includes('if (IsVerifyOrCaptureCliRun || IsModuleDisabled("gamepad")) return;'), "Global wheel hotkey must respect disabled gamepad module");
  assert.ok(bridgeCs.includes("ok = saveBundleResult.Ok,") && bridgeCs.includes("skippedMissing = saveBundleResult.SkippedMissing"), "SaveImportBundleAsync must propagate real ok flag and skip breakdown");
  assert.ok(saveCs.includes("string createdGameId = !string.IsNullOrWhiteSpace(targetGameId)") && saveCs.includes("Directory.Exists(userProfile)"), "SaveGameService must honor targetGameId on new target and remap cross-PC paths before first launch");
  assert.ok(inputHubCs.includes("public bool IsVendorModeKeyActive") && bridgeCs.includes('_inputHubService.IsVendorModeKeyActive'), "GetLiveGamepadState must include vendor MODE key pulse");
  assert.ok(dualImeCs.includes("_navCompleted") && dualImeCs.includes("ResumeForFastMode()") && dualImeCs.includes('"resetPos"'), "DualImeOverlayWindow must wait for NavigationCompleted before clipboard push and handle resetPos/fast-mode resume");
  assert.ok(progCs.includes("UiFontScalePercent") && progCs.includes("UiCardOpacityPercent"), "Standalone --taskmgr startup must pass UiFontScalePercent and UiCardOpacityPercent");
  assert.ok(bridgeCs.includes("Math.Clamp(pEl.GetInt32(), 40, 100)"), "AI set_charge_limit must allow 40-100% range");
});

test("v0.66u frontend JS, TaskMgr, IME, Save, Diag, Clean & en-US fixes", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const u53Js = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  const tmJs = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  const tmCss = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.css");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const padIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");
  const saveJs = read("src/MaxTool.App/WebUI/save-page.js");
  const giJs = read("src/MaxTool.App/WebUI/global-input-pages.js");
  const apJs = read("src/MaxTool.App/WebUI/appearance-studio-052.js");
  const enUsCode = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  // app.js hoisted r_setTdpWatts + left nav + LB/RB disabled filter + split restore flags
  assert.ok(appJs.includes("function r_setTdpWatts(") && appJs.includes('data-osd-row="preset"') && appJs.includes('data-osd-row="custom"'), "r_setTdpWatts must be hoisted to module scope and Home OSD rows must have explicit data-osd-row attrs");
  assert.ok(appJs.includes('#appShell .tab-btn[data-nav="opti"]') && appJs.includes("window.__maxtoolIsModDisabled = r_isModDisabled"), "Disabled module hiding must cover both top bar and left side rail");
  assert.ok(appJs.includes("_restoredLayout") && appJs.includes("_restoredTelemetry"), "Home layout dialog must track layout vs telemetry restore separately");
  assert.ok(appJs.includes('4: "竖条", 5: "横条"') && appJs.includes("r_normalizeVcProfile(s)"), "__maxtoolQuickAct.getState must read normalized gamepad profile and overlay levels 4/5");

  // u53 & free-layout-editor
  assert.ok(u53Js.includes("CARD_TO_MODULE") && u53Js.includes("__maxtoolIsModDisabled"), "u53-home-layout must check __maxtoolIsModDisabled so Settings->Appearance sees disabled cards");
  assert.ok(freeJs.includes("isWidgetDisabledByModule") && freeJs.includes("noRowReorder: true") && freeJs.includes("hasDetachedFromCard"), "free-layout-editor must guard disabled widgets, header sub-item drag, and empty tile hints");
  assert.ok(!freeJs.includes('resolved.el.style.display = ""'), "mountDetachedAndGroups must not wipe inline display on detached widgets");

  // TaskMgr
  assert.ok(tmJs.includes("let badPacketActive = false;") && tmJs.includes("state.perfTab.startsWith('disk-')") && tmJs.includes("g.luid || g.pciLocation"), "TaskMgr must protect bad-packet alert, guard disk- tabs, and key GPU history by luid/pciLocation");
  assert.ok(tmCss.includes('body[style*="--tm-font-scale"]'), "TaskMgr CSS must scale typography with --tm-font-scale");

  // IME
  assert.ok(touchIme.includes("if (resizeState || pinchState) return;") && touchIme.includes("hostPost({ type: 'resetPos' })") && touchIme.includes("delete document.body.dataset.hostTheme"), "Touch IME must guard pinch resize, forward resetPos, and clear hostTheme on manual skin change");
  assert.ok(padIme.includes("const hadMods = !!(state.ltHeld || state.rtHeld)") && padIme.includes("delete document.body.dataset.hostTheme"), "Gamepad IME must re-render after disconnect modifier reset and clear hostTheme on manual skin change");

  // Save, Diag, Clean
  assert.ok(saveJs.includes("if (s.busy) return;") && saveJs.includes('data-save-import="1" data-focusable="true" ${s.busy ? "disabled" : ""}'), "Save import must guard all busy states and disable button while busy");
  assert.ok(giJs.includes('if (pressed.has("MODE")) pressed.add("GUIDE");') && giJs.includes("diagHiddenOwner = diagOwner;"), "Global input diagnostics must highlight GUIDE on MODE key and preserve hidden owner for visibility resume");
  assert.ok(apJs.includes("previous.summary?.protectedReason!==next.summary?.protectedReason"), "acceptCleanStatus must compare protectedReason on same revision");

  // Evaluate en-US.js in sandbox to verify authoritative v0.66 translations are NOT overwritten by legacy duplicates
  const sandbox = { window: {} };
  vm.runInNewContext(enUsCode, sandbox);
  const exact = sandbox.window.MaxTool_I18N_LOCALES["en-US"].exact;
  assert.equal(exact["宽"], "Wide");
  assert.equal(exact["较大"], "Medium");
  assert.equal(exact["超大"], "XL");
  assert.equal(exact["快捷侧栏字号"], "Sidebar font size");
  assert.equal(exact["返回桌面"], "Desktop");
  assert.equal(exact["界面内存占用"], "UI Memory Mode");
  assert.equal(exact["收到异常快照 · 已保留上次有效读数"], "Invalid snapshot received · keeping last valid reading");
});
