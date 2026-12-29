"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("0.70 displays the assembly version consistently without losing the trailing zero", () => {
  const src = read("src/MaxTool.App/WebUI/app.js");
  const fn = src.slice(src.indexOf("function r_displayAppVersion("), src.indexOf("function r_syncTopAppVersionChip("));
  const display = require("node:vm").runInNewContext(fn + "\nr_displayAppVersion");
  for (const [input, expected] of [["0.7.1","0.71"],["0.7.0","0.70"],["0.70","0.70"],["0.6.9","0.69"],["0.6.0-g","0.60g"],["1.0.0","1.0.0"]])
    assert.equal(display(input), expected);
  assert.ok(src.includes('r_verSubEl.textContent = "v" + r_displayAppVersion(r_verText)'));
});

test("Home cards merge Refresh/HDR into Audio & Display and add TaskMgr to Locks & Quick Tools", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const slimStart = appJs.indexOf('<section class="ac-card ac-card-slim">');
  const slimEnd = appJs.indexOf("</section>", slimStart);
  const slimHtml = appJs.slice(slimStart, slimEnd);
  assert.ok(slimHtml.includes("快捷锁定与工具"), "right card should be renamed to 快捷锁定与工具");
  assert.ok(slimHtml.includes('id="btnHomeWifiToggle"') && !slimHtml.includes('id="btnTaskMgrToggle"'), "right card should replace duplicate TaskMgr button with Wi-Fi toggle");
  assert.ok(!slimHtml.includes("data-refresh-hz"), "refresh rate must move out of right card");
  assert.ok(!slimHtml.includes('id="btnHdrToggle"'), "HDR toggle must move out of right card");

  const avStart = appJs.indexOf('<section class="ac-card ac-av-card">');
  const avEnd = appJs.indexOf("</section>", avStart);
  const avHtml = appJs.slice(avStart, avEnd);
  assert.ok(avHtml.includes("影音与显示"), "left card should be renamed to 影音与显示");
  assert.ok(avHtml.includes('id="btnHdrToggle"'), "left card must include HDR toggle");
  assert.ok(avHtml.includes('id="btnHomeColorProfile"'), "left card must expose color profile button in-place without expanding card");
  assert.ok(avHtml.includes("data-refresh-hz"), "left card must include refresh rate selector");
  assert.ok(avHtml.includes("[0, 50, 100]"), "volume quick chips compacted to 3 (0/50/100)");
  assert.ok(avHtml.includes("[0, 50, 100]") && avHtml.includes("data-home-bright-set"), "brightness quick chips compacted to 3 (0/50/100)");
  assert.ok(appJs.includes('r_rpc("openTaskManager", { toggleIfOpen: true })'), "TaskMgr button must call openTaskManager RPC with toggleIfOpen");

  const css = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.ok(avHtml.includes("ac-av-refresh-inline"), "refresh rate should be inline in av card header");
  assert.ok(css.includes(".ac-av-head-btns"), "av card header button group styles present");
  assert.ok(css.includes('[data-home-card="charge"]'), "compact single-row battery card CSS present");
  assert.ok(css.includes('[data-home-card="display"] .ac-kbl-row'), "high-specificity 3x2 right card grid CSS present");
});

test("Built-in MaxTool Task Manager is integrated into solution, host, CLI, and toolbox", () => {
  const sln = read("MaxTool.sln");
  assert.ok(sln.includes("MaxTool.TaskMgr.Core"), "sln must include MaxTool.TaskMgr.Core");
  const csproj = read("src/MaxTool.App/MaxTool.App.csproj");
  assert.ok(csproj.includes("MaxTool.TaskMgr.Core.csproj"), "MaxTool.App must reference MaxTool.TaskMgr.Core");
  assert.ok(fs.existsSync(path.join(root, "src/MaxTool.App/WebUI/taskmgr/taskmgr.js")), "WebUI/taskmgr/taskmgr.js must exist");
  assert.ok(fs.existsSync(path.join(root, "src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs")), "TaskMgrWindowForm.cs must exist");
  const program = read("src/MaxTool.App/MaxTool.App/Program.cs");
  assert.ok(program.includes('"--taskmgr"'), "Program.cs must support --taskmgr");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridge.includes('case "openTaskManager":') && bridge.includes('case "toggleTaskManager":'), "WebUiBridge must register TaskMgr RPCs");
  assert.ok(bridge.includes("OpenOrFocusTaskManagerAsync"), "WebUiBridge must manage single TaskMgr instance");
});

test("Keyboard and gamepad shortcuts wire Touch IME, Gamepad IME, and Task Manager end-to-end", () => {
  const settings = read("src/MaxTool.Core/MaxTool.Core.Models/AppSettings.cs");
  for (const prop of ["TouchImeGamepadCombo", "GamepadImeGamepadCombo", "TaskMgrGamepadCombo", "TouchImeHotkey", "GamepadImeHotkey", "TaskMgrHotkey"]) {
    assert.ok(settings.includes(prop), `AppSettings missing ${prop}`);
  }

  const hub = read("src/MaxTool.App/MaxTool.App.Native/InputHubService.cs");
  for (const sym of ["HotkeyTouchImeId = 20749", "HotkeyGamepadImeId = 20750", "HotkeyTaskMgrId = 20751", "TouchImeToggleRequested", "GamepadImeToggleRequested", "TaskMgrToggleRequested"]) {
    assert.ok(hub.includes(sym), `InputHubService missing ${sym}`);
  }

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  for (const sym of ['case "touchIme":', 'case "gamepadIme":', 'case "taskMgr":', "OnTouchImeHotkeyTriggered", "OnGamepadImeHotkeyTriggered", "OnTaskMgrHotkeyTriggered"]) {
    assert.ok(bridge.includes(sym), `WebUiBridge missing ${sym}`);
  }

  const appJs = read("src/MaxTool.App/WebUI/app.js");
  for (const sym of ['slot: "touchIme"', 'slot: "gamepadIme"', 'slot: "taskMgr"', "swComboTouchIme", "swComboGamepadIme", "swComboTaskMgr", "btnRecordTouchImeCombo", "btnRecordGamepadImeCombo", "btnRecordTaskMgrCombo"]) {
    assert.ok(appJs.includes(sym), `app.js missing ${sym}`);
  }
});

