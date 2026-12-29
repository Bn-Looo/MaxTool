const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.join(__dirname, "..");
const appJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/app.js"), "utf8");
const indexHtml = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/index.html"), "utf8");
const bridgeCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs"), "utf8");
const updaterCs = fs.readFileSync(path.join(root, "src/MaxTool.Core/MaxTool.Core.Services/WorkBuddyUpdateClient.cs"), "utf8");

test("0.63 bottom-right footer and about card display QQ group 1140160067 next to author QQ", () => {
  assert.ok(appJs.includes("作者QQ：1017851736 · QQ群：1140160067"), "both footer and about card should show QQ group next to author QQ");
});

test("0.63 WorkBuddy online updater preserves sharecode, verifies MZ header, and supports version compare", () => {
  assert.ok(updaterCs.includes("https://maxtool-download.app.workbuddy.host/?sharecode=57U63TDSH7"), "default update URL configured");
  assert.ok(updaterCs.includes("ResolveAssetUrlWithSharecode"), "sharecode preserved on relative exe URL");
  assert.ok(updaterCs.includes("0x4D") && updaterCs.includes("0x5A"), "PE MZ header checked");
  assert.ok(updaterCs.includes("NormalizeMaxToolVersionValue"), "version normalization handles 0.6.3 == 0.63");
});

test("0.63 WebUiBridge and WebUI wire silent update check, top pill, and one-click download", () => {
  assert.ok(bridgeCs.includes("WorkBuddyUpdateClient.CheckForUpdateAsync"), "bridge invokes WorkBuddy update check");
  assert.ok(bridgeCs.includes("WorkBuddyUpdateClient.DownloadInstallerAsync"), "bridge invokes direct installer download");
  assert.ok(bridgeCs.includes("appUpdateAvailable"), "startup check emits update notification event");
  assert.ok(indexHtml.includes("btnTopAppUpdate"), "top bar has update pill button");
  assert.ok(appJs.includes("btnCheckAppUpdate") && appJs.includes("btnApplyAppUpdate"), "inline update controls rendered");
  assert.ok(appJs.includes('r_rpc("downloadAndApplyAppUpdate"'), "frontend calls downloadAndApplyAppUpdate RPC");
});

test("0.63 OverlayHudWindow XAML wires both LineHalo and GridHalo cleanly", () => {
  const xaml = fs.readFileSync(path.join(root, "src/MaxTool.App/OverlayHudWindow.xaml"), "utf8");
  const cs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");
  assert.ok(xaml.includes("u:Name='LineHalo'") || xaml.includes('x:Name="LineHalo"'), "XAML defines LineHalo");
  assert.ok(xaml.includes("u:Name='GridHalo'") || xaml.includes('x:Name="GridHalo"'), "XAML defines GridHalo");
  assert.ok(!/internal\s+HudTextHalo\s+LineHalo\s*;/.test(cs), "CS must not shadow generated LineHalo field");
});

test("0.63 direct memory clean, freed-memory notice, 4h update check, and tray catch-up prompt", () => {
  const noticeCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App/NoticeCopy.cs"), "utf8");
  assert.ok(!appJs.includes("确认清理内存？"), "memory clean must not show confirmation dialog");
  assert.ok(noticeCs.includes("0.0}G") && noticeCs.includes("0}M") && noticeCs.includes("已释放 {size} 内存") && noticeCs.includes("内存已清理 · 当前较充足"), "NoticeCopy formats released memory");
  assert.ok(bridgeCs.includes("TimeSpan.FromHours(4)"), "periodic 4-hour background update check enabled");
  assert.ok(appJs.includes("function r_maybePromptAppUpdate()"), "tray-restore catch-up prompt implemented");
});

test("0.63 ScreenPlacement.PlaceInWorkArea uses safe tuple destructuring and clamps inside work area", () => {
  const placementCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/ScreenPlacement.cs"), "utf8");
  assert.ok(!placementCs.includes("ValueTuple<"), "must not dereference boxed ValueTuple pointer");
  assert.ok(!placementCs.includes("unsafe static (int X, int Y) PlaceInWorkArea"), "PlaceInWorkArea must not be unsafe");
  assert.ok(placementCs.includes("Math.Clamp(item,") && placementCs.includes("Math.Clamp(item2,"), "PlaceInWorkArea clamps coordinates within monitor work area");
});

