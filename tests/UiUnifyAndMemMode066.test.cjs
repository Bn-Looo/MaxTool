"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("v0.66 UI memory mode (fast/balanced/ultra) & backend suspend/unload guards", () => {
  const settingsCs = read("src/MaxTool.Core/MaxTool.Core.Models/AppSettings.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const mainCs = read("src/MaxTool.App/MaxTool.App/MainWindow.cs");
  const taskFormCs = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");

  assert.ok(settingsCs.includes('public string UiMemoryMode { get; set; } = "balanced";'), "AppSettings must default UiMemoryMode to balanced");
  assert.ok(bridgeCs.includes("case \"setUiMemoryMode\":"), "WebUiBridge must handle setUiMemoryMode");
  assert.ok(bridgeCs.includes("TrySuspendAsync()"), "WebUiBridge must suspend hidden WebView2 in balanced/ultra");
  assert.ok(bridgeCs.includes("--js-flags=--max-old-space-size=256"), "WebUiBridge must trim V8 heap limit to 256MB");
  assert.ok(bridgeCs.includes("TrySaveOptimizedWallpaper"), "WebUiBridge must compress oversized imported wallpapers");
  assert.ok(bridgeCs.includes("_taskEnvironment = null;"), "WebUiBridge must release _taskEnvironment on TaskMgr close");
  assert.ok(bridgeCs.includes("SyncDualImeAppearance();"), "WebUiBridge must sync Dual IME theme when theme/style changes");
  assert.ok(mainCs.includes("UnloadWebViewForLowMem()") && mainCs.includes("TimeSpan.FromMinutes(3)"), "MainWindow must unload hidden main WebView2 after 3 min in ultra mode");
  assert.ok(taskFormCs.includes("--disable-background-networking"), "TaskMgrWindowForm must include slim Chromium flags");
});

test("v0.66 unified stylesheet, memory mode UI control & 5-surface theme sync", () => {
  const indexHtml = read("src/MaxTool.App/WebUI/index.html");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const padIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");
  const dualImeCs = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  const themeIdx = indexHtml.indexOf("theme-system-060g.css?v=20261229v072c");
  const uniIdx = indexHtml.indexOf("maxtool-unified-v066.css?v=20261229v072c");
  assert.ok(themeIdx > 0 && uniIdx > themeIdx, "index.html must load maxtool-unified-v066.css after theme-system-060g.css");
  assert.ok(!unifiedCss.includes("--mt-label-plate"), "unified CSS must never introduce --mt-label-plate");
  assert.ok(appJs.includes("界面内存占用") && appJs.includes("data-ui-mem-mode"), "Settings must render 界面内存占用 (流畅/均衡/轻量)");
  assert.ok(enUs.includes("UI Memory Mode"), "en-US.js must translate 界面内存占用");
  assert.ok(dualImeCs.includes("SyncHostTheme") && dualImeCs.includes("hostTheme"), "DualImeOverlayWindow must push hostTheme");
  for (const imeHtml of [touchIme, padIme]) {
    assert.ok(imeHtml.includes("d.type === 'hostTheme'"), "IME HTML must listen for hostTheme");
    assert.ok(imeHtml.includes('body[data-host-theme="frost"]'), "IME HTML must define synced light theme variables");
  }
  assert.ok(indexHtml.includes("@layer mtFinal, mtPalette;"), "index.html must declare @layer mtFinal before mtPalette");
  assert.ok(unifiedCss.includes("@layer mtFinal") && unifiedCss.includes("var(--mt-card-alpha") && unifiedCss.includes("var(--mt-card-blur"), "unified CSS must respect card opacity and blur vars inside @layer mtFinal");
  assert.ok(appJs.includes("r_fitHomePage(true)") && appJs.includes("r_applyHomeFitNow"), "app.js must fit home synchronously on render to prevent IME toggle flicker");
  assert.ok(appJs.includes("r_snap_6.taskMgrOpen") && appJs.includes("toggleIfOpen: true"), "TaskMgr button must act as a synced toggle switch");
  assert.ok(indexHtml.includes("free-layout-editor.js?v=20261229v072c"), "index.html must load free-layout-editor.js");
  assert.ok(appJs.includes("apUiFontScaleRange") && appJs.includes('min="50" max="200"'), "Appearance must include 50-200% main UI font scale slider");
  assert.ok(appJs.includes("data-qam-nav-pos") && appJs.includes("data-qam-width"), "Appearance & QAM must expose nav position and width controls");
  const noticeXaml = read("src/MaxTool.App/NoticeWindow.xaml");
  assert.ok(!noticeXaml.includes('MinWidth="210"'), "NoticeWindow must not hardcode MinWidth=210");
  const settingsCs = read("src/MaxTool.Core/MaxTool.Core.Models/AppSettings.cs");
  assert.ok(settingsCs.includes("UiFontScalePercent") && settingsCs.includes("QamNavPosition") && settingsCs.includes("QamWidthDip") && settingsCs.includes("NoticeScalePercent"), "AppSettings must persist v0.66e customization fields");
  assert.ok(appJs.includes("apNoticeScaleRange") && appJs.includes("r_hasGamepadConnected"), "app.js must include notice scale slider and gamepad hint guard");
  assert.ok(unifiedCss.includes('body:not(.has-gamepad)') && unifiedCss.includes('data-qam-nav="bottom"'), "unified CSS must hide gamepad hints when disconnected and support bottom QAM nav");
});