test("Appearance mini preview curve box and vertical top-right poster action pills", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.ok(appJs.includes("mt-ap-mini-curve-box"), "appearance preview must wrap curve in styled container");
  assert.ok(appJs.includes("apCurveArea"), "appearance preview curve must define area gradient");
  assert.ok(appJs.includes("mt-ap-mini-pills"), "appearance preview left card must include power stage pills");

  const css = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.ok(css.includes(".poster-cell > .mt-poster-actions"), "poster actions must use high-specificity override");
  assert.match(css, /\.poster-cell\s*>\s*\.mt-poster-actions[\s\S]*?flex-direction:\s*column\s*!important/, "poster actions must stack vertically");
});

test("Windows 11 shortcut-arrow rule ensures transparent blank.ico, refreshes shell, and restores in windows-default", () => {
  const tuning = read("src/MaxTool.App/MaxTool.App.Native/WindowsOptimizeGameTuning.cs");
  const ruleStart = tuning.indexOf('new Rule("explorer.shortcut-arrow"');
  const ruleEnd = tuning.indexOf("new Rule(", ruleStart + 10);
  const ruleBlock = tuning.slice(ruleStart, ruleEnd);
  assert.ok(ruleBlock.includes("CreateKeyIfMissing: true"), "explorer.shortcut-arrow must create Shell Icons key if missing");
  assert.ok(tuning.includes("EnsureTransparentBlankIco"), "must ensure transparent blank.ico exists before writing registry");
  assert.ok(tuning.includes("BuildTransparentIco32"), "must build valid 32x32 transparent .ico");
  assert.ok(tuning.includes("SHChangeNotify"), "must notify Explorer to refresh icon overlays");
  assert.ok(tuning.includes('"HKEY_LOCAL_MACHINE"'), "must guard live HKLM writes before touching C:\\Windows\\blank.ico");

  const service = read("src/MaxTool.App/MaxTool.App.Native/WindowsOptimizeService.cs");
  const defStart = service.indexOf('new CuratedSpec("windows-default"');
  const defEnd = service.indexOf("});", defStart);
  const defBlock = service.slice(defStart, defEnd);
  assert.ok(defBlock.includes('new PreferenceValue("explorer.shortcut-arrow", "absent")'), "windows-default must restore explorer.shortcut-arrow to absent");
});

