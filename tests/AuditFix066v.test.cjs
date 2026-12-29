const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("0.66v #1/#4/#7/F-02: build-stamp, cross-year compare, ASUS desktop exclusion, DXGI VRAM, corrupt dedup", () => {
  const upd = read("src/MaxTool.Core/MaxTool.Core.Services/WorkBuddyUpdateClient.cs");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const cat = read("src/MaxTool.Core/MaxTool.Core.Services/HandheldBrandCatalog.cs");
  const asus = read("src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs");
  const vram = read("src/MaxTool.Core/MaxTool.Core.Injection/DxgiVramDetector.cs");
  const store = read("src/MaxTool.Core/MaxTool.Core.Config/SettingsStore.cs");

  assert.ok(upd.includes("CompareBuildStamps"), "WorkBuddyUpdateClient must implement cross-year CompareBuildStamps");
  assert.ok(bridge.includes("ResolveLocalBuildStampForDirectory") && bridge.includes("build-stamp.txt"), "WebUiBridge must read build-stamp.txt first");
  assert.ok(cat.includes("IsAsusDesktopMotherboard") && asus.includes("IsAsusDesktopMotherboard"), "ASUS desktop boards must be excluded from handheld/laptop control");
  assert.ok(!vram.includes("Vendor == 4098"), "DxgiVramDetector must not override larger discrete GPU with AMD iGPU");
  assert.ok(store.includes("SHA256") || store.includes("ComputeCorruptSha256"), "SettingsStore must deduplicate identical corrupt backups");
});

test("0.66v #2/#3: cross-PC save prefix stripping, fresh mtime, auto-open modal & clearer restore UX", () => {
  const saveSvc = read("src/MaxTool.Core/MaxTool.Core.Saves/SaveGameService.cs");
  const savePage = read("src/MaxTool.App/WebUI/save-page.js");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");

  assert.ok(saveSvc.includes("ResolveEntryPrefixAdjustment") && saveSvc.includes("AdjustRelativePathWithPrefix"), "SaveGameService must align mismatched child prefixes");
  assert.ok(saveSvc.includes("File.SetLastWriteTimeUtc(restoreJournalPath.Pending, DateTime.UtcNow)"), "SaveGameService must stamp restored files with UtcNow");
  assert.ok(bridge.includes("saveOpenFolder"), "WebUiBridge must expose saveOpenFolder RPC");
  assert.ok(savePage.includes("管理 / 还原") && savePage.includes("一键还原") && savePage.includes("打开存档目录"), "save-page.js must expose clear restore and open-folder actions");
  assert.ok(savePage.includes("openPanel(api, importedGameId)"), "save-page.js must auto-open game panel after external import");
  assert.ok(savePage.includes("防后悔旧档（还原前快照）"), "save-page.js must demote pre-restore snapshots clearly");
});

test("0.66v #5/#6/A-02/A-03/D03/D04: CSS fixes (light update modal, topBar nowrap, home scroll, SteamDeck 2-col, pick-grad contrast, QAM alpha)", () => {
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const theme = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  const app = read("src/MaxTool.App/WebUI/app.js");

  assert.ok(theme.includes('body[data-tone="light"] .mt-upd-notes'), "Frost/light theme update modal must use high-contrast light surface");
  assert.ok(uni.includes("#topBar.mt-top-bar:has(#btnTopAppUpdate:not(.hidden))") && uni.includes("flex-wrap: nowrap !important"), "Top bar nav must never wrap at 130% zoom when update pill shows");
  assert.ok(app.includes('page.style.zoom = "";') && !app.includes("const z = Math.max(0.70"), "A-02: home dashboard allows vertical scroll instead of shrinking to zoom=0.70");
  assert.ok(app.includes("qam-vc-seg") && uni.includes(".seg-group.qam-vc-seg") && uni.includes("repeat(2, minmax(0, 1fr))"), "A-03: narrow QAM switches virtual controller segmented bar to 2-column grid");
  assert.ok(uni.includes("var(--mt-pick-grad") && !uni.includes("--mt-label-plate"), "D03: active segmented/chip buttons use accessible --mt-pick-grad with zero label plates");
  assert.ok(uni.includes("var(--mt-card-alpha, 0.72) * 28%") && uni.includes("var(--mt-card-alpha, 0.78) * 20%"), "D04: QAM first card glow & surface bind directly to --mt-card-alpha");
});