test("v0.66f 8-item polish: home sync, IME flush frame, original logo, scoped QAM editor, smooth width, free scale, centered footer, live notice preview", () => {
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const padIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");
  const dualImeCs = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const qamCs = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(!unifiedCss.includes("#topBar .brand-mark"), "unified CSS must not override original top-left brand-mark logo");
  assert.ok(unifiedCss.includes("grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr)"), "Console footer must keep 3-column grid so zoom stays centered without gamepad");
  assert.ok(unifiedCss.includes("visibility: hidden !important"), "Console footer gamepad legend must reserve space when disconnected");
  assert.ok(freeJs.includes("commitHomePrefs") && freeJs.includes("readHomePrefs"), "Home free-layout must sync hidden/order with MaxToolHomeLayout");
  assert.ok(freeJs.includes("mt-qam-edit-bar") && freeJs.includes("getActiveQamTab"), "QAM editor must reuse a single toolbar and scope state per tab");
  assert.ok(freeJs.includes("mt-scale-pill") && freeJs.includes("style.zoom"), "Home free-layout must provide proportional zoom scaling with live badge");
  assert.ok(touchIme.includes("__maxtoolTouchReportSize") && touchIme.includes("border: none !important; border-radius: 0 !important"), "Touch IME host mode must be flush without extra card backdrop");
  assert.ok(padIme.includes("__maxtoolGamepadReportSize") && padIme.includes("border: none !important; border-radius: 0 !important"), "Gamepad IME host mode must be flush without extra card backdrop");
  assert.ok(dualImeCs.includes("220.0") && dualImeCs.includes("160.0"), "DualImeOverlayWindow must allow smaller scaled touch IME windows");
  assert.ok(qamCs.includes("_widthAnimTimer") && qamCs.includes("WidthAnimTimer_Tick"), "QamWindow must smoothly animate width changes");
  assert.ok(bridgeCs.includes('BroadcastEvent("qamLayout"') && bridgeCs.includes("NormalizeNoticeScale(rawScale)"), "WebUiBridge must broadcast qamLayout and accept live previewNotice scalePercent");
  assert.ok(appJs.includes("__mtQamLayoutDelegated") && appJs.includes('r_name === "qamLayout"') && appJs.includes("r_sendNsLivePreview"), "app.js must delegate QAM width clicks, sync qamLayout events, and send live notice previews while dragging");
});