test("TaskMgr titlebar dblclick, brand logo, Win11 chart polish, and live MaxTool theme/telemetry sync", () => {
  const html = read("src/MaxTool.App/WebUI/taskmgr/index.html");
  assert.ok(html.includes("https://taskmgr-assets.local/maxtool-logo.png"), "must render MaxTool brand logo in titlebar");
  assert.ok(html.includes('<option value="follow">跟随 MaxTool</option>'), "must default to follow MaxTool theme");
  assert.ok(html.includes('class="tm-resize-edge is-se" data-resize="bottomRight"'), "must provide 8-direction resize handles");
  for (const tid of ["aurora", "nebula-violet", "emerald-tactical", "crimson-forge", "crimson-shadow", "frost", "liquid-light", "oat-honey"]) {
    assert.ok(html.includes(`value="${tid}"`), `theme selector missing ${tid}`);
  }

  const css = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.css");
  assert.ok(css.includes("::-webkit-scrollbar"), "must style ultra-thin Fluent scrollbar");
  assert.ok(css.includes("@media (max-width: 980px)"), "must include responsive narrow-window breakpoint");
  assert.ok(css.includes("grid-template-columns: auto minmax(68px, auto)"), "spec-list must use single-column aligned grid to prevent clipping");
  for (const tid of ["aurora", "nebula-violet", "emerald-tactical", "crimson-forge", "crimson-shadow", "frost", "liquid-light", "oat-honey"]) {
    assert.ok(css.includes(`body[data-theme="${tid}"]`), `taskmgr.css missing palette for ${tid}`);
  }

  const js = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  assert.ok(js.includes("addEventListener('dblclick'") && js.includes("action: 'winMax'"), "titlebar must toggle maximize/restore on dblclick");
  assert.ok(js.includes("Math.hypot(") && js.includes("dragPending"), "titlebar drag must use threshold so dblclick is never swallowed");
  assert.ok(js.includes("action: 'resizeStart'"), "resize handles must forward resizeStart to WinForms");
  assert.ok(js.includes("window.addEventListener('resize'"), "charts must redraw cleanly on window resize");
  assert.ok(js.includes("msg.type === 'windowState'"), "must sync maximize/restore button icon");
  assert.ok(js.includes("msg.type === 'hostAppearance'"), "must sync MaxTool host theme/style live");
  assert.ok(js.includes("createLinearGradient"), "charts must use vertical gradient fill");

  const homeCss = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.ok(homeCss.includes('#appShell #mainView .ac-home[data-home-layout] .ac-col > [data-home-card="charge"].mt-quick-charge'), "charge card must use unbeatable specificity for single-row layout");
  assert.ok(homeCss.includes("flex-wrap: nowrap !important;"), "charge card must never wrap onto second line");

  const form = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  assert.ok(form.includes("MaximizedBounds = Screen.FromHandle(Handle).WorkingArea"), "maximize must respect taskbar working area");
  assert.ok(form.includes("WS_THICKFRAME") && form.includes("WM_NCCALCSIZE") && form.includes('case "resizeStart":'), "must enable native borderless resize");
  assert.ok(form.includes("taskmgr-assets.local"), "must map WebUI/assets for brand icon");
  assert.ok(form.includes("DWMWA_USE_IMMERSIVE_DARK_MODE"), "must sync DWM dark mode attribute");
  assert.ok(form.includes("public void SyncHostAppearance("), "must expose live theme sync method");

  const bridge = read("src/MaxTool.App/MaxTool.App.TaskMgr/MaxToolTaskMgrBridge.cs");
  assert.ok(bridge.includes("EnrichGpuTelemetry") && bridge.includes("EnrichHardwareSnapshot") && bridge.includes("OnRuleChanged"), "bridge must enrich GPU/CPU telemetry and rule callbacks");
  const webBridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(webBridge.includes("SyncTaskMgrHostAppearance()"), "WebUiBridge must push theme/style/language updates to open TaskMgr");

  // Win11 Task Manager parity: column resize/reorder, splitter, Ctrl-freeze, shortcuts, Properties
  assert.ok(js.includes("wireTableHeaderInteractions") && js.includes("hitTestDivider") && js.includes("setPointerCapture"), "must use full-height divider hit-testing with pointer capture");
  assert.ok(js.includes("colDragGhost") && js.includes("is-drop-right") && js.includes("ctrlHeld"), "must render drop indicator and Ctrl temporary freeze");
  assert.ok(js.includes("e.key === 'Delete'") && js.includes("e.key === 'F5'") && js.includes("e.key === 'ArrowDown'"), "must support native keyboard shortcuts");
  assert.ok(js.includes("openProperties") && js.includes("searchOnline") && js.includes("perfSplitter"), "must support Properties, Search Online, and performance splitter");
  assert.ok(css.includes("table-layout: fixed") && css.includes(".col-resize-guide") && css.includes(".perf-splitter"), "CSS must support fixed-layout resizable columns and splitter");
  assert.ok(css.includes("clamp(150px, var(--perf-nav-w, 210px), 48%)"), "narrow breakpoint must not hard-cap splitter at 230px");
  const models = read("src/MaxTool.TaskMgr.Core/Models/TaskMgrModels.cs");
  assert.ok(models.includes("ProcColWidths") && models.includes("PerfNavWidth") && models.includes("WindowMaximized"), "settings model must persist column widths, splitter, and window state");
  assert.ok(form.includes('case "openProperties":') && form.includes('case "searchOnline":') && form.includes('case "forceRefresh":'), "form must handle Properties, Search Online, and Force Refresh");

  // 8 Win11 enhancements: Priority/Affinity, SwitchTo/Restart, Run-as-Admin/Browse, Per-Disk, Summary, GroupByType, GPU 4-Engine, Memory details
  assert.ok(js.includes("openAffinityModal") && js.includes("switchToProc") && js.includes("restartProc"), "must support priority/affinity dialog, switchTo, and restart");
  assert.ok(js.includes("btnGroupByType") && js.includes("group-header-row") && js.includes("toggleSummaryMode"), "must support type grouping and mini summary view");
  assert.ok(js.includes("gpu-eng-grid") && js.includes("engine3dPercent") && js.includes("memoryCommittedGb"), "must support GPU 4-engine charts and memory details");
  assert.ok(!js.includes("🍃 开启效率模式") && !js.includes("❄ 冻结进程") && !js.includes("🧹 定向瘦身内存"), "context menu must be free of leftover emojis");
  assert.ok(html.includes("runAsAdmin") && html.includes("btnBrowseRunExe") && html.includes("btnOpenServices") && html.includes("btnOpenResmon"), "run modal and perf bar must include admin, browse, services, and resmon");
  assert.ok(models.includes("DiskPerfInfo") && models.includes("Engine3dPercent") && models.includes("MemoryCommittedGb"), "core models must expose per-disk, GPU 4-engine, and memory detail fields");

  // Full preference persistence & clean CPU logical-core tiles with context-menu toggles
  for (const field of ["WindowLeft", "WindowTop", "LastPage", "LastPerfTab", "CpuView", "GpuView", "ShowCoreLabels", "ShowCorePercent", "SidebarCollapsed", "ProcFilter", "ProcSortKey", "ProcSortDir", "DetailSortKey", "DetailSortDir", "StartupSortKey", "StartupSortDir"]) {
    assert.ok(models.includes(field), `TaskMgrSettingsDto missing ${field}`);
  }
  assert.ok(form.includes("SaveWindowBoundsNow") && form.includes("_boundsSaveTimer") && form.includes("if (_summaryMode)"), "form must debounce-save window bounds and guard summary mode");
  assert.ok(js.includes("showCoreLabels: false") && js.includes("showCorePercent: false"), "CPU core tile overlays must default to hidden");
  assert.ok(js.includes("显示核心编号") && js.includes("显示核心占比"), "CPU right-click menu must allow toggling core labels and percentages");

  // Win11 TaskMgr 0.5s/1s/4s + 60-point sliding window + clean snapped nominal frequencies
  assert.ok(models.includes("public int RefreshMs { get; set; } = 1000;"), "default RefreshMs must match Win11 1000ms");
  const pdh = read("src/MaxTool.TaskMgr.Core/Services/GpuPdhSampler.cs");
  assert.ok(pdh.includes("Math.Clamp(refreshMs, 500, 5000)"), "PDH sampler lower bound must allow 500ms high speed");
  const eng = read("src/MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs");
  assert.ok(eng.includes("MaxHistoryPoints = 900"), "15-min ring buffer at 1s must hold 900 points");
  const hwSampler = read("src/MaxTool.TaskMgr.Core/Services/HardwarePerfSampler.cs");
  assert.ok(hwSampler.includes("Math.Round(mhz / 50.0) * 50"), "BaseSpeedGhz must snap BCLK drift to 50MHz");
  assert.ok(form.includes("NormalizeRefreshMs"), "TaskMgrWindowForm must normalize legacy refresh rates");
  assert.ok(html.includes('value="500"') && html.includes('value="1000"') && html.includes('value="4000"'), "refresh rate options must match Win11 0.5s/1s/4s");
  assert.ok(js.includes("const PERF_WINDOW_POINTS = 60;") && js.includes("formatWindowDuration") && js.includes("sliceWindow") && js.includes("toFixed(2)} GHz"), "charts must use fixed 60-point sliding window and 2-decimal BaseSpeedGhz");
  assert.ok(webBridge.includes("SnapNominalMhz") && webBridge.includes("RoundToStepMhz") && webBridge.includes("CpuFreqTdpAnchors"), "WebUiBridge must snap nominal CPU freqs and use piecewise TDP curve");
});