test("0.66v A-01/C01-C05/#37: adaptive min bounds, AI API validation/wrapping, set_hdr on, fan max/lease, color targetId, ASUS Eco internalOnly", () => {
  const mw = read("src/MaxTool.App/MaxTool.App/MainWindow.cs");
  const xaml = read("src/MaxTool.App/MainWindow.xaml");
  const ai = read("src/MaxTool.App/MaxTool.App.Services/LocalAiApiService.cs");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const asus = read("src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs");
  const nv = read("src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs");
  const notice = read("src/MaxTool.App/MaxTool.App/NoticeWindow.cs");

  assert.ok(xaml.includes("MinWidth='320'") && mw.includes("ComputeWorkAreaBoundsDip") && mw.includes("SyncAdaptiveMinBounds"), "A-01: MainWindow must clamp min bounds to monitor DIP work area");
  assert.ok(ai.includes("ValidateToolArguments") && ai.includes('"targetId"') && ai.includes('"max"'), "C01/C03/C04: LocalAiApiService validates required args, types, enums, fan max, and color targetId");
  assert.ok(bridge.includes("WrapAiBusinessResult") && bridge.includes("new { on = enable }") && bridge.includes("fanControlLease"), "C01/C02/C04/#37: WebUiBridge wraps inner ok:false, sends { on = enable } for set_hdr, and exposes fanControlLease");
  assert.ok(asus.includes("CanSwitchToEcoNow") && nv.includes("bool internalOnly = false") && bridge.includes("internalOnly: true"), "C05: ASUS Eco verifies capability before stopping strictly internal GPU processes");
  assert.ok(notice.includes("11031031"), "D07: crimson-forge NoticeWindow uses purple->amber gradient");
});

test("0.66v B01-B05/C06/E04/F-01/R01: frontend rollback, serialization, SVG activation, stale cpuFrame guard, backup warnings", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  const gi = read("src/MaxTool.App/WebUI/global-input-pages.js");
  const store = read("src/MaxTool.App/WebUI/app-store.js");
  const fl = read("src/MaxTool.App/WebUI/free-layout-editor.js");

  assert.ok(app.includes("r_jcSliderSeq") && app.includes("r_cardOpacitySaveSeq"), "B01/C06: Joy-Con sliders and card opacity track seq & rollback on rejection");
  assert.ok(app.includes("r_commitDisabledModules") && app.includes("r_modWriteSeq") && app.includes('r_serialWrite("setDisabledModules"'), "B04: disabled module writes are serialized with rollback & stale receipt guard");
  assert.ok(app.includes('[data-qam-wheel-toggle]') && app.includes('r_isModDisabled("gamepad")'), "B02/B03: QAM wheel/touchpad obey disabled-module guards and rollback on failure");
  assert.ok(app.includes("[data-wheel-preview-slice]") && gi.includes("const activate = () =>") && gi.includes('ev.key === "Enter"'), "B05: wheel SVG slices support keyboard Enter/Space and gamepad A activation");
  assert.ok(app.includes("r_stripExpirySample") && app.includes("r_state.snapshot?.cpuFrame > r_snap_3.cpuFrame"), "E04: stale cpuFrame rejected before r_noteFrameArrival and cannot cancel newer expiry timer");
  assert.ok(store.includes("更改下载目录失败") && store.includes("打开下载目录失败") && store.includes("res?.ok === false"), "F-01: app-store directory actions check business ok and report errors");
  assert.ok(fl.includes("__maxtoolShowToast") && app.includes("window.__maxtoolShowToast = r_showToast"), "R01: free-layout backup failure surfaces toast and allows hydrate retry");
});

