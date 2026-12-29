const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const webUi = path.resolve(__dirname, "../src/MaxTool.App/WebUI");
const appJs = fs.readFileSync(path.join(webUi, "app.js"), "utf8");
const indexHtml = fs.readFileSync(path.join(webUi, "index.html"), "utf8");
const themeCss = fs.readFileSync(path.join(webUi, "theme-system-060g.css"), "utf8");
const playerCss = fs.readFileSync(path.join(webUi, "maxtool-player.css"), "utf8");

test("index.html uses unified ?v=20261229v072c cache stamp", () => {
  const refs = [...indexHtml.matchAll(/<(?:link[^>]+href|script[^>]+src)\s*=\s*['"]([^'"]+\.(?:js|css)[^'"]*)['"]/gi)].map(m => m[1]);
  assert.ok(refs.length >= 20, "expected >=20 css/js references");
  for (const r of refs) {
    assert.ok(r.includes("?v=20261229v072c"), `expected unified cache stamp in ${r}`);
  }
});

test("0.65l fixes RTX 50 P0 auto-restore, shadow iGPU dedup, ASUS GPU OC + Fn+F4/F7/F12, and in-place home color profile button", () => {
  const nvApi = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/NvidiaNvApi.cs"), "utf8");
  const nvTune = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/NvidiaTuningService.cs"), "utf8");
  const iccSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/DisplayColorProfileService.cs"), "utf8");
  const hwSampler = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.TaskMgr.Core/Services/HardwarePerfSampler.cs"), "utf8");
  const bridgeCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs"), "utf8");

  assert.ok(nvApi.includes("AutoRestoreVerified") && nvApi.includes("VoltageDomainDeclared"), "NvidiaNvApi must allow 0 declared P0 base-voltage slots for RTX 50 auto-restore");
  assert.ok(nvTune.includes("p0.AutoRestoreVerified") && nvTune.includes("initialP0.AutoRestoreVerified"), "NvidiaTuningService must use AutoRestoreVerified");
  assert.ok(bridgeCs.includes("IsUnverifiedProcessEntry(activeRuntimeGame)") && bridgeCs.includes("TickDockMaintenance(gameEntry != null && gameEntry.IsCurrentlyRunning && !IsUnverifiedProcessEntry(gameEntry))"), "DriverGameActive must ignore RunningProcess desktop apps");
  assert.ok(iccSvc.includes("WcsSetDefaultColorProfile") && iccSvc.includes("ColorProfileAddDisplayAssociation"), "DisplayColorProfileService must use native mscms.dll APIs");
  assert.ok(hwSampler.includes("ReadPhysicalPciAdapterCounts"), "HardwarePerfSampler must deduplicate virtual-display shadow iGPU LUIDs");
  assert.ok(appJs.includes('id="btnHomeColorProfile"') && !appJs.includes('id="btnHomeMute"') && appJs.includes("r_openColorProfileModal"), "Console home card must replace mute with color profile button in-place");
  assert.ok(appJs.includes("data-asus-coreoff-range") && appJs.includes("data-asus-memoff-range") && appJs.includes("selAsusFnF4Action") && appJs.includes("selAsusFnF12Action"), "ASUS GPU OC sliders and Fn+F4/F12 selectors must be present");
  assert.ok((appJs.match(/btnHomeColorProfile/g) || []).length === 2, "btnHomeColorProfile must only exist on Console home card (markup + click binding), never in QAM");
});

test("0.65k fixes NVML v3 struct/cooldown, USB HID backlight + ACPI touchpad, ASUS 3-fan curve 0% + duty, and VF clock cap", () => {
  const nvSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs"), "utf8");
  const asusHid = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHotkeyHidService.cs"), "utf8");
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");
  const fanBackend = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/MultiBrandHandheldBackend.cs"), "utf8");
  const daemonCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/PawnIoHardwareDaemon.cs"), "utf8");
  const bridgeCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs"), "utf8");

  assert.ok(nvSvc.includes("NvmlProcessInfoV3") && nvSvc.includes("UsedGpuCcProtectedMemory") && nvSvc.includes("NotifyGpuTopologySwitching"), "NVML v3 32-byte struct and hotplug cooldown must be present");
  assert.ok(nvSvc.includes("BuildClockCapCurveDeltasKhz") && nvSvc.includes("TryApplyNvApiAsusTuning") && nvSvc.includes("nvmlDeviceSetGpuLockedClocks(device, 0u, targetMax)"), "GPU clock cap must use NVML min=0 plus NVAPI VF curve flattening");
  assert.ok(asusHid.includes("HidD_SetFeature") && asusHid.includes("TrySetUsbKeyboardBacklightLevel") && asusHid.includes("0xBA") && asusHid.includes("TouchpadToggleRequested"), "USB HID keyboard backlight and touchpad hook must be present");
  assert.ok(asusSvc.includes("DEVID_TOUCHPAD = 0x0006006Bu") && asusSvc.includes("targetTgpOff > 0"), "ACPI touchpad toggle and TGP > 0 manual handshake guard must be present");
  assert.ok(fanBackend.includes("AsusMidFanCurveId = 0x00110032u") && fanBackend.includes("BuildAsusFanCurvePayload") && fanBackend.includes("AsusDeviceSetInt(AsusThermalAutoId, 0)"), "ASUS 3-fan curve, 0% low-temp support, and auto restore=0 must be present");
  // C11: OEM write acknowledgement is not measured PWM duty; target remains separate.
  const i=daemonCs.indexOf("if (flag)",daemonCs.indexOf("_lastWrittenPct = num;"));
  const end=daemonCs.indexOf("if (!ApplyExternalFanTargetLocked",i);
  assert.ok(i>=0 && end>i);
  const duty=daemonCs.slice(i,end);
  assert.match(duty,/if \(flag\)\s*\{\s*_readDuty = null;[\s\S]*?_readDutyAt = DateTime\.MinValue;/);
  assert.match(duty,/else if \(ResolveFanPwmChannel\(\) != FanPwmChannelKind\.LatchedSingle && num3 > 0 && rbA > 0 && rbA <= num3 && !flag3\)\s*\{[\s\S]*?_readDuty = \(int\)Math\.Round\(\(double\)\(int\)rbA \* 100\.0 \/ \(double\)num3\);[\s\S]*?_readDutyAt = DateTime\.UtcNow;/);
  assert.match(daemonCs,/FanDutyReadbackPercent = \(\(_fanMode != "auto" && !_fanReleasePending\) \? OemHardwareSafety\.ActualDuty\(ResolveFanPwmChannel\(\)==FanPwmChannelKind\.BrandApi,_readDuty\) : null\)/);
  assert.match(daemonCs,/AppliedFanPercent = ComputeAppliedFanPercentLocked\(\)/);
  const safety=fs.readFileSync(path.resolve(__dirname,"../src/MaxTool.Core/MaxTool.Core.Services/OemHardwareSafety.cs"),"utf8");
  assert.match(safety,/ActualDuty\(bool oemAcknowledgement,int\? measured\)=>oemAcknowledgement\?null:measured/);
  const a=appJs.indexOf("  function r_freshFanTime("), b=appJs.indexOf("  function r_getActiveFanCurve(",a);
  assert.ok(a>=0 && b>a);
  const now=Date.parse("2026-12-29T00:00:00Z");
  const api=require("node:vm").runInNewContext(appJs.slice(a,b)+"\n({r_resolveActualFanPct,r_fanPillText,r_formatHomeFanBadgeTitle})",{Date:{now:()=>now,parse:Date.parse},r_tr:x=>x});
  const hw={ecReady:true,serviceRunning:true,fanDutySampleUtc:new Date(now-100).toISOString(),fanDutyReadbackPercent:null,appliedFanPercent:65};
  assert.equal(api.r_resolveActualFanPct(hw),null);
  assert.equal(api.r_fanPillText(48,api.r_resolveActualFanPct(hw)),"48℃/--%");
  assert.match(api.r_formatHomeFanBadgeTitle(hw,"curve",false,65),/占空比待读取.*曲线目标 65%/);
  assert.equal(api.r_resolveActualFanPct({...hw,fanDutyReadbackPercent:0}),0,"measured zero is valid");
  assert.equal(api.r_resolveActualFanPct({...hw,fanDutyReadbackPercent:42}),42);
  assert.equal(api.r_resolveActualFanPct({...hw,fanDutyReadbackPercent:42,fanDutySampleUtc:new Date(now-5001).toISOString()}),null);
  assert.equal(api.r_resolveActualFanPct({...hw,fanDutyReadbackPercent:42,serviceRunning:false}),null);
  assert.ok(bridgeCs.includes("NotifyGpuTopologySwitching") && bridgeCs.includes("调频目标 cap="), "WebUiBridge must guard GPU mode switch and log clock cap results");
  assert.ok(daemonCs.includes("(!flag && utcNow - _lastEcPwmWriteUtc >= FanForcedRefreshInterval)"), "BrandApi must skip 8s forced fan refresh to avoid overriding ASUS Silent mode");
  assert.ok(!fanBackend.includes("AsusDeviceSetInt(AsusThermalAutoId, 4)"), "SetFanPercent must not stealth-switch ASUS thermal policy to manual mode");
  assert.ok(bridgeCs.includes("FanControlLease") && bridgeCs.includes("fanLease = lease") && bridgeCs.includes("SetFanMode(autoDoc.RootElement)"), "Switching ASUS preset profile must pass fanLease when releasing MaxTool fan control to auto");
  assert.ok(asusHid.includes("StatusNoticeRequested") && bridgeCs.includes("_asusHotkeys.StatusNoticeRequested += msg => RaiseNotice(msg)") && bridgeCs.includes("键盘背光 · ") && bridgeCs.includes("屏幕亮度 · "), "ASUS Fn keys must emit NoticeWindow status toasts");
  assert.ok(appJs.includes("固件底线") && appJs.includes("NVML + VF 曲线双保险"), "UI tooltips must explain TGP floor and dual-channel clock cap");
});

test("0.65j clock cap slider right=default, Fn fallback codes, ASUS-only dual fan temp, and hidden three-stage follow prefix", () => {
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");
  const asusHid = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHotkeyHidService.cs"), "utf8");
  const bridgeCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs"), "utf8");

  assert.ok(appJs.includes('data-asus-clkcap-max=') && appJs.includes('const isDef = raw > maxCap;'), "clock cap slider must put Default at rightmost end");
  assert.ok(asusSvc.includes("0x00050021u") && asusSvc.includes("StepKeyboardBacklight"), "ASUS keyboard backlight fallback must exist");
  assert.ok(asusHid.includes("KeyboardBacklightDeltaRequested") && asusHid.includes("0x6B") && asusHid.includes("0x61") && asusHid.includes("SendKeyCombo"), "ASUS Fn fallback codes must be wired");
  assert.ok(bridgeCs.includes("useAsusInternalDgpu = _asusControl.IsAsusDeviceOrProbed() && sys.DgpuIsInternal"), "fan dual temp must be gated to ASUS internal dGPU laptops only");
  assert.ok(appJs.includes("r_state.snapshot?.asusControl?.isAsusDevice && r_sys_13?.dgpuIsInternal"), "UI dual-temp pill must be ASUS internal dGPU only");
  assert.ok(!appJs.includes('`跟随 上限 ${r_w_8}W') && !appJs.includes('${r_acUnlockThree ? "" : "跟随 "}'), "three-stage summary must hide follow prefix");
});

test("0.65i removes approx symbols, adds native powrprof sleep write, and adds ASUS manual mode overlay linkage", () => {
  const hudCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");
  const rtssFmt = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.Core/MaxTool.Core.Services/RtssOsdFormatter.cs"), "utf8");
  const sleepCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/WindowsSleepPolicyService.cs"), "utf8");
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");

  assert.ok(!hudCs.includes("≈"), "OverlayHudWindow must not display ≈ approx symbol");
  assert.ok(!appJs.includes("≈"), "app.js must not display ≈ approx symbol");
  assert.ok(!rtssFmt.includes('+ "~" +'), "RtssOsdFormatter must not display ~ approx symbol");
  assert.ok(sleepCs.includes("PowerWriteACValueIndex") && sleepCs.includes("PowerWriteDCValueIndex") && sleepCs.includes("PowerSetActiveScheme"), "Sleep policy must try native powrprof.dll API first");
  assert.ok(asusSvc.includes("PowerSetActiveOverlayScheme") && asusSvc.includes('"manual" => 4') && appJs.includes('{ value: "manual", label: "手动" }'), "ASUS must support manual mode (4) and Windows power overlay linkage");
});

test("0.65h ASUS 4 toggles, Intel MSR 0x611 power, internal dGPU vs eGPU total draw, and blank space OSD label", () => {
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");
  const nvSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs"), "utf8");
  const daemonCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/PawnIoHardwareDaemon.cs"), "utf8");
  const sysCtrl = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs"), "utf8");
  const rtssFmt = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.Core/MaxTool.Core.Services/RtssOsdFormatter.cs"), "utf8");
  const hudCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");

  assert.ok(asusSvc.includes("0x00130022u") && asusSvc.includes("0x0012006Cu") && asusSvc.includes("ReadbackTgpOffsetW"), "ASUS boot sound, USB-C detect, and TGP readback must exist");
  assert.ok(nvSvc.includes("TryStopRunningGpuProcesses") && nvSvc.includes("ProtectedGpuProcessNames"), "NVML safe GPU app stop must protect system processes");
  assert.ok(appJs.includes("swAsusAutoStopNvSvc") && appJs.includes("swAsusStopGpuApps") && appJs.includes("swAsusUsbCEco") && appJs.includes("saveAsusExtraSettings"), "ASUS extra toggles must be wired in UI");

  assert.ok(daemonCs.includes("ReadIntelCpuPowerWattsLocked") && daemonCs.includes("CpuPackagePowerWatts"), "Intel MSR 0x611 package power reader must exist");
  assert.ok(sysCtrl.includes("ReadUniversalCpuClockMhz") && sysCtrl.includes("DetectInternalNvidiaDgpuCached") && sysCtrl.includes("internalDgpuWatts"), "Universal CPU clock and internal-only dGPU total power must exist");
  assert.ok(rtssFmt.includes("pfx(") && hudCs.includes("string.IsNullOrEmpty(Label)") && appJs.includes("留空恢复 / 空格隐藏"), "Space-only blank OSD labels must work across RTSS, HUD, and UI");
});

test("0.65g ASUS TGP/profile/clockCap, frame_ms fallback, custom OSD labels, sleep fallback, spike filter", () => {
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");
  const nvSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/NvidiaGpuService.cs"), "utf8");
  const hudCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");
  const sleepCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/WindowsSleepPolicyService.cs"), "utf8");
  const spikeCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Services/RecentSpikeRecorder.cs"), "utf8");

  assert.ok(asusSvc.includes("0x00120098u") && asusSvc.includes("0x00120075u"), "ASUS DGPU_SET_TGP and thermal policy IDs must exist");
  assert.ok(asusSvc.includes("NvmlPowerLimitSupported: false"), "must disable broken NVML power limit slider on laptop");
  assert.ok(nvSvc.includes("nvmlDeviceSetGpuLockedClocks") && !appJs.includes("data-asus-nvml-range"), "clock cap replaces broken NVML power slider");
  assert.ok(appJs.includes("data-asus-tgp-range") && appJs.includes("data-asus-profile") && appJs.includes("data-asus-clkcap-range"), "ASUS UI must expose profile, TGP, and clock cap");

  assert.ok(hudCs.includes("ResolveDisplayFrameTimeMs") && hudCs.includes("ApplyItemLabels"), "HUD must show desktop frame_ms and apply custom labels");
  assert.ok(appJs.includes("data-osd-edit-label") && appJs.includes("btnResetOsdItemLabels") && appJs.includes("itemLabels: r_settings_5.overlayItemLabels"), "OSD modal must wire inline label editing");
  assert.ok(sleepCs.includes("standby-timeout") && !sleepCs.includes("/change ") && sleepCs.includes("Current() && Guid.TryParse"), "sleep fallback must target pinned plan only");
  assert.ok(spikeCs.includes("frame.GpuUsage >= 20"), "spike recorder must ignore idle desktop refresh drops");
});

test("0.65f r_renderOsdStyleModal defines bgColor scope and home view does not reference r_acOsdColorMode", () => {
  const modalStart = appJs.indexOf("function r_renderOsdStyleModal(r_opts)");
  const modalEnd = appJs.indexOf("function r_renderHandheldView", modalStart);
  assert.ok(modalStart > 0 && modalEnd > modalStart, "must locate r_renderOsdStyleModal");
  const modalBody = appJs.slice(modalStart, modalEnd);
  assert.ok(modalBody.includes("bgColor: r_acOsdBgColorRaw"), "modal must destructure bgColor");
  assert.ok(modalBody.includes("const r_acOsdBgColorValid ="), "modal must define r_acOsdBgColorValid");
  assert.ok(modalBody.includes("const r_acOsdPreviewRgb ="), "modal must define r_acOsdPreviewRgb");

  const homeStart = appJs.indexOf("const r_acOsdBgOpacity = r_settings_5.overlayBgOpacity");
  const homeEnd = appJs.indexOf("const r_acOsdTextColor =", homeStart);
  assert.ok(homeStart > 0 && homeEnd > homeStart, "must locate home view OSD vars");
  const homeSnippet = appJs.slice(homeStart, homeEnd);
  assert.ok(!homeSnippet.includes("r_acOsdColorMode"), "home view must not reference undefined r_acOsdColorMode");
  assert.ok(appJs.includes("bgColor: r_settings_5.overlayBgColor"), "modal call site must pass bgColor");
});

test("ASUS display mode card is gated by gpuModesSupported and uses multi-line style class", () => {
  assert.ok(appJs.includes("r_asusSysCtl.gpuModesSupported"), "settings card must be gated by gpuModesSupported");
  assert.ok(appJs.includes("mt-ui-style-opt mt-asus-gpu-opt"), "mode cards must use mt-ui-style-opt for theme contrast");
  assert.ok(appJs.includes("setAsusGpuMode"), "RPC setAsusGpuMode must be wired");
  assert.ok(appJs.includes("triggerAsusReboot"), "RPC triggerAsusReboot must be wired");
  assert.ok(appJs.includes("id=\"qamAsusGpuSec\""), "QAM hardware tab must include compact ASUS GPU mode section");
});

test("ASUS M1-M4 panel is gated by isAsusDevice and handles Armoury Crate conflict", () => {
  assert.ok(appJs.includes("if (r_asusCtl.isAsusDevice)"), "M1-M4 tab must only appear on ASUS devices");
  assert.ok(appJs.includes("saveAsusHotkeySettings"), "RPC saveAsusHotkeySettings must be wired");
  assert.ok(appJs.includes("armouryOptimizationRunning"), "must check Armoury Crate optimization conflict");
  assert.ok(appJs.includes("swAsusForceTakeover"), "must provide force takeover toggle when Armoury Crate runs");
});

test("ASUS CSS uses theme tokens and does not reintroduce --mt-label-plate", () => {
  assert.ok(playerCss.includes(".mt-asus-gpu-grid"), "maxtool-player.css must define .mt-asus-gpu-grid");
  assert.ok(playerCss.includes(".mt-asus-gpu-opt"), "maxtool-player.css must define .mt-asus-gpu-opt");
  assert.ok(playerCss.includes(".mt-asus-gpu-pwr-box"), "maxtool-player.css must define .mt-asus-gpu-pwr-box");
  assert.ok(!themeCss.includes("--mt-label-plate"), "theme-system-060g.css must not reintroduce --mt-label-plate");
});

test("0.65d ASUS GPU power, read-only HID yield, landscape guard, and OSD bgColor", () => {
  const asusSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHardwareControlService.cs"), "utf8");
  const asusHid = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHotkeyHidService.cs"), "utf8");
  const sysCtrl = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs"), "utf8");
  const rtssSync = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/RtssConfigSync.cs"), "utf8");
  const hudCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");

  assert.ok(asusSvc.includes("0x00120099u") && asusSvc.includes("0x001200C0u") && asusSvc.includes("0x001200C2u"), "ASUS GPU base/boost/temp IDs must exist");
  assert.ok(asusSvc.includes("IsArmouryCrateRunning") && asusSvc.includes("IsAsusOptimizationServiceRunning"), "must separate Armoury Crate from ASUSOptimization");
  assert.ok(asusHid.includes("CreateFileW(path, GENERIC_READ,"), "ASUS HID must open read-only");
  assert.ok(!appJs.includes("swAsusFnLock"), "must not add unwanted Fn lock toggle in UI");

  assert.ok(sysCtrl.includes("PersistCurrentCcdTopology") && sysCtrl.includes("ApplyLandscapeOrientation"), "Win11 CCD persist and landscape guard must exist");
  assert.ok(appJs.includes("btnCalibrateLandscape") && appJs.includes("swForceLandscape"), "landscape guard UI controls must exist");

  assert.ok(appJs.includes("acOsdBgColorInput") && appJs.includes("data-osd-bg-color="), "OSD bgColor presets + custom picker must exist");
  assert.ok(rtssSync.includes("NormalizeBgRgb"), "RtssConfigSync must write custom FillColor RGB");
  assert.ok(hudCs.includes("ApplyBackgroundColor"), "OverlayHudWindow must apply custom bgColor");
});

test("0.65e Local AI API (MCP/HTTP) and 15-min spike report integration", () => {
  const aiSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Services/LocalAiApiService.cs"), "utf8");
  const spikeSvc = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Services/RecentSpikeRecorder.cs"), "utf8");
  const diagCs = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.Core/MaxTool.Core.Diagnostics/DiagnosticBundle.cs"), "utf8");
  assert.ok(aiSvc.includes("IPAddress.Loopback") && aiSvc.includes("FixedTimeEquals"), "AI API must bind loopback only and use constant-time token check");
  assert.ok(aiSvc.includes("/mcp") && aiSvc.includes("list_processes") && aiSvc.includes("check_file_locks") && aiSvc.includes("kill_process"), "AI API must wire MCP + TaskMgr tools");
  assert.ok(spikeSvc.includes("MaxFrames = 450") && diagCs.includes("10-近15分钟卡顿现场.txt"), "15-min spike report must be bundled into diagnostic zip");
  assert.ok(appJs.includes("swAiApiEnabled") && appJs.includes("btnAiApiCopyMcp") && appJs.includes("cw-row-full"), "settings page must render full-width AI API row");
});

test("0.66k ASUS 0x19B6 cold-boot Fn HID handshake, reportLen buffer & diagnostic logging", () => {
  const asusHid = fs.readFileSync(path.resolve(__dirname, "../src/MaxTool.App/MaxTool.App.Native/AsusHotkeyHidService.cs"), "utf8");
  assert.ok(asusHid.includes("TryInitializeAsusKeyboardHid") && asusHid.includes("KeyboardInitPayloads"), "ASUS HID service must send cold-boot keyboard init handshake");
  assert.ok(asusHid.includes("0x5A, 0x41, 0x53, 0x55, 0x53") && asusHid.includes("0x5A, 0x05, 0x20, 0x31, 0x00, 0x08") && asusHid.includes("0x5A, 0xD0, 0x8F, 0x01"), "ASUS HID init must include standard 0x5A handshake payloads");
  assert.ok(asusHid.includes("FeatureReportByteLength >= 16") && asusHid.includes("63 or 64"), "ASUS HID init must support both 63-byte (GU405AR) and 64-byte feature interfaces");
  assert.ok(asusHid.includes("Math.Max(reportLen, 2)") && asusHid.includes("asusOpt={optRunning}"), "ASUS HID reader must match reportLen buffer and log diagnostic path/service state");
});