test("G1617-01 adaptation, portrait orientation preservation, and GPD V1 back-key wording", () => {
  const sysCtrl = read("src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs");
  assert.ok(sysCtrl.includes("DmDisplayOrientation = 0x00000080u"), "must define DM_DISPLAYORIENTATION");
  assert.ok(sysCtrl.includes("DisplayModeFieldsWithOrientation = 0x00580080u"), "must define combined display mode field mask with orientation");
  assert.ok(sysCtrl.includes("win32Mode.Rotation = target.Rotation;") && sysCtrl.includes("win32Mode.FieldMask |= DmDisplayOrientation;"), "CommitDisplayMode must preserve display orientation");

  const envProbe = read("src/MaxTool.App/MaxTool.App.Native/EnvironmentProbe.cs");
  assert.ok(envProbe.includes("GpdBoardHardwareCatalog.Match(") && envProbe.includes("HandheldBrandCatalog.Match("), "EnvironmentProbe must reuse board and handheld catalogs");
  assert.ok(!envProbe.includes('("G1622-01", "GPD WIN 4（内置适配）")'), "must not mislabel G1622-01 as GPD WIN 4");
  assert.ok(envProbe.includes("已按探测通道启用基础功能"), "unmatched boards with active channels must not claim read-only mode");

  const webBridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(webBridge.includes("GpdBoardHardwareCatalog.Match(mfg, prod, text)") && webBridge.includes("HandheldBrandCatalog.Match(mfg, prod, text)"), "IsHandheldClass must check both catalogs");
  assert.ok(webBridge.includes('"G1617"'), "IsHandheldClass must recognize G1617");

  const capMatrix = read("src/MaxTool.Core/MaxTool.Core.Services/HardwareCapabilityMatrix.cs");
  assert.ok(capMatrix.includes("GPD 主板已识别，未检测到 V2 手柄 (2F24:0137)"), "must distinguish GPD V1 boards from non-GPD machines");
});

test("A+B+C telemetry fusion, ghost device cleanup, and Win11 TaskMgr parity", () => {
  const hw = read("src/MaxTool.TaskMgr.Core/Services/HardwarePerfSampler.cs");
  assert.ok(hw.includes("virtualFallback") && hw.includes("candidates.Count > 0 ? candidates : virtualFallback"), "virtual GPUs like Parsec must be excluded when physical GPUs exist");
  assert.ok(hw.includes("ComputeAcceleratorClassRegPath") && !hw.includes("WHERE Name LIKE '%NPU%'"), "NPU detection must use ComputeAccelerator class registry, never WHERE Name LIKE %NPU%");
  assert.ok(!hw.includes("new PerformanceCounter("), "HardwarePerfSampler must not use managed PerformanceCounter");
  assert.ok(hw.includes("SharedCpuPerfSampler.Shared.Sample()"), "HardwarePerfSampler must share CPU sampler");

  const diskPdh = read("src/MaxTool.TaskMgr.Core/Services/DiskPdhSampler.cs");
  assert.ok(diskPdh.includes("Avg. Disk sec/Transfer") && diskPdh.includes("PdhGetFormattedCounterArrayW"), "DiskPdhSampler must collect avg response time via native PDH");

  const amd = read("src/MaxTool.App/MaxTool.App.Native/AmdGpuTelemetryService.cs");
  assert.ok(!amd.includes("new PerformanceCounter(") && amd.includes("PdhGetFormattedCounterArrayW"), "AmdGpuTelemetryService must drop managed PerformanceCounter and use native PDH");

  const sysCtrl = read("src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs");
  assert.ok(sysCtrl.includes("SharedCpuPerfSampler.Shared.Sample()"), "SystemControlService must share CPU sampler");
  assert.ok(sysCtrl.includes("GetTaskMgrSeedHistory"), "SystemControlService must expose 60s seed history");

  const bridge = read("src/MaxTool.App/MaxTool.App.TaskMgr/MaxToolTaskMgrBridge.cs");
  assert.ok(bridge.includes("ReadTaskMgrDgpuTelemetry(gpu.LuidKey, gpu.NvidiaPhysicalLuids)") && bridge.includes("gpu.VendorId != 0x10DE") && bridge.includes("DgpuTelemetryContract.IsFresh") && bridge.includes("IgpuTempC") && bridge.includes("GetSeedHistory()"), "bridge must enrich unique fresh dual GPUs and seed 60s history");

  const js = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  assert.ok(js.includes("mem-comp-bar") && js.includes("diskRateCanvas") && js.includes("gpuDedMemCanvas") && js.includes("gpuShMemCanvas"), "UI must render Win11 memory composition, disk rate, and GPU VRAM charts");
  assert.ok(js.includes("虚拟化：") && js.includes("插槽：") && js.includes("平均响应时间"), "UI must include Win11 CPU virtualization, sockets, and disk avg response time");

  const html = read("src/MaxTool.App/WebUI/taskmgr/index.html");
  const form = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  assert.ok(html.includes("?v=20261229v072c") && form.includes("?v=20261229v072c"), "TaskMgr cache stamp must be bumped to 20261229v072c");
});