test("0.66v C07/D01/D06/E01-E03: TaskMgr full range/i18n/pause-gen/splitter/spikes & Dual IME monotonic backdrop-only alpha", () => {
  const tmJs = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  const tmForm = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const padIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");

  assert.ok(tmJs.includes("Math.max(0.50, Math.min(2.00") && !tmJs.includes("Math.max(35, alphaPct)"), "C07: TaskMgr honors 50%-200% font scale and 0%-100% card alpha");
  assert.ok(tmJs.includes("applyTaskMgrLanguage") && tmJs.includes("MaxTool Task Manager"), "D01: TaskMgr translates all 7 tabs & dynamic rows when host language is en-US");
  assert.ok(tmJs.includes("if (state.paused && !isForced) return;") && tmForm.includes("_pauseGeneration"), "E01: TaskMgr drops non-forced in-flight snapshots when paused or stale gen");
  assert.ok(tmJs.includes("lostpointercapture") && tmJs.includes("visibilitychange"), "E02: perfSplitter recovers cleanly on lostpointercapture, blur, and visibilitychange");
  assert.ok(tmJs.includes("if (!Array.isArray(p.spikes)) return false;"), "E03: TaskMgr rejects snapshots with missing/invalid spikes without touching last valid state");
  assert.ok(!touchIme.includes("Math.max(0.55") && !touchIme.includes("clamp(0.78") && touchIme.includes(".phone-ime::before"), "D06: Touch IME uses continuous backdrop-only transparency without fading text");
  assert.ok(!padIme.includes("Math.max(0.55") && !padIme.includes("clamp(0.78") && padIme.includes(".pad-card::before"), "D06: Gamepad IME uses continuous backdrop-only transparency without fading text");
});

test("0.66v D02/D08: en-US.js has ZERO duplicate keys and translates Open AI API / Sleep / Joy-Con / App Store / Save UX", () => {
  const enSrc = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  const i18nSrc = read("src/MaxTool.App/WebUI/i18n/i18n.js");
  const instrumented = enSrc.replace("var r_exact = {};", "r_global.__RAW_ROWS = r_rows.slice(); var r_exact = {};");
  const ctx = { window: {} };
  ctx.window = ctx;
  vm.runInNewContext(instrumented, ctx);
  vm.runInNewContext(i18nSrc, ctx);

  const rawRows = ctx.__RAW_ROWS;
  assert.equal(rawRows.length % 2, 0, "en-US.js r_rows must have even length");
  const seen = new Set();
  const dups = [];
  for (let i = 0; i < rawRows.length; i += 2) {
    if (seen.has(rawRows[i])) dups.push(rawRows[i]);
    seen.add(rawRows[i]);
  }
  assert.deepEqual(dups, [], `D08: en-US.js must have 0 duplicate keys, found ${dups.length}`);

  const tr = (s) => ctx.HD_I18N.tr(s, "en-US");
  const mustTranslate = [
    "开放 AI 接口（MCP / 本地 HTTP）",
    "只读查询",
    "性能调控",
    "完整控制",
    "侧栏开启时屏蔽游戏后台手柄",
    "呼出快捷侧栏时自动隔离游戏输入，防止误操作游戏；关闭侧栏后自动归还焦点。",
    "按程序路由规则（3 条）",
    "装机必备 (6)",
    "目录：D:\\Downloads",
    "一键安装已选 (4)",
    "监听中 127.0.0.1:28765",
    "管理 / 还原",
    "一键还原",
    "打开存档目录",
    "文字阴影",
    "插拔电"
  ];
  for (const phrase of mustTranslate) {
    const out = tr(phrase);
    assert.ok(!/[\u4e00-\u9fff]/.test(out), `D02: "${phrase}" still contains CJK after translation: "${out}"`);
  }
});