test("v0.66g single-card resize, QAM compact zoom, zero-jitter touch IME drag, synced footer zoom, Layer 1 sub-item hide & Layer 2 Module Manager", () => {
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const dualImeCs = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const settingsCs = read("src/MaxTool.Core/MaxTool.Core.Models/AppSettings.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(!freeJs.includes("grid-template-columns\", `minmax"), "Home single-card resize must never mutate sibling columns");
  assert.ok(freeJs.includes("HOME_SUBS_KEY") && freeJs.includes("applyHomeSubItems") && freeJs.includes("data-h-sub-restore"), "Layer 1 must support per-sub-item hiding and restore inside Home cards");
  assert.ok(freeJs.includes("ensureQamDelegatedClick") && unifiedCss.includes("zoom: 0.82 !important"), "QAM compact mode must use delegated clicks and visible compact zoom");
  assert.ok(touchIme.includes("scheduleHostEdgeResize") && touchIme.includes("startScreenX") && dualImeCs.includes("string? edge = null"), "Touch IME host resize must use screen coords and opposite-edge anchor to prevent jitter");
  assert.ok(unifiedCss.includes("#legendWinSize.legend-zoom-group") && appJs.includes("r_syncFooterZoomUi"), "Footer zoom group must follow theme/style CSS and stay synced on stateChanged");
  assert.ok(settingsCs.includes("public List<string> DisabledModules"), "AppSettings must persist DisabledModules");
  assert.ok(bridgeCs.includes('case "setDisabledModules":') && bridgeCs.includes("ApplyReplaceSystemTaskMgrWithElevationIfNeeded(false") && bridgeCs.includes("DisposeWebViewForExit()"), "WebUiBridge must safely tear down disabled modules without breaking linkages");
  assert.ok(appJs.includes("r_renderModulesManagerView") && appJs.includes("r_applyDisabledModulesUi") && appJs.includes("btnModAutoSlim"), "app.js must render 系统设置 -> 模块管理 and hide disabled modules across views");
});

test("v0.66h Modules tab click fix, free-canvas Home drag + snap, Home sub-item drag & QAM direct card/sub-item drag", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");

  assert.ok(appJs.includes('["modules", "optimize", "sleep", "powertune", "apps"].includes(raw)'), "data-settings-sub click handler must whitelist modules tab");
  assert.ok(appJs.includes('["system", "modules", "sleep", "powertune", "apps"].includes(r_sub)'), "settings route helper must whitelist modules tab");
  assert.ok(appJs.includes('page.style.zoom = "";'), "r_applyHomeFitNow must never zoom-shrink home layout (A-02 vertical scroll)");
  assert.ok(freeJs.includes("ensureFreeCanvas") && freeJs.includes("startHomeCardMove") && freeJs.includes("mt-snap-guide-x"), "Home free layout must support free-canvas absolute positioning with snap guides");
  assert.ok(freeJs.includes("HOME_SUB_ORDER_KEY") && freeJs.includes("startSiblingDrag") && freeJs.includes("mt-sub-grip"), "Home cards must support dragging sub-rows, split halves, and tiles");
  assert.ok(freeJs.includes("applyQamSubDragAndOrder") && freeJs.includes("mt-qam-ctrl-drag"), "QAM editor must support direct card dragging and sub-item/tile dragging");
  assert.ok(unifiedCss.includes('[data-free-canvas="1"]') && unifiedCss.includes(".mt-sub-grip") && unifiedCss.includes(".mt-drop-before"), "Unified CSS must style free canvas, snap guides, and drag indicators");
});