test("TaskMgr fast open, shared WebView2 env, and zero swallowed clicks", () => {
  const hw = read("src/MaxTool.TaskMgr.Core/Services/HardwarePerfSampler.cs");
  assert.ok(!hw.includes("Win32_PnPSignedDriver"), "HardwarePerfSampler must not run blocking Win32_PnPSignedDriver WMI");
  assert.ok(hw.includes("ComputeAcceleratorClassRegPath") && hw.includes("LoadSlowStaticMetadataAsync"), "HardwarePerfSampler must read NPU from registry fast and defer slow WMI");

  const eng = read("src/MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs");
  assert.ok(eng.includes("CaptureSnapshot(bool includeProcessList = true)"), "TaskMgrEngine must allow skipping process list when on performance page");

  const form = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  assert.ok(form.includes("_sharedEnvProvider") && form.includes('case "setPage":') && form.includes("_snapshotInFlight"), "TaskMgrWindowForm must share WebView2 env, support setPage, and guard re-entrancy");
  assert.ok(form.includes("if (_closing || IsDisposed || _webView.CoreWebView2 == null) return;"), "TaskMgrWindowForm must guard CoreWebView2 null before setup");

  const webBridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(webBridge.includes("sharedEnvProvider:") && webBridge.includes("_taskMgrOpening"), "WebUiBridge must pass shared WebView2 env and guard rapid re-entry");

  const js = read("src/MaxTool.App/WebUI/taskmgr/taskmgr.js");
  assert.ok(js.includes("_perfNavSig") && js.includes("_perfDetailSig") && js.includes("_procHeadSig") && js.includes("_detailHeadSig") && js.includes("_startupHeadSig") && js.includes("data-pv=") && js.includes("pointerDown") && js.includes("action: 'setPage'") && js.includes("nav.addEventListener('click'"), "taskmgr.js must avoid rebuilding nav/detail/thead, support keyboard/a11y click, and defer DOM updates while clicking");

  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  assert.ok(
    enUs.includes('"实时桌面预览"') &&
    enUs.includes('"外观快捷定制"') &&
    enUs.includes('"柔光极简"') &&
    enUs.includes('"弱化边框，选中高对比"') &&
    enUs.includes('"屏幕圆角"') &&
    enUs.includes('"圆角半径与角块颜色"') &&
    enUs.includes('"未启用（5 – 160 px）"') &&
    enUs.includes('"弹窗提示与样式"') &&
    enUs.includes('"低电提醒(20%)"') &&
    enUs.includes('"实机预览："') &&
    enUs.includes('"本次更新内容"') &&
    enUs.includes('"忽略此版本"'),
    "en-US.js must translate all Appearance Studio and update modal strings"
  );
});