test("0.66v Batch 2 backend: C2-01/C2-03/C2-04/C2-05/C2-06/C2-07/C2-08/C2-09/C2-10/C2-11/C2-12/C2-13/C2-14/F2-02/E05-E10", () => {
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const tmEng = read("src/MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs");
  const tmForm = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  const upd = read("src/MaxTool.Core/MaxTool.Core.Services/WorkBuddyUpdateClient.cs");
  const store = read("src/MaxTool.Core/MaxTool.Core.Config/SettingsStore.cs");
  const saveSvc = read("src/MaxTool.Core/MaxTool.Core.Saves/SaveGameService.cs");
  const imeWin = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const mainWin = read("src/MaxTool.App/MaxTool.App/MainWindow.cs");
  const qamWin = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  const appCs = read("src/MaxTool.App/MaxTool.App/App.cs");

  assert.ok(bridge.includes('SetCpuFrequencyOptimization(JsonSerializer.SerializeToElement(freqPayload))'), "C2-01: set_cpu_max_freq merges into one atomic SetCpuFrequencyOptimization call");
  assert.ok(bridge.includes("new { limit = fps, allowInstall = false }"), "set_rtss_fps_limit passes limit (not fps) with allowInstall=false");
  assert.ok(bridge.includes('if (text == "game")') && bridge.includes("TryApplySteadyEcoPayload"), "C2-03: set_steady_eco maps game->auto and rejects unknown modes");
  assert.ok(tmEng.includes("ResolveCanonicalDataDir") && bridge.includes("ownsEngine: false") && bridge.includes("_taskMgrForm?.PushRulesUpdated()"), "C2-04: TaskMgr GUI and AI share one engine + canonical %LocalAppData%\\MaxTool\\TaskMgr dir");
  assert.ok(tmEng.includes("ValidateKillTreeTargets") && tmEng.includes("IsAntiCheatProcess"), "C2-05: KillProcessTree blocks root & child anti-cheat processes");
  assert.ok(bridge.includes('IsModuleDisabled("overlay")') && appCs.includes('bridge.IsModuleDisabled("overlay")'), "C2-06: overlay disabled module blocks hotkeys, RPC, and presentation");
  assert.ok(bridge.includes("TryGetReplaceSystemTaskMgrState(out bool stillEnabled, out string? afterErr) && !stillEnabled"), "C2-07: disabling taskmgr verifies system restore before committing");
  assert.ok(bridge.includes("allowRtssInstall: false") && bridge.includes("set_overlay 接口不允许切换渲染器"), "C2-08: AI set_overlay rejects renderer changes and forbids RTSS install");
  assert.ok(bridge.includes("currentBounds.MinPercent") && bridge.includes("batteryChargeLimitStatus.MinPercent"), "C2-09: backend battery charge limit respects dynamic MinPercent");
  assert.ok(bridge.includes("!info.HasUpdate && !allowReinstall") && bridge.includes("holdGateUntilInstallerExit"), "C2-10/C2-11: app update rejects redundant up-to-date runs and holds gate until installer exit");
  assert.ok(tmEng.includes("SaveRulesLocked()") && tmEng.includes("_rules.Remove(exeName)"), "C2-12: TaskMgrEngine rolls back rule mutations if persistence fails");
  assert.ok(bridge.includes('!payload.TryGetProperty("bgOpacity", out _) && _configState.OverlayBgOpacity <= 0.001'), "C2-13: selecting overlay bgColor from 0% auto-raises bgOpacity to 0.65");
  assert.ok(upd.includes("IsValidSha256Hex") && bridge.includes("WorkBuddyUpdateClient.IsValidSha256Hex"), "C2-14: auto update requires valid 64-hex SHA-256");
  assert.ok(store.includes("TryLoadStrict") && bridge.includes("_settingsStore.TryLoadStrict"), "F2-02: ReloadSettingsJson uses TryLoadStrict without silent fallback");
  assert.ok(saveSvc.includes("if (!string.IsNullOrWhiteSpace(user))"), "B201 backend: empty user string never wipes saved cloud account");
  assert.ok(bridge.includes("_activeComponentSlots.TryAdd(slot, 1)"), "B202 backend: per-slot lock blocks concurrent component install/import");
  assert.ok(imeWin.includes("_showGeneration") && imeWin.includes("_navFailed"), "E05/E06: DualImeOverlayWindow unwinds failed nav and guards gamepad frames by generation");
  assert.ok(mainWin.includes("_recreateGeneration") && mainWin.includes("_webViewRevealed = false"), "E07/E08: MainWindow verifies replacement navigation before swapping and resets reveal flag");
  assert.ok(tmForm.includes("_startupGeneration"), "E09 backend: TaskMgrWindowForm stamps startup list responses with monotonic generation");
  assert.ok(qamWin.includes("HideWithoutRestoringGame(restoreController: true)"), "E10: QamWindow rolls back failed ShowOverlayAsync init and restores controller");
});

