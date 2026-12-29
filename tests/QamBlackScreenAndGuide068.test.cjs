const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("QAM black screen fix: no TrySuspendAsync for QAM and solid-blank pixel check", () => {
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.match(bridge, /!visible && !SuppressHardwareCleanupOnDispose && !isQam/);
  assert.match(bridge, /private async Task ScheduleViewSuspendAsync[\s\S]{0,120}if \(isQam\)/);

  const qam = read("src/MaxTool.App/MaxTool.App/QamWindow.cs");
  assert.match(qam, /IsLikelySolidBlankSurfaceAsync/);
  assert.match(qam, /CapturePreviewAsync/);
  // Confirmed nonblank is the only healthy result. Unknown/blank uses bounded recovery.
  const check=qam.slice(qam.indexOf("private async Task CheckViewAsync"),qam.indexOf("private sealed class CaptureGate"));
  assert.match(check,/for \(int stage = 0; stage < 3; stage\+\+\)/);
  assert.match(check,/bool\? solidBlank = null;[\s\S]*?solidBlank = await IsLikelySolidBlankSurfaceAsync\(view\.CoreWebView2\);[\s\S]*?if \(!Current\(\) \|\| view != QamWebView\)[\s\S]*?if \(solidBlank != false\)\s*\{[\s\S]*?break;\s*\}[\s\S]*?return;/);
  assert.match(check,/case 0:[\s\S]*?view\.CoreWebView2\.Reload\(\);[\s\S]*?case 1:[\s\S]*?await RecoverBrowserViewOnlyAsync\(\)/);
  assert.ok((check.match(/HideWithoutRestoringGame\(restoreController: true\)/g)||[]).length>=2);
  assert.doesNotMatch(check,/\b(?:Activate|Focus|ForceForegroundOverlay)\s*\(/);
  const capture=qam.slice(qam.indexOf("private static async Task<bool?> IsLikelySolidBlankSurfaceAsync"),qam.indexOf("internal Task<bool> RecoverBrowserViewOnlyAsync"));
  assert.match(capture,/BlankSurfaceGates\.GetValue/);
  assert.match(capture,/await captureTask\.WaitAsync\(TimeSpan\.FromMilliseconds\(1500\)\);/);
  assert.match(capture,/catch \(TimeoutException\)[\s\S]*?captureTask\.ContinueWith[\s\S]*?return null;/);
  assert.match(capture,/if \(ms\.Length < 128\)\s*\{\s*return null;/);
  assert.match(capture,/return await Task\.Run\(\(\) => AnalyzeSolidBlankPng\(pngBytes\)\)/);
  assert.match(capture,/bmp\.GetPixel\(x, y\)/);
  assert.match(capture,/\(maxR - minR\) <= 6 && \(maxG - minG\) <= 6 && \(maxB - minB\) <= 6/);
  assert.match(qam,/if \(msg == 33 && _avoidActivation\)\s*\{\s*handled = true;\s*return 3;/);
  assert.match(qam,/if \(_avoidActivation\)\s*\{\s*Win32Interop\.ApplyNoActivateOverlayStyle\(qamHandle\);\s*Win32Interop\.ShowNoActivate\(qamHandle\)/);
  assert.match(qam, /InvalidateVisual\(\)/);
});

test("Audio and brightness sliders have equal label/value widths in CSS", () => {
  const css = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  assert.match(css, /\.ac-home \.ac-av-card \.ac-row > \.ac-k[\s\S]{0,120}flex:\s*0 0 4\.6em/);
  assert.match(css, /\.ac-home \.ac-av-card \.ac-row > \.ac-slider-val[\s\S]{0,120}flex:\s*0 0 3\.2em/);
  assert.match(css, /\.qam-av-row > \.qam-av-label[\s\S]{0,120}flex:\s*0 0 4\.6em/);
});

test("Peripheral battery service wired end-to-end as Home & QAM cards with Chinese labels", () => {
  const svc = read("src/MaxTool.App/MaxTool.App.Native/PeripheralBatteryService.cs");
  assert.match(svc, /104EA319-6EE2-4701-BD47-8DDBF425BBE5/);
  assert.match(svc, /RefreshIntervalMs\s*=\s*25000/);
  assert.match(svc, /AssignFriendlyChineseNames/);
  assert.match(svc, /DEVPKEY_Device_ContainerId/);
  assert.match(svc, /DEVPKEY_Bluetooth_ClassOfDevice/);

  const state = read("src/MaxTool.App/MaxTool.App.Native/SystemControlState.cs");
  assert.match(state, /PeripheralBatteries/);

  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.match(appJs, /class="ac-card ac-peripherals-card"/);
  assert.match(appJs, /data-qam-card-id="peri"/);
  assert.match(appJs, /if \(!items\.length\)/);
  assert.match(appJs, /data-peri-host="home"/);
  assert.match(appJs, /data-peri-host="qam"/);
  assert.doesNotMatch(appJs, /r_renderQamPeripheralCard/);

  const layout = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  assert.match(layout, /"peripherals"/);
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  assert.match(editor, /peripherals:/);
  assert.match(editor, /peri:\s*\{\s*label:\s*"外设电量"/);
});

test("Home layout device presets (handheld / laptop / desktop)", () => {
  const layout = read("src/MaxTool.App/WebUI/u53-home-layout.js");
  assert.match(layout, /handheld:\s*\{/);
  assert.match(layout, /laptop:\s*\{/);
  assert.match(layout, /desktop:\s*\{/);
  assert.match(layout, /hidden:\s*\["charge",\s*"eco"/);
  assert.match(layout, /buildDevicePresetPrefs/);
});

test("Footer Guide button and 5-step onboarding wizard", () => {
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.match(appJs, /id="btnLegendGuide"/);
  assert.match(appJs, /completeOnboarding/);
  assert.match(appJs, /setDisabledModules/);

  const wizard = read("src/MaxTool.App/WebUI/onboarding-wizard.js");
  assert.match(wizard, /MaxToolOnboarding/);
  assert.match(wizard, /computeEnabledModules/);
  assert.match(wizard, /data-onb-device/);
  assert.match(wizard, /data-onb-scene/);
  assert.match(wizard, /data-onb-theme/);
  assert.match(wizard, /data-onb-toggle-adv/);
  assert.match(wizard, /ac-modal-box mt-onb-modal/);
  assert.match(wizard, /snapshot\?\.hardwareProfile/);

  const store = read("src/MaxTool.Core/MaxTool.Core.Config/SettingsStore.cs");
  assert.match(store, /OnboardingCompleted/);
});

test("AI Skill SKILL.md builder contains no token and UI has export + prompts", () => {
  const ai = read("src/MaxTool.App/MaxTool.App.Services/LocalAiApiService.cs");
  const match = ai.match(/public string BuildAiSkillMarkdown\(\)[\s\S]*?public string BuildAiPromptExamplesText/);
  assert.ok(match, "BuildAiSkillMarkdown found");
  assert.doesNotMatch(match[0], /\b_token\b/, "SKILL.md must never embed live token");

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.match(bridge, /"skill"\s*=>\s*api\.BuildAiSkillMarkdown\(\)/);
  assert.match(bridge, /case "exportAiSkill":/);

  const appJs = read("src/MaxTool.App/WebUI/app.js");
  assert.match(appJs, /id="btnAiApiCopySkill"/);
  assert.match(appJs, /id="btnAiApiExportSkillDesktop"/);
  assert.match(appJs, /id="btnAiApiInstallSkillAgents"/);
  assert.match(appJs, /data-ai-prompt=/);
});