test("v0.66i transparent dashed edge resize, 2D sub-item drag, flush canvas, 14 modules, floating QAM drag, 44 AI tools & scaling CSS", () => {
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const aiApiCs = read("src/MaxTool.App/MaxTool.App.Services/LocalAiApiService.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(unifiedCss.includes(".mt-edge:hover, .is-edge-resizing .mt-edge {\n  background: transparent !important;"), "Edge resize hover must be transparent without green fill block");
  assert.ok(freeJs.includes("mt-split-solo") && freeJs.includes("startQamCardFloatDrag"), "Free editor must support solo split left-align and physical floating QAM drag");
  assert.ok(unifiedCss.includes(".mt-qam-floating-card") && unifiedCss.includes(".mt-qam-placeholder") && unifiedCss.includes(".mt-mod-top .pill-btn"), "Unified CSS must include floating QAM drag, placeholder, and non-wrapping module buttons");
  assert.ok(appJs.includes("r_hasNvidiaOrEgpuPresent") && appJs.includes('"aiapi"') && appJs.includes('"envclean"') && appJs.includes('"battery"'), "Module manager must expand to 14 modules and accurately detect NVIDIA/eGPU");
  for (const t of ["toggle_task_manager", "toggle_dual_ime", "list_startup_items", "set_startup_item", "restart_process", "trim_all_background_memory", "set_process_affinity", "apply_process_rule", "set_brightness", "set_volume", "set_hdr", "set_color_profile", "set_rtss_fps_limit", "set_cpu_boost", "set_charge_limit", "toggle_qam", "toggle_freeze_game", "export_diagnostic_bundle", "set_replace_system_taskmgr", "manage_component", "apply_windows_optimize", "download_apply_app_update", "regenerate_ai_token", "reset_app_settings", "reboot_pc"]) {
    assert.ok(aiApiCs.includes(`"${t}"`) && bridgeCs.includes(`case "${t}":`), `AI API catalog & bridge must both implement ${t}`);
  }
});

test("v0.66j unified linkage block + theme sync, auto-hide empty rows, 6-axis snap/align, cloud zip import, toggle hotkeys, zero-jump edit mode", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const saveJs = read("src/MaxTool.App/WebUI/save-page.js");
  const saveCs = read("src/MaxTool.Core/MaxTool.Core.Saves/SaveGameService.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const appCs = read("src/MaxTool.App/MaxTool.App/App.cs");

  // 1. Linkage block unified wrap + theme sync
  assert.ok(appJs.includes('<div class="ac-linkage-left">'), "app.js must wrap #toggleLinkage and #btnLinkageBig inside .ac-linkage-left");
  assert.ok(freeJs.includes("sel: '[data-home-card=\"power\"] .ac-linkage-left'"), "power.linkage must target unified .ac-linkage-left");
  assert.ok(unifiedCss.includes(".ac-home .ac-linkage-big.on") && unifiedCss.includes("#threeStageSummary.ac-v-sys"), "unified CSS must theme .ac-linkage-big and #threeStageSummary");

  // 2. Auto-hide empty rows when all sub-items hidden
  assert.ok(freeJs.includes('setAttribute("data-empty-row-hidden", "1")') && unifiedCss.includes('[data-empty-row-hidden="1"]'), "Empty rows must auto-hide cleanly");
  assert.ok(freeJs.includes('id: "power.smartfps"') && unifiedCss.includes(".mt-split-solo > .ac-smart-fps-slot"), "Split rows must cleanly align solo halves");

  // 3. 6-axis smart snap + one-click tidy align
  assert.ok(freeJs.includes("snapCardMove") && freeJs.includes("tidyAlignHomeCanvas") && freeJs.includes("mtHomeAlignBtn"), "Free canvas must provide 6-axis snap and one-click align");
  assert.ok(unifiedCss.includes(".mt-snap-guide-x.is-center") && unifiedCss.includes(".mt-snap-guide-y.is-gap"), "Unified CSS must style center & gap snap guides");

  // 4. Cloud single-backup .zip & plain .zip import + cross-PC restore mapping
  assert.ok(saveCs.includes("ImportBundle(string bundlePath, string? targetGameId)") && saveCs.includes("TryMapCrossPcRoots") && saveCs.includes("ImportRawPlainZipLocked"), "SaveGameService must support cloud single zip, plain zip, and cross-PC root mapping");
  assert.match(saveJs,/const importGameEl = target\.closest\("\[data-save-import-game\]"\);[\s\S]*?importBundle\(api, importGameEl\.getAttribute\("data-save-import-game"\) \|\| ""\);/);
  assert.match(saveJs,/const payload = targetGameId \? \{ gameId: targetGameId \} : \{\};\s*api\.rpc\("saveImportBundle", payload\)/);
  assert.match(bridgeCs,/string\? targetGameId = SaveStr\(payload, "gameId"\);[\s\S]*?string\? confirmedWrapperRoot = null;[\s\S]*?_saveStore\.GetRawWrapperCandidate\(importSource, targetGameId\)/);
  const importPrompt=bridgeCs.slice(bridgeCs.indexOf("string? confirmedWrapperRoot = null;"),bridgeCs.indexOf("SaveExportLog($\"import ok="));
  assert.ok((importPrompt.match(/System\.Windows\.MessageBoxResult\.No\)/g)||[]).length===2,"wrapper dialog defaults to preserve");
  assert.match(importPrompt,/if \(option == System\.Windows\.MessageBoxResult\.Yes\) confirmedWrapperRoot = wrapperCandidate;/);
  assert.match(importPrompt,/_saveStore\.ImportBundle\(importSource, targetGameId, confirmedWrapperRoot\)/);
  assert.match(saveCs,/bool stripLeafPrefix = confirmedWrapperRoot != null && SamePath\(confirmedWrapperRoot, primaryRoot\)[\s\S]*?if \(confirmedWrapperRoot != null && !stripLeafPrefix\)\s*return FailBundle/);
  assert.match(saveCs,/SaveGameTarget\? explicitTarget = _config\.Games\.FirstOrDefault[\s\S]*?if \(explicitTarget == null\)[\s\S]*?return ImportRawPlainZipLocked\(bundlePath, explicitTarget, confirmedWrapperRoot\)/);
  assert.match(saveJs,/api\.rpc\("savePreviewRestore", \{ gameId, backupId \}\)/);
  assert.match(saveJs,/if \(result\.restoreAllowed !== true\)[\s\S]*?return;[\s\S]*?if \(!window\.confirm[\s\S]*?\|\| !stillHere\(\)\) return;[\s\S]*?api\.rpc\("saveRestoreBackup", \{ gameId, backupId, previewToken: plan\.token \}\)/);
  assert.match(saveJs,/plan\.sampleTargetPaths/);
  assert.match(saveJs,/plan\.rootMappings/);

  // 5. True open+close toggle hotkeys
  assert.ok(bridgeCs.includes("OpenOrFocusTaskManagerAsync(toggleIfForeground: true, toggleIfOpen: true)"), "TaskMgr hotkey must toggle closed even when not foreground");
  assert.ok(bridgeCs.includes("public event Action? RequestToggleConsole;") && appCs.includes("bridge2.RequestToggleConsole +="), "RequestToggleConsole must be wired to ToggleMainConsole");
  assert.ok(appCs.includes("mainWindow.IsVisible && mainWindow.WindowState != WindowState.Minimized && !_isConsoleClosingShieldActive"), "ToggleMainConsole must hide visible console regardless of foreground focus");

  // 6. Zero-jump edit mode before/after clicking 自由排版
  assert.ok(!unifiedCss.includes(".is-inplace-editing)") && !appJs.includes('page.classList.contains("is-inplace-editing")'), "Toggling edit mode must not change outer padding or reset page zoom");
  assert.ok(unifiedCss.includes(".mt-sub-grip {\n  position: absolute;"), "Row drag grip must float absolutely without shifting row layout");
});

test("v0.66k real-user free-layout overhaul: mistouch lock, real-flow sub-drag, reflow scaling, undo/Esc, u53 sync & QAM fixes", () => {
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const u53Js = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");

  assert.ok(freeJs.includes("installGlobalGuards") && freeJs.includes("blockMistouch") && freeJs.includes('ev.key === "Escape"'), "Free layout must lock mistouch clicks in edit mode and support Esc/Ctrl+Z");
  assert.ok(freeJs.includes("pushHomeUndo") && freeJs.includes("undoHome") && freeJs.includes("mtHomeUndoBtn") && freeJs.includes("btnQamFreeUndo"), "Both Home and QAM editors must provide multi-step Undo");
  assert.ok(freeJs.includes("computeCanvasMinH") && freeJs.includes("resetSingleCardSize") && freeJs.includes("findVisibleSlotForCard"), "Free canvas must dynamically shrink height, reset single card on dblclick, and restore cards into visible slots");
  assert.ok(freeJs.includes("mt-tile-hide") && freeJs.includes("data-sub-reorder-id") && freeJs.includes("mt-row-swapped"), "Home sub-items must use real-flow reorder/swap without overlapping translate drift and support per-tile hide");
  assert.ok(u53Js.includes("preserveFreeCanvas") && u53Js.includes('removeItem("maxTool.homeFreeCanvas.v1")'), "编辑首页 commit must clear stale free canvas unless preserveFreeCanvas is set");
  assert.ok(unifiedCss.includes(".mt-qam-ctrl-drag .mt-sub-grip") && unifiedCss.includes(".is-overlap-warn"), "QAM header grip must stay inline and colliding cards must show overlap warning");
  assert.ok(freeJs.includes("data-qam-restore-card") && freeJs.includes("data-qam-restore-sub") && appJs.includes("window.__maxtoolQuickAct"), "QAM must restore hidden cards/sub-items and wire extra cards via live RPC bridge");
});

test("v0.66m high-customization widget system: detachable sub-cards, custom groups, telemetry free layout, per-card styles, profiles & battery/overlap fixes", () => {
  const freeJs = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const unifiedCss = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");

  // 1. Detachable sub-widgets + live floating ghost + custom groups + dock-back
  assert.ok(freeJs.includes("detachWidgetToCanvas") && freeJs.includes("dockBackWidget") && freeJs.includes("createCustomGroup"), "Free layout must support detaching widgets, docking back, and custom groups");
  assert.ok(freeJs.includes("mt-drag-ghost") && freeJs.includes("mt-detach-drop-preview") && freeJs.includes("mt-custom-group-card"), "Sub-widget dragging must show live floating ghost and drop preview");
  assert.ok(freeJs.includes('id: "av.refresh"') && freeJs.includes('id: "fan.presets"') && freeJs.includes('id: "quickinput.proto"') && freeJs.includes("TILE_CARD_SPECS"), "Expanded sub-item & tile catalog must cover av/fan/quickinput/display/toolbox/enhance");
  assert.ok(appJs.includes('[data-detached-widget="power.hybrid"]') && appJs.includes("batteryPct:"), "app.js must sync disabled modules with detached widgets and expose battery/eGPU state");

  // 2. Telemetry strip free layout & single meter detach
  assert.ok(freeJs.includes("applyTelemetryStripFreeLayout") && freeJs.includes("syncDetachedMeterBars") && freeJs.includes("telemetryDock"), "Telemetry strip must support top/bottom/free docking, cell reorder, and single meter detach");

  // 3. Per-card style popover (glass/bare/solid, hide header, density)
  assert.ok(freeJs.includes("openCardStylePopover") && freeJs.includes("applyCardVisualStyle") && freeJs.includes("openQamStylePopover"), "Both Home and QAM must provide per-card style customization");
  assert.ok(unifiedCss.includes('[data-mt-card-look="bare"]') && unifiedCss.includes('[data-mt-card-hide-head="1"]'), "Unified CSS must style borderless and headerless cards");

  // 4. Multi-profile Layout Manager + auto screen scene + JSON import/export
  assert.ok(freeJs.includes("HOME_PROFILES_KEY") && freeJs.includes("applyBuiltinPreset") && freeJs.includes("checkAutoSceneProfileSwitch") && freeJs.includes("btnExportLayoutJson"), "Layout profiles must support built-in presets, custom slots, auto screen scene, and JSON IO");

  // 5. Battery card mini-collapse fix & outer-corner edit pills (no button overlap)
  assert.ok(freeJs.includes('document.getElementById("inputChargeLimitPct")') && freeJs.includes("isDetachedOrSlim"), "Battery card must read real input/live battery value and avoid false mini-collapse");
  assert.ok(unifiedCss.includes(".mt-card-edit-pills") && /top:\s*-(?:8|10|1[1-6])px;/.test(unifiedCss) && unifiedCss.includes(":not(.mt-card-edit-pills)"), "Card edit pills must perch on outer top border without covering header buttons or breaking mini face");
});

test("v0.66n three group fixes: 1200p FrameGen fallback & focus restore, ASUS ATKACPI INIT + all-interface HID init, GPD Guide/Mode key binding", () => {
  const fgSelCs = read("src/MaxTool.App/MaxTool.App.Native/ForegroundCaptureSelection.cs");
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const qamCs = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  const asusHwCs = read("src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs");
  const asusHidCs = read("src/MaxTool.App/MaxTool.App.Native/AsusHotkeyHidService.cs");
  const xinputCs = read("src/MaxTool.App/MaxTool.App.Native/XInputInterop.cs");
  const inputHubCs = read("src/MaxTool.App/MaxTool.App.Native/InputHubService.cs");
  const ksJs = read("src/MaxTool.App/WebUI/keymap-studio.js");

  // 1. 1200p FrameGen target resolution & focus restore
  assert.ok(fgSelCs.includes("RetainedCandidateTimeoutMs = 120000L") && fgSelCs.includes("FindFallbackTargetLocked") && fgSelCs.includes("IsWindowCloaked"), "ForegroundCaptureSelection must retain 120s across shell/own focus and fall back to running game / Z-order window");
  assert.ok(bridgeCs.includes("RestoreTargetWindowFocusForFrameGen") && bridgeCs.includes("GetRunningGamePidHint()") && qamCs.includes("_bridge.RememberFrameForeground(_lastForegroundBeforeShow)"), "WebUiBridge and QamWindow must pass remembered game window, fall back cleanly, and restore focus to target on start");

  // 2. ASUS cold-boot ATKACPI INIT + all-interface 0x5A/0x5D HID init
  assert.ok(asusHwCs.includes("METHOD_INIT = 0x54494E49u") && asusHwCs.includes("public bool TrySendAcpiInit"), "AsusHardwareControlService must send ATKACPI INIT (0x54494E49) on cold boot");
  assert.ok(asusHidCs.includes("AcpiInitCallback") && asusHidCs.includes("0x5D, 0x41") && asusHidCs.includes("foreach (var t in targets)"), "AsusHotkeyHidService must run ACPI INIT + send 0x5A/0x5D handshakes across all matching VID_0B05 Feature interfaces");
  assert.ok(bridgeCs.includes("_asusHotkeys.AcpiInitCallback ="), "WebUiBridge must wire AcpiInitCallback to AsusHardwareControlService.TrySendAcpiInit");

  // 3. GPD Mode / Guide button recording & zero double-trigger yield
  assert.ok(xinputCs.includes('(XInputButtons.Guide, "GUIDE")') && xinputCs.includes("ExtendedModeKeyMask = 8388608u") && xinputCs.includes('list.Add("MODE")'), "XInputInterop must support GUIDE (0x0400) and MODE/F13 (0x800000)");
  assert.ok(inputHubCs.includes("HasAnyEnabledComboWithMask") && inputHubCs.includes("PulseVendorModeKey()") && inputHubCs.includes("HasAnyEnabledComboWithMask((uint)XInputButtons.Guide)"), "InputHubService must capture F13/Vendor HID Mode keys and yield legacy QAM intercept when explicitly bound");
  assert.ok(ksJs.includes('["MODE", "HOME", "XBOX", "F13", "MENU_KEY"].includes(cap)'), "keymap-studio.js must highlight GUIDE pad for MODE/HOME/XBOX/F13 bindings");
});

test("A01 import/restore action bound to selected game and current approval",async()=>{
  const source=read("src/MaxTool.App/WebUI/save-page.js"),vm=require("node:vm");
  const a=source.indexOf("  function importBundle(api, targetGameId)"),b=source.indexOf("\n  function ",a+1);
  const c=source.indexOf("  function trackRestoreRoute("),d=source.indexOf("  function deleteBackup(",c);
  assert(a>=0&&b>a&&c>=0&&d>c);
  const body=source.slice(a,b)+"\n"+source.slice(c,d);
  for(const t of [{allow:true,confirm:false},{allow:false,confirm:true},{allow:true,confirm:true,stale:true},{allow:true,confirm:true,write:true},{allow:true,confirm:true,missingToken:true}]){
    const state={panel:{gameId:"game-A",title:"A",backups:[{id:"backup-1"}]},busy:null},calls=[];
    let confirmText="";
    const sandbox={ns:()=>state,receipt:()=>"",refreshAfterWrite:()=>{},refreshPanelBackups:()=>{},openPanel:()=>{},errText:e=>String(e),fmtTime:()=>"",window:{confirm:x=>{confirmText=x;if(t.stale)state.panel={gameId:"game-B"};return t.confirm;},alert:()=>{}}};
    const api={state:{tab:"game"},render:()=>{},showToast:()=>{},rpc:async(name,payload)=>{
      calls.push({name,payload:JSON.parse(JSON.stringify(payload))});
      if(name==="saveImportBundle")return{ok:true,gameId:"game-A",imported:1};
      if(name==="savePreviewRestore")return{ok:true,restoreAllowed:t.allow,preview:{token:t.missingToken?null:"preview-A",targetRoots:["D:/Migrated"],rootMappings:["old -> D:/Migrated"],sampleTargetPaths:["D:/Migrated/slot/state.sav"],overwriteCount:1,newerThanBackupCount:1,newFileCount:0,unchangedCount:0}};
      return{ok:true};
    }};
    const flow=vm.runInNewContext(body+"\n({importBundle,restoreBackup})",sandbox);
    flow.importBundle(api,"game-A");await new Promise(r=>setImmediate(r));
    assert.deepEqual(calls[0],{name:"saveImportBundle",payload:{gameId:"game-A"}});
    await flow.restoreBackup(api,"game-A","backup-1");
    assert.deepEqual(calls[1],{name:"savePreviewRestore",payload:{gameId:"game-A",backupId:"backup-1"}});
    const writes=calls.filter(x=>x.name==="saveRestoreBackup");
    if(t.write){
      assert.deepEqual(writes,[{name:"saveRestoreBackup",payload:{gameId:"game-A",backupId:"backup-1",previewToken:"preview-A"}}]);
      assert.match(confirmText,/D:\/Migrated\/slot\/state\.sav/);assert.match(confirmText,/old -> D:\/Migrated/);
    }else assert.equal(writes.length,0);
  }
});