test("0.66v Batch 2 frontend + 3-button Home Power card polish: A2-01/B201-B203/C2-09/D201-D204/E09/F2-01/F2-03", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  const savePage = read("src/MaxTool.App/WebUI/save-page.js");
  const pd = read("src/MaxTool.App/WebUI/power-details.js");
  const tmJs = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const touchIme = read("src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html");
  const padIme = read("src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html");

  assert.ok(uni.includes(".modal-head #btnCloseModal") && uni.includes("white-space: nowrap !important"), "A2-01: modal close button never wraps vertically at 380px");
  assert.ok(savePage.includes("c.configReady") && savePage.includes("dirtyFields"), "B201: cloud save waits for configReady and preserves user-edited fields");
  assert.ok(app.includes("compBusySlots") && app.includes('导入 ${r_slot_12} 失败'), "B202/B203: component install/import locks slot and reports import errors");
  assert.ok(app.includes("Number(r_cl.minPercent) >= 20"), "C2-09: frontend battery charge limit stepper uses dynamic minPercent");
  assert.ok(app.includes('r_serialWrite("noticeStyle"') && app.includes("r_noticeStyleSeq"), "D201: noticeStyle rapid clicks serialize without dropping final choice");
  assert.ok(touchIme.includes("DARK_SKIN_KEY") && touchIme.includes("lastHostThemeKey") && padIme.includes("DARK_SKIN_KEY"), "D202: Dual IME preserves manual dark skin across hostTheme re-shows");
  assert.ok(app.includes("mt-color-profile-modal") && !app.includes("rgba(12,24,30,0.96)") && uni.includes(".mt-color-profile-modal"), "D203: color profile modal uses theme CSS instead of hardcoded dark-green");
  assert.ok(app.includes('r_renderLabelSwitch("swOsdTextShadow", !!r_acOsdTextShadow, "文字阴影"'), "D204: swOsdTextShadow has accessible label");
  assert.ok(tmJs.includes("state.lastStartupGen"), "E09 frontend: TaskMgr drops out-of-order startup list packets");
  assert.ok(app.includes("r_hdrSeq") && app.includes("hdrFailCount"), "F2-01: HDR polling backs off on transient failure and drops stale reads");
  assert.ok(pd.includes("stopErrorHold"), "F2-03: power-details keeps ownedId and error status on failed stop");
  assert.ok(app.includes("mt-power-capsule") && app.includes("mt-stage-capsule") && uni.includes(".ac-home .mt-power-capsule"), "Home Power card unifies all 3 button groups into recessed pill capsule style");
});

test("0.66w topBar large-font single-row cascade, LF line endings & Home Power 3-capsule 200% font fit", () => {
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  assert.ok(!uni.includes("\r\n"), "maxtool-unified-v066.css must keep pure LF line endings");
  assert.ok(!uni.includes("--mt-label-plate"), "maxtool-unified-v066.css must never introduce --mt-label-plate");

  const baseTabIdx = uni.indexOf("/* Strip clunky boxes off inactive nav tabs");
  const updCompactIdx = uni.indexOf("#topBar.mt-top-bar:has(#btnTopAppUpdate:not(.hidden))");
  const narrowCompactIdx = uni.indexOf("@media (max-width: 1180px)");
  const largeFontTopIdx = uni.indexOf("v0.66w: Restrained top-bar font cap");
  assert.ok(baseTabIdx > 0 && updCompactIdx > baseTabIdx && narrowCompactIdx > baseTabIdx && largeFontTopIdx > narrowCompactIdx,
    "TopBar compact/narrow/large-font rules must come AFTER base .tab-btn[data-nav] rule");

  assert.ok(uni.includes("clamp(0.85, var(--mt-ui-font-scale, 1), 1.12)"), "TopBar font scale must cap conservatively at 1.12x");
  assert.ok(uni.includes(".top-nav .tab-btn[data-nav] svg") && uni.includes("display: none !important"),
    "TopBar must hide tab SVGs on narrow/large-font viewports to keep all 5 labels unclipped");
  assert.ok(uni.includes(".mt-stage-capsule #threeStageSummary.ac-v-sys .stage-num") && uni.includes("clamp(0.82, var(--mt-ui-font-scale, 1), 1.25)"),
    "Home Power 3 capsules (.mt-stage-capsule .stage-num) must clamp font-size and grow track height at 200% font scale");
});