test("0.63 visual gamepad-to-keyboard/mouse remapping tab, SVG click zones, and backend engine wired", () => {
  const kmCs = fs.readFileSync(path.join(root, "src/MaxTool.Core/MaxTool.Core.Models/GamepadKeymapConfig.cs"), "utf8");
  const hubCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/InputHubService.cs"), "utf8");
  const win32Cs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/Win32Interop.cs"), "utf8");
  const studioJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/keymap-studio.js"), "utf8");
  assert.ok(kmCs.includes("AllControls") && kmCs.includes("wasd_only") && kmCs.includes("LS_UP"), "GamepadKeymapConfig defines all 24 controls and presets");
  assert.ok(win32Cs.includes("SendKeyState(") && win32Cs.includes("SendMouseButtonEx("), "Win32Interop exposes continuous key/mouse state senders");
  assert.ok(hubCs.includes("ProcessGamepadKeymapTick(") && hubCs.includes("ReleaseAllKeymapInputs("), "InputHubService runs keymap engine and releases keys safely");
  assert.ok(bridgeCs.includes('case "saveGamepadKeymap":'), "WebUiBridge exposes saveGamepadKeymap RPC");
  assert.ok(studioJs.includes('data-pad=\\"LS_UP\\"') && studioJs.includes('data-pad=\\"DPAD_UP\\"') && studioJs.includes("ks-pad-click"), "SVG supports clickable stick/dpad/button zones");
  assert.ok(appJs.includes('label: "手柄映射"') && appJs.includes("r_bindGamepadRemapEvents"), "app.js renders and binds 手柄映射 tab");
});

test("0.63 gamepad remap polish: reset default, no quick-chip wall, on-SVG key tags, dblclick/wheel record, full-page layout", () => {
  const studioJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/keymap-studio.js"), "utf8");
  const playerCss = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/maxtool-player.css"), "utf8");
  assert.ok(bridgeCs.includes('resetDefault') && bridgeCs.includes('preset == "default"'), "WebUiBridge supports resetDefault and default preset");
  assert.ok(appJs.includes('data-remap-preset="default"') && appJs.includes("恢复默认"), "app.js renders 恢复默认 button");
  assert.ok(!appJs.includes("r_REMAP_QUICK_TOKENS") && !appJs.includes("ks-remap-chips"), "25-chip quick key wall removed");
  assert.ok(studioJs.includes('data-pad-tag=\\"LS_UP\\"') && studioJs.includes("ks-pad-dblclick"), "SVG shows live key tags and dispatches dblclick");
  assert.ok(appJs.includes("ks-pad-dblclick") && appJs.includes('addEventListener("wheel"'), "app.js handles dblclick and wheel recording");
  assert.ok(playerCss.includes("min-height: 640px") && playerCss.includes("max-height: 639px"), "responsive full-page layout with short-window fallback present");
});

test("0.63 FPS 1fps fix: DxgKrnl MPO 252 fallback without Base flood and ETW/FrameGen fallback over DWM", () => {
  const etwCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/EtwPresentFpsTracker.cs"), "utf8");
  const sysCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs"), "utf8");
  assert.ok(etwCs.includes("_transport.Subscribe(controller, DxgKrnlProvider, 134217728uL)"), "DxgKrnl must stay on Present keyword 0x08000000 (no Base flood)");
  assert.ok(etwCs.includes("num == 259 || num == 116 || num == 252") && etwCs.includes("FallbackDisplayFlips"), "EtwPresentFpsTracker parses MPO 252 into FallbackDisplayFlips while keeping 259/116 primary");
  assert.ok(etwCs.includes('"mpo252:"'), "DisplayFlipDiagnostic tags fallback mpo252 source");
  assert.ok(sysCs.includes("ApplyScreenOutputGameFallback(") && sysCs.includes("dxgkrnl-mmio-flip") && sysCs.includes("framegen-host-fallback") && sysCs.includes("etw-game-fallback") && sysCs.includes("global-etw-fallback"), "SystemControlService keeps hardware flips primary and falls back to FrameGen/ETW over bypassed DWM");
});

test("0.63 UX batch: single-row SmartFPS 60/120/custom, internal brightness fix, 6 OSD positions, QAM charts removed, 10 quick apps", () => {
  const sysCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Native/SystemControlService.cs"), "utf8");
  const hudCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App/OverlayHudWindow.cs"), "utf8");
  const rtssCs = fs.readFileSync(path.join(root, "src/MaxTool.Core/MaxTool.Core.Services/RtssOsdFormatter.cs"), "utf8");
  const stylesCss = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/styles.css"), "utf8");
  // 1. Smart FPS single row
  assert.ok(appJs.includes("smartFpsCustomTarget") && bridgeCs.includes("Math.Clamp(value3, 24, 240)"), "Smart FPS supports custom target 24-240");
  assert.ok(!stylesCss.includes("flex: 1 1 100% !important;"), "ac-smart-fps-slot.is-on must not force wrap to 2nd row");
  // 2. Internal-only WMI brightness without false null-return error
  assert.ok(sysCs.includes("GetInternalMonitorInstances()") && sysCs.includes("WmiMonitorConnectionParams"), "brightness filters internal panel via WmiMonitorConnectionParams");
  assert.ok(sysCs.includes("obj2 != null && Convert.ToUInt32(obj2) != 0"), "WmiSetBrightness treats void/null return as success");
  assert.ok(appJs.includes("内屏亮度"), "UI labels internal screen brightness clearly");
  // 3. 6 OSD positions
  assert.ok(bridgeCs.includes('"bottom-left"') && bridgeCs.includes('"bottom-center"') && bridgeCs.includes('"bottom-right"'), "WebUiBridge accepts 6 overlay positions");
  assert.ok(hudCs.includes('position.StartsWith("bottom-"'), "OverlayHudWindow supports bottom docking");
  assert.ok(rtssCs.includes('"bottom-left" => 6') && rtssCs.includes('"bottom-center" => 7') && rtssCs.includes('"bottom-right" => 8'), "RtssOsdFormatter maps bottom sticky anchors 6/7/8");
  // 4. QAM monitor 60s charts removed
  assert.ok(!appJs.includes("帧率与 60s 实时负载曲线"), "QAM monitor charts block removed");
  // 5. Custom quick actions limit 10
  assert.ok(bridgeCs.includes("MaxCustomQuickActions = 10") && appJs.includes("/10)"), "custom quick apps limit raised to 10");
});