test("0.64 eGPU reconnect monitoring self-heal and Option A update changelog popup", () => {
  const nvAttach = read("src/MaxTool.App/MaxTool.App.Native/NvidiaExternalAttachment.cs");
  assert.ok(nvAttach.includes("nvmlShutdown()") && nvAttach.includes("internal static void ResetNvml()"), "NvidiaExternalAttachment must support synchronized NVML shutdown/reset");

  const nvSvc = read("src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs");
  assert.ok(nvSvc.includes("public void ResetNvml()") && !nvSvc.includes("nvidiaGpuSensors.Ok = true;") && nvSvc.includes("NvidiaExternalAttachment.ResetNvml()"), "NvidiaGpuService must reset both NVML handles and avoid false Ok=true");

  const sysCtrl = read("src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs");
  assert.ok(sysCtrl.includes("NvidiaGpu?.ResetNvml()") && sysCtrl.includes("Math.Min(3000, delay)"), "SystemControlService must reset NVML on PnP revision change and cap backoff when driver is ready");

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridge.includes("_nvidiaGpu.ResetNvml();") && bridge.includes("QueueEgpuReadiness();"), "WebUiBridge must reset NVML on invalidation and re-queue readiness in sensor polling");

  const pdh = read("src/MaxTool.TaskMgr.Core/Services/GpuPdhSampler.cs");
  assert.ok(pdh.includes("public void RequestReinit()") && pdh.includes("OpenQueryLocked()"), "GpuPdhSampler must support PDH reopen on GPU topology change");

  const hw = read("src/MaxTool.TaskMgr.Core/Services/HardwarePerfSampler.cs");
  assert.ok(hw.includes("RefreshGpusIfTopologyChanged()") && hw.includes("_gpuSampler.RequestReinit()"), "HardwarePerfSampler must detect DXGI LUID topology change and reinit PDH");

  const updater = read("src/MaxTool.Core/MaxTool.Core.Services/WorkBuddyUpdateClient.cs");
  assert.ok(updater.includes("release-tag") && updater.includes("info.Summary") && updater.includes("info.Changes.Add") && updater.includes("StripHtmlText") && updater.includes("ExpectedSha256") && updater.includes("ExactSizeKnown") && updater.includes("IsFileCompleteAndValid") && updater.includes("(?:大小|体积)"), "WorkBuddyUpdateClient must parse release highlights and verify exact SHA-256 instead of rounded HTML MB");

  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.ok(appJs.includes("mt-upd-notes") && appJs.includes("maxtool_ignored_update_key") && appJs.includes("btnModalIgnoreAppUpdate") && appJs.includes("r_openAppUpdateModal();") && appJs.includes("swReplaceSystemTaskMgr"), "app.js must auto-open update modal with structured changelog, ignore button, and replace-TaskMgr toggle");

  const appCs = read("src/MaxTool.App/MaxTool.App/App.cs");
  assert.ok(appCs.includes("MaxTool.ShowTaskMgr") && appCs.includes("TrySignalExistingInstanceToShowTaskMgr"), "App.cs must expose cross-privilege TaskMgr wake event");

  const progCs = read("src/MaxTool.App/MaxTool.App/Program.cs");
  assert.ok(progCs.includes("MaxTool.TaskMgr.Standalone.Mutex") && progCs.includes("--set-replace-taskmgr"), "Program.cs must enforce single-instance --taskmgr and support elevated registry helper");

  const tmForm = read("src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs");
  assert.ok(tmForm.includes("WebView2-TaskMgr-Admin") && tmForm.includes("WebView2-TaskMgr-Fallback-") && tmForm.includes("SetReplaceSystemTaskMgrWithElevationIfNeeded"), "TaskMgrWindowForm must isolate WebView2 user data per privilege level and support UAC replacement toggle");

  assert.ok(updater.includes("CleanupOldUpdateInstallers"), "WorkBuddyUpdateClient must clean old MaxTool update installers");
});

test("0.64 OP auto-inject toggle restored in live views and update progress handles unknown total bytes", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.ok(!appJs.includes("function r_renderGameQualityPreferences("), "dead r_renderGameQualityPreferences must be removed");
  assert.ok(appJs.includes('id="btnRunAutoInject"') && appJs.includes('r_renderSwitch("setAutoInject"'), "system settings must render OP auto-inject toggle and scan button");
  assert.ok(appJs.includes('r_renderSwitch("swTuneAutoInject"'), "tune view must render synced OP auto-inject toggle");
  assert.ok(appJs.includes("r_toggleBackgroundAutoInject"), "both auto-inject switches must share toggle handler");

  const fnStart = appJs.indexOf("function r_formatAppUpdateProgress(r_prog)");
  const fnEnd = appJs.indexOf("function r_syncTopAppVersionChip()", fnStart);
  assert.ok(fnStart > 0 && fnEnd > fnStart, "r_formatAppUpdateProgress must exist");
  const fmt = new Function(appJs.slice(fnStart, fnEnd) + "\nreturn r_formatAppUpdateProgress;")();
  const unknownTotal = fmt({ status: "downloading", totalBytes: 0, downloadedBytes: 15 * 1048576, speedBytesPerSec: 3.5 * 1048576, percent: 0 });
  assert.equal(unknownTotal.indeterminate, true);
  assert.ok(!unknownTotal.text.includes("下载中 0%"), "unknown total must not display stuck 0%");
  assert.ok(unknownTotal.text.includes("15.0 MB") && unknownTotal.text.includes("3.5 MB/s"), "unknown total must show downloaded MB and speed");

  const knownTotal = fmt({ status: "downloading", totalBytes: 75 * 1048576, downloadedBytes: 30 * 1048576, speedBytesPerSec: 5 * 1048576, percent: 40 });
  assert.equal(knownTotal.indeterminate, false);
  assert.ok(knownTotal.text.includes("40%") && knownTotal.text.includes("30.0 / 75.0 MB") && knownTotal.text.includes("5.0 MB/s"));

  assert.ok(appJs.includes('id="appUpdateModalBar"') && appJs.includes('id="btnViewAppUpdateNotes"') && appJs.includes("本次更新内容"), "update modal and inline card must include progress bar and release notes entry");
});

test("0.64 plug preset label removes blue badge box and CPU freq auto curve reaches full ceiling", () => {
  const css = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.ok(css.includes(".mt-power-toggle,.lb-item"), "generic palette rules must exclude .mt-power-toggle and .lb-item");
  assert.match(css, /\.mt-power-toggle\[aria-checked="true"\][\s\S]*?background:\s*transparent\s*!important/, ".mt-power-toggle checked state must stay transparent");
  assert.match(css, /\.ac-linkage-big\s+\.lb-item[\s\S]*?background:\s*transparent\s*!important/, ".lb-item must stay transparent inside linkage pill");

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridge.includes("(70, 1.000)"), "CpuFreqTdpAnchors must hit 1.000 at 70W so 70W/80W reach full CPU ceiling");
  assert.ok(bridge.includes('string.Equals(boostMode, "aggressive", StringComparison.OrdinalIgnoreCase) && watts >= 55'), "aggressive boost must unlock full ceiling from 60W+");
  assert.ok(bridge.includes("watchdog:curve"), "watchdog must re-apply updated auto curve on upgrade");
});

