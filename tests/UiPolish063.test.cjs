"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("v0.63 4-page UI polish & visual gamepad diagnostics regression guards", () => {
  const ksJs = read("src/MaxTool.App/WebUI/keymap-studio.js");
  const giJs = read("src/MaxTool.App/WebUI/global-input-pages.js");
  const jcJs = read("src/MaxTool.App/WebUI/joycon-merge-page.js");
  const appJs = read("src/MaxTool.App/WebUI/app.js");
  const themeCss = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  const mpCss = read("src/MaxTool.App/WebUI/maxtool-player.css");
  const indexHtml = read("src/MaxTool.App/WebUI/index.html");

  // 1. KeymapStudio exports valid front SVG for Input Diagnostics
  assert.ok(ksJs.includes("getPadSvg: () => art.front"), "getPadSvg must return art.front");
  assert.ok(ksJs.includes("getRearPadSvg: () => art.rear"), "getRearPadSvg must return art.rear");
  assert.ok(!ksJs.includes("art.pads"), "must not reference undefined art.pads");
  for (const padId of ['data-pad=\\"A\\"', 'data-pad=\\"L3\\"', 'data-pad=\\"R3\\"', 'data-pad=\\"LT\\"', 'data-pad=\\"RT\\"']) {
    assert.ok(ksJs.includes(padId), `art.front must include ${padId}`);
  }

  // 2. Input Diagnostics auto-starts on entry + hover preview + live thumbstick transform
  assert.ok(giJs.includes("diagEnabled = !diagUserPaused;"), "diagnostics auto-enables unless user paused");
  assert.ok(giJs.includes("is-hover-preview"), "diagnostics supports pill hover preview on SVG");
  assert.ok(giJs.includes('g[data-pad="L3"]') && giJs.includes("style.transform"), "diagnostics moves LS/RS SVG knobs live");
  assert.ok(themeCss.includes(".gi-diag-svg-wrap [data-pad].is-pressed .pface"), "diagnostics highlights pressed SVG button faces");

  // 3. Appearance compact desktop live preview studio
  assert.ok(appJs.includes("mt-ap-studio") && appJs.includes("mt-ap-desktop-frame"), "appearance page renders live desktop preview frame");
  assert.ok(appJs.includes("data-ap-preview-palette") && !appJs.includes('mt-ap-desktop-frame" data-look-palette='), "theme tint stays inside mini window without tinting whole desktop");
  assert.ok(appJs.includes('id="rcFitMax3"') && !appJs.includes("ghost-btn"), "rcFitMax3 syncs with pill-btn style system");
  assert.ok(appJs.includes("data-ap-instant-theme") && appJs.includes("data-ap-instant-notice"), "appearance supports instant theme and notice switching");
  assert.ok(appJs.includes("r_UI_STYLES") && appJs.includes("mt-ui-style-preview"), "appearance preserves 6 UI style previews");
  assert.ok(themeCss.includes(".mt-ap-desktop-frame") && themeCss.includes(".mt-ap-theme-grid") && themeCss.includes("flex-direction: row !important"), "theme CSS styles compact preview studio and horizontal theme chips");
  assert.ok(!themeCss.includes("--mt-label-plate"), "must never reintroduce --mt-label-plate");

  // 4. NS Joy-Con Merge balanced layout (rules moved into left card, 3-col bindings)
  const renderStart = jcJs.indexOf("function render(settings, jcStatus, renderSwitch)");
  const leftCardEnd = jcJs.indexOf("</section>", renderStart);
  const rulesIdx = jcJs.indexOf("jc-rules-box", renderStart);
  assert.ok(renderStart >= 0 && leftCardEnd > renderStart && rulesIdx > renderStart && rulesIdx < leftCardEnd, "jc-rules-box must live inside left stage card");
  assert.ok(jcJs.includes("jc-live-bar") && jcJs.includes("jc-bind-card"), "Joy-Con keeps live bar and bottom bindings card");
  assert.ok(mpCss.includes("repeat(3, minmax(0, 1fr))"), "Joy-Con bindings use 3-column grid on wide screens");

  // 5. Screen Touchpad de-crowded 7 rows + quick presets + full-height fill + general wording
  assert.ok(!giJs.includes("不挡掌机屏幕"), "removed handheld-only badge wording");
  assert.ok(giJs.includes("不遮挡游戏画面") && giJs.includes("触屏电脑 / 平板通用"), "uses general-purpose touchpad wording");
  assert.ok(giJs.includes("gi-single-slider") && giJs.includes("data-vpad-preset") && giJs.includes("gi-touch-bottom-grid"), "touchpad has dedicated sliders, quick presets, and bottom 3-card strip");
  assert.ok(mpCss.includes(".gi-touch-grid") && mpCss.includes(".gi-single-slider") && mpCss.includes(".jc-hub-wrap:has(.gi-touch-grid)"), "maxtool-player.css defines full-height touchpad layout");

  // 6. Cache version updated
  assert.match(indexHtml, /theme-system-060g\.css\?v=\d{8}v\d+[a-z]*/);

  // 7. Startup registration COM readback handles FileNotFoundException / DirectoryNotFoundException
  const bridgeCs = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.ok(
    bridgeCs.includes("catch (FileNotFoundException)") && bridgeCs.includes("catch (DirectoryNotFoundException)"),
    "ReadStartupRegistration Enabled() must catch CLR-marshaled 0x80070002/0x80070003 exceptions"
  );
});