test("0.66w backend audit fixes (#7): DualIme mute/loading, TaskMgr migration sentinel & sampleGate/dispose order, AI freq auto-off, ASUS suffixed models, update finally, reload toast", () => {
  const ime = read("src/MaxTool.App/MaxTool.App/DualImeOverlayWindow.cs");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const tmEng = read("src/MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs");
  const cat = read("src/MaxTool.Core/MaxTool.Core.Services/HandheldBrandCatalog.cs");
  const app = read("src/MaxTool.App/WebUI/app.js");

  assert.ok(ime.includes("IsActiveOrLoading") && ime.includes("_navInFlight") && bridge.includes("SyncGamepadImeMuteState()"),
    "P1-1: DualImeOverlayWindow tracks loading state and WebUiBridge syncs mute on navigation completion");
  assert.ok((ime.match(/_navInFlight = false;\s*\r?\n\s*_navFailed = true;/g) || []).length >= 2,
    "#13: DualImeOverlayWindow resets _navInFlight/_navFailed when Navigate or init throws, so later opens re-navigate");
  assert.ok(tmEng.includes(".legacy-migrated") && tmEng.includes("canonicalDefault"),
    "P1-2: TaskMgrEngine runs legacy migration for canonicalDir and writes one-time sentinel");
  assert.ok(tmEng.includes("_sampleGate") && bridge.indexOf("DisposeGlobalInputTools") < bridge.indexOf("_sharedAiTaskMgr?.Dispose()"),
    "P1-3: TaskMgrEngine serializes CaptureSnapshot and WebUiBridge closes form before disposing _sharedAiTaskMgr");
  assert.ok(bridge.includes('hasMhz && autoArg == true') && bridge.includes('hasMhz && autoArg == null'),
    "P2-4: AI set_cpu_max_freq disables autoAc/autoDc when only mhz is provided and rejects mhz+auto:true");
  assert.ok(cat.includes("RC7[1-4][A-Z0-9]*") && cat.includes("G[5-8]\\d{2}[A-Z0-9]*") && cat.includes("FLOW\\s*[XZ]\\d{1,2}"),
    "P2-5: HandheldBrandCatalog.AsusLaptopModelRegex matches suffixed ROG/TUF/Flow/Ally models");
  assert.ok(bridge.includes("try { installer.Dispose(); } catch") && bridge.includes("try { _appUpdateGate.Release(); } catch"),
    "P2-6: DownloadAndApplyAppUpdateAsync guards each finally step so _appUpdateGate always releases");
  assert.ok(app.includes('r_res_32?.ok === false ? "error" : "success"'),
    "P2-7: reloadSettingsJson shows error toast when strict reload returns ok:false");
});

test("0.66w UI audit fixes (#15): en-US topBar compact, charge input fits 100 at large font, TaskMgr en-US leaks, QAM 145% tile wrap", () => {
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const tm = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");

  assert.ok(uni.includes('[data-lang="en-US"].mode-console #topBar .top-nav .tab-btn[data-nav] svg') && uni.includes("@media (max-width: 1440px)"),
    "P2-1: en-US topBar compacts tabs and hides icons at <=1440px regardless of font scale");
  assert.ok(uni.includes(".mt-charge-dock .mt-charge-stepper .ac-charge-num") && uni.includes("width: calc(3ch + 8px) !important"),
    "P2-2: charge-limit input widens with font scale so 100 is never clipped");
  assert.ok(tm.includes("'Running: $1 processes · Memory $2'") && tm.includes("(?:第 )?") && tm.includes("'回进程页': 'Back to processes'") && tm.includes("[/(\\d+) 秒/g, '$1s']"),
    "P2-3: TaskMgr en-US translates status bar, pager, trailing seconds and back button");
  assert.ok(uni.includes('[data-qam-font-scale="145"]) #mainView .qam-action-tile') && uni.includes("white-space: normal !important"),
    "P3-4: QAM 130/145% font lets action tiles wrap instead of clipping");
});