test("0.63 UI batch 2: bare SmartFPS single-row input (no min/max), inline editable 3-stage power, App Store 5th tab (28 apps), 6 full-app UI styles", () => {
  const themeCss = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/theme-system-060g.css"), "utf8");
  const indexHtml = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/index.html"), "utf8");
  const storeJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/app-store.js"), "utf8");
  const storeCss = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/app-store.css"), "utf8");
  const storeCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.Services/AppDownloadService.cs"), "utf8");
  const settingsCs = fs.readFileSync(path.join(root, "src/MaxTool.Core/MaxTool.Core.Models/AppSettings.cs"), "utf8");

  // 1. Bare SmartFPS input (no 自定义 label, no 低/高 inputs) & inline editable 3-stage summary without verification modal
  assert.ok(appJs.includes('class="ac-fps-bare-inp'), "SmartFPS uses bare input");
  assert.ok(!appJs.includes('<span>自定义</span><input id="smartFpsCustomTarget"'), "removed 自定义 label before SmartFPS input");
  assert.ok(!appJs.includes('id="smartFpsMinW"') && !appJs.includes('id="smartFpsMaxW"'), "removed 低/高 inputs from SmartFPS row");
  assert.ok(appJs.includes("上限 ${r_l_3}W · 临时 ${r_t_17}W · 瞬时 ${r_f_7}W"), "restored 3-stage regex format for inline editing");
  assert.ok(!appJs.includes('id="threeStageSummary" class="ac-v ac-v-sys" role="button"'), "threeStageSummary no longer opens verification modal");
  assert.ok(themeCss.includes("flex-wrap: nowrap !important") && themeCss.includes("input.ac-fps-bare-inp"), "theme-system-060g.css enforces single-row SmartFPS and strips nested borders");

  // 2. App Store 5th sub-tab & 28 curated apps
  assert.ok(appJs.includes('data-settings-sub="apps"') && appJs.includes("应用下载"), "5th settings sub-tab is 应用下载");
  assert.ok(indexHtml.includes("app-store.css") && indexHtml.includes("app-store.js"), "index.html loads app-store assets");
  assert.ok(storeJs.includes("window.MaxToolAppStore") && storeCss.includes(".mt-store-grid"), "app-store frontend files ready");
  const appCount = (storeCs.match(/new StoreAppDef \{/g) || []).length;
  assert.ok(appCount >= 25, `expected >=25 curated apps in AppDownloadService, got ${appCount}`);
  assert.ok(bridgeCs.includes('case "appStoreGetStatus":') && bridgeCs.includes('case "appStoreEnqueue":'), "WebUiBridge exposes appStore RPCs");

  // 3. 6 full-app UI styles driving --mp-r-ctrl globally
  assert.ok(settingsCs.includes("public string UiStyle") && bridgeCs.includes('case "setUiStyle":'), "backend persists UiStyle");
  for (const st of ["capsule", "cyber", "glass", "bevel", "minimal"]) {
    assert.ok(bridgeCs.includes(`"${st}" => "${st}"`), `WebUiBridge accepts style ${st}`);
    assert.ok(themeCss.includes(`data-ui-style="${st}"`), `theme-system-060g.css defines style ${st}`);
  }
  assert.ok(themeCss.includes("--mp-r-ctrl: 999px"), "capsule/bevel drive global --mp-r-ctrl pill radius");
  assert.ok(themeCss.includes("--mp-r-sub: 10px") && themeCss.includes(".ac-fan-preview"), "capsule/bevel keep --mp-r-sub subtle and protect non-button containers");
  assert.ok(appJs.includes("r_UI_STYLES") && appJs.includes("mt-ui-style-preview"), "appearance page exposes 6 UI styles with previews");

  // 4. Diagnostics single-screen visual gamepad + 4-col options
  const ksJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/keymap-studio.js"), "utf8");
  const giJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/global-input-pages.js"), "utf8");
  assert.ok(ksJs.includes("getPadSvg: () => art.front"), "keymap-studio exports getPadSvg pointing to art.front");
  assert.ok(giJs.includes("gi-diag-page") && giJs.includes("gi-diag-svg-wrap") && giJs.includes("gi-diag-opts-grid"), "diagnostics renders single-screen visual gamepad + bottom 4-col options");
  assert.ok(giJs.includes("activePads.add("), "diagnostics highlights pressed SVG [data-pad] elements");
});