test("0.64 gamepad mouse-key binding UX, ac-switch palette guard, and i18n completeness", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.ok(appJs.includes('id="selRemapMouseQuick"'), "remap editor must provide compact mouse quick-bind selector");
  for (const tok of ["MOUSE:LEFT", "MOUSE:RIGHT", "MOUSE:MIDDLE", "MOUSE:WHEEL_UP", "MOUSE:WHEEL_DOWN"]) {
    assert.ok(appJs.includes(`value="${tok}"`), `mouse quick selector missing ${tok}`);
  }
  assert.ok(appJs.includes("_remapSuppressCtxUntil"), "right-click binding must suppress contextmenu");
  assert.ok(!appJs.includes("r_REMAP_QUICK_TOKENS"), "must not reintroduce legacy 25-key chip wall");
  assert.ok(!appJs.includes('closest?.("button, [role=tab], input, select, [data-nav], [data-pad]")'), "mousedown capture must allow recording mouse clicks directly on [data-pad]");

  const css = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.ok(css.includes(".cw-switch,.cw-switch--chip,.ac-switch"), "theme-system-060g.css must exclude .ac-switch from generic button backgrounds");

  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  for (const key of ["按键录制", "清空此键", "设鼠标键 ▾", "鼠标左键", "鼠标右键"]) {
    assert.ok(enUs.includes(`"${key}"`), `en-US.js missing translation for ${key}`);
  }
});