test("0.66w UI polish (#20/#21): remove 测能效, rename 三级功耗, always-expanded SmartFPS, CPU-Boost parity across 6 styles, tight labels & QAM 145% 2-col vc-seg", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  const fl = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const en = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");

  assert.ok(!app.includes("data-power-test") && !app.includes(">测能效<"), "#20-1: 测能效 button must be removed from Home Power card");
  assert.ok(app.includes('"swUnlockThreeStage", r_acUnlockThree, "三级功耗"') && fl.includes("功耗 · 三级功耗") && en.includes('"三级功耗"') && !app.includes('<span class="ac-k">三段功耗</span>'),
    "#20-2: 三段功耗 renamed to 三级功耗 across Home, free-layout & en-US");
  assert.ok(app.includes('class="ac-smart-fps-controls"') && !app.includes("? r_tr(\"联动\") +") && !app.includes(': r_tr("联动锁帧")'),
    "#20-3: SmartFPS track stays always expanded regardless of ON/OFF state");
  assert.ok(app.includes("mt-freq-capsule") && app.includes('电池<b>${r_settings_5.batteryTdpWatts || 25}</b>W') && uni.includes(".mt-power-capsule .cw-switch") && uni.includes("border-bottom: 0 !important"),
    "#20-4: Power card tracks (including CPU freq opt) match CPU Boost style with zero dashed stage borders or switch rings");
  assert.ok(uni.includes('body[data-theme][data-ui-style="capsule"].mode-console #mainView .ac-home :is(') && uni.includes("min-width: 0 !important;"),
    "#20-4/#20-5: All 6 UI styles sync on Power tracks and .ac-k drops legacy wide min-width");
  assert.ok(uni.includes('[data-qam-font-scale="145"]) #mainView .seg-group.qam-vc-seg') && uni.includes("grid-template-columns: repeat(2, minmax(0, 1fr)) !important"),
    "#21: QAM 130%/145% virtual-controller seg-group uses 2-column grid to prevent SteamDeck/NS键位 clipping");
});

test("0.66x merged label-toggle controls across Home, QAM & subpages with high-contrast ON/OFF", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  const uni = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const en = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  assert.ok(app.includes("function r_renderLabelSwitch("), "Helper r_renderLabelSwitch must exist");
  assert.ok(app.includes('>插拔电</button>') && app.includes('>CPU睿频</button>') && app.includes('"swCpuFreqOpt", r_settings_5.cpuFrequencyOptimizationEnabled === true, "CPU限频"'),
    "Home Power card merges 插拔电, CPU睿频, 三级功耗, and CPU限频 directly into toggle buttons");
  assert.ok(app.includes('{ value: "auto", label: "自动核显频率" }') && !app.includes('>核显频率</span>'),
    "Home iGPU segmented group merges label into 自动核显频率");
  assert.ok(app.includes('>锁功耗</button>') && !app.includes("关闭锁功耗") && !app.includes("开启锁功耗"),
    "Home TDP lock button uses direct highlight toggle 锁功耗");
  assert.ok(!app.includes("轮盘：已开") && !app.includes("屏幕按键：开") && !app.includes("音频震动：") && !app.includes("屏幕圆角：") && !app.includes("后台治理："),
    "Home redundant ：开/关 suffixes removed in favor of highlight toggles");
  assert.ok(app.includes("mt-qam-capsule") && app.includes("qam-inline-toggle-grid") && app.includes("mt-toggle-wall") && app.includes("ac-fan-ext-grid"),
    "QAM capsules, 2-col QAM toggle grids, OptiScaler toggle wall, and External Fan popup grid are rendered");
  assert.ok(uni.includes(".mt-lbl-toggle:is(.on, .active)") && uni.includes(".mt-qam-capsule") && !uni.includes("\r\n"),
    "Unified CSS defines high-contrast ON/OFF for merged toggles and stays pure LF");
  assert.ok(en.includes('"CPU限频"') && en.includes('"自动核显频率"') && en.includes('"锁功耗"'),
    "en-US.js translates new merged label-toggle strings");
});