test("0.65 Frayxel v0.8.1 upgrade, GPU retry/hotplug refresh, and zero-PowerShell installer", () => {
  const crypto = require("crypto");
  const appCsproj = read("src/MaxTool.App/MaxTool.App.csproj");
  const coreCsproj = read("src/MaxTool.Core/MaxTool.Core.csproj");
  assert.ok(appCsproj.includes("<Version>0.7.2</Version>"), "MaxTool.App.csproj must be 0.7.2");
  assert.ok(coreCsproj.includes("<Version>0.7.2</Version>"), "MaxTool.Core.csproj must be 0.7.2");

  const indexHtml = read("src/MaxTool.App/WebUI/index.html");
  assert.ok(indexHtml.includes("id='brandVerSub'>v0.72<"), "index.html must show v0.72");
  assert.ok(indexHtml.includes("?v=20261229v072c"), "index.html must bump cache stamp to 20261229v072c");

  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  assert.ok(appJs.includes("Frayxel 帧跃光流引擎 (v0.8.1)") && !appJs.includes("v0.8.0"), "app.js must reference Frayxel v0.8.1");
  assert.ok(enUs.includes("Frayxel 帧跃光流引擎 (v0.8.1)") && !enUs.includes("v0.8.0"), "en-US.js must reference Frayxel v0.8.1");

  const dllPath = path.join(root, "src/MaxTool.App/tools/FrameGenHost/frayxel_gpu.dll");
  const sha = crypto.createHash("sha256").update(fs.readFileSync(dllPath)).digest("hex");
  assert.equal(sha, "33517379cb71355f71d124377a72238a8065f09ea15c2371e40a29364f1674a5", "frayxel_gpu.dll must match official MIT v0.8.1 SHA-256");

  const fxSvc = read("src/MaxTool.App/MaxTool.App.Native/FrayxelFrameGenService.cs");
  assert.ok(fxSvc.includes("public void InvalidateGpuCache()") && fxSvc.includes("_gpuProbeInFlight") && fxSvc.includes("_lastGpuProbeTick"), "FrayxelFrameGenService must support GPU cache invalidation and non-locking retry");

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridge.includes("_frayxelService?.InvalidateGpuCache();") && bridge.includes("_frayxelService?.RefreshGpusIfNeeded(force: true);"), "WebUiBridge must refresh Frayxel GPUs on eGPU readiness invalidation");

  const issPath = path.resolve(root, "..", "打包", "MaxTool-0.72.iss");
  assert.ok(fs.existsSync(issPath), "MaxTool-0.72.iss must exist");
  const iss = fs.readFileSync(issPath, "utf8");
  assert.ok(iss.includes('#define AppVersion "0.72"'), "MaxTool-0.72.iss must define AppVersion 0.72");
  assert.ok(!/powershell\.exe/i.test(iss), "MaxTool-0.70.iss must not invoke powershell.exe");
  // A05: never stop unrelated/current ETW sessions at installer-open time.
  assert.doesNotMatch(iss,/taskkill\.exe|logman\s+(?:query|stop)|function\s+InitializeSetup/i,"no global process or ETW stop at installer startup");
  assert.match(iss,/function PrepareToInstall[\s\S]*?RunLifecycle\('Prepare',[^\r\n]*?MaxTool\.SetupLifecycle\.exe/);
  assert.match(iss,/procedure CurUninstallStepChanged[\s\S]*?if CurUninstallStep = usUninstall then[\s\S]*?RunLifecycle\('Uninstall'/);
  const setupHelper=fs.readFileSync(path.resolve(root,"..","打包","OwnedLifecycleHelper","Program.cs"),"utf8");
  assert.match(setupHelper,/EventWaitHandle\.OpenExisting\("MaxTool\.GracefulExit"\)/);
  assert.match(setupHelper,/if\(OwnedLifecyclePolicy\.ExactExe\(ProcessPath\(proc\),paths\) && !proc\.HasExited\) _=proc\.CloseMainWindow\(\)/);
  assert.match(setupHelper,/elapsed\.ElapsedMilliseconds<3000/);
  const appCs=read("src/MaxTool.App/MaxTool.App/App.cs");
  assert.match(appCs,/GracefulExitEventName\s*=\s*"MaxTool\.GracefulExit"/);
  const etw=read("src/MaxTool.App/MaxTool.App.Native/EtwPresentFpsTracker.cs");
  const cleanup=etw.slice(etw.indexOf("public int CleanupStaleSessions("),etw.indexOf("internal static bool IsStaleMaxToolSession"));
  assert.match(cleanup,/QueryAllTracesW[\s\S]*?if \(!IsStaleMaxToolSession\(text, currentPid, activeSessionName, IsProcessAlive\)\)\s*\{\s*continue;\s*\}[\s\S]*?ControlTraceW\(0uL, text, num7, 1u\)/);
  const ownership=etw.slice(etw.indexOf("internal static bool IsStaleMaxToolSession"),etw.indexOf("return !isPidAlive(result);")+ "return !isPidAlive(result);".length);
  assert.match(ownership,/!sessionName\.StartsWith\("MaxTool-FPS-", StringComparison\.OrdinalIgnoreCase\)\)\s*\{\s*return false;/,"unrelated sessions are never stale");
  assert.match(ownership,/string\.Equals\(sessionName, activeSessionName, StringComparison\.OrdinalIgnoreCase\)\)\s*\{\s*return false;/,"active session is never stale");
  assert.match(ownership,/return !isPidAlive\(result\);$/,"different still-alive PID is protected; only dead-owner orphan is stale");
  assert.match(etw,/_transport\.CleanupStaleSessions\(Environment\.ProcessId, _active\?\.Name\)/,"own ETW cleanup happens before normal capture start");
});

test("0.65 backend-only AI/CUDA compute workload guard protects eGPU auto-restore", () => {
  const nv = read("src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs");
  assert.ok(nv.includes("nvmlDeviceGetComputeRunningProcesses_v3"), "NvidiaGpuService must query NVML compute processes");
  assert.ok(nv.includes("internal static bool EvaluateComputeWorkload("), "NvidiaGpuService must expose EvaluateComputeWorkload");
  assert.ok(nv.includes("public bool HasActiveComputeOrHeavyWorkload("), "NvidiaGpuService must expose HasActiveComputeOrHeavyWorkload");

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(bridge.includes("internal bool DriverComputeWorkloadActive("), "WebUiBridge must expose DriverComputeWorkloadActive");
  assert.ok(bridge.includes("internal bool DriverWorkloadActive("), "WebUiBridge must expose DriverWorkloadActive");
  assert.ok(bridge.includes("DriverTargetIdle(preferred, revision, forceFresh: true, out _)") &&
    bridge.includes("observation.State == NvidiaComputeWorkloadState.Idle && observation.DeviceRevision == revision") &&
    bridge.includes("autoContinueGuard: () => CanAutoWrite(identity)") &&
    bridge.includes("autoDrsWriteGuard: () => CanAutoWrite(null)") &&
    bridge.includes("allowWrite: AllowWrite"), "Auto-restore and global DRS writes must recheck fresh idle state and same revision before each side effect");
  const dockRetry = bridge.slice(bridge.indexOf("private void TickDockMaintenance(bool gaming)"), bridge.indexOf("public async Task TryReapplyEgpuAfterReconnectAsync"));
  const idleGate = bridge.slice(bridge.indexOf("private bool DriverTargetIdle("), bridge.indexOf("internal bool DriverWorkloadActive("));
  const pauseGate = bridge.slice(bridge.indexOf("internal bool BlockDriverPause()"), bridge.indexOf("internal bool DriverComputeWorkloadActive("));
  assert.ok(dockRetry.includes("Volatile.Read(ref _deferredGlobalDrsRestore) != 0 ? null : _configState.EgpuIntentAdapterIdentity") &&
    /if\s*\(!gaming && Volatile\.Read\(ref _deferredGameRestore\) != 0 && !DriverGameActive\(\) &&\s*DriverTargetIdle\(deferredIdentity, NvidiaDriverControl\.Revision, forceFresh: false, out _\) &&\s*Interlocked\.Exchange\(ref _deferredGameRestore, 0\) != 0\)/.test(dockRetry) &&
    idleGate.includes("observation.State == NvidiaComputeWorkloadState.Idle && observation.DeviceRevision == revision") &&
    idleGate.includes("revision == NvidiaDriverControl.Revision && !NvidiaDriverControl.Settling") &&
    idleGate.includes("reason = \"state-unconfirmed\";") &&
    dockRetry.includes('if (presence == "unknown") return;') &&
    dockRetry.includes('presence == "absent" && s.DeviceState == "absent" && !quiet && !BlockDriverPause()') &&
    pauseGate.includes('NvidiaDriverControl.ObserveStablePresence() != "absent"') &&
    pauseGate.includes("_nvidiaGpu.ObserveComputeWorkload(null, forceFresh: true)") &&
    pauseGate.includes("observation.State != NvidiaComputeWorkloadState.Absent || observation.DeviceRevision != revision"),
    "Dock maintenance must retry only when the bound target or all NVIDIA cards are confirmed idle; unknown/busy/revision changes block retry, and only confirmed stable absence allows pausing owned services");

  const egpuJs = read("src/MaxTool.App/WebUI/egpu-readiness-052.js");
  assert.ok(!egpuJs.includes("compute-deferred"), "Frontend egpu-readiness-052.js must remain untouched per user request");
});
