const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("Fan curve backend implements bidirectional smooth ramp-up and gentler ramp-down while preserving 98C protection", () => {
  const ctrl = read("src/MaxTool.Core/MaxTool.Core.Services/FanRiseDelayController.cs");
  const daemon = read("src/MaxTool.App/MaxTool.App.Native/PawnIoHardwareDaemon.cs");
  const receipt = read("src/MaxTool.Core/MaxTool.Core.Services/FanSettingReceipt.cs");

  assert.ok(ctrl.includes("ResolveFallDurationSeconds"), "FanRiseDelayController must compute gentler ramp-down duration");
  assert.ok(ctrl.includes("_rampDir"), "FanRiseDelayController must track ramp direction (+1 / -1)");
  assert.ok(ctrl.includes("tempC >= 100"), "FanRiseDelayController must keep 100C immediate bypass");

  assert.ok(daemon.includes("rampingDown"), "PawnIoHardwareDaemon must handle smooth ramp-down ticks");
  assert.ok(daemon.includes("int maxFallStep = (smoothCurveActive ? 6 : 15);"), "PawnIoHardwareDaemon must replace abrupt -40 drop with gentle fall steps");
  assert.ok(daemon.includes("thermalCritical || tempC >= 100"), "PawnIoHardwareDaemon must preserve 98C/100C emergency bypass");

  assert.ok(receipt.includes("双向平滑"), "FanSettingReceipt must report bidirectional smoothing copy");
});

test("Memory clean game protection filters out unverified desktop apps and exposes protectedReason end-to-end", () => {
  const cleaner = read("src/MaxTool.Core/MaxTool.Core.Services/MemoryCleanerService.cs");
  const coord = read("src/MaxTool.Core/MaxTool.Core.Services/MemoryCleanTaskCoordinator.cs");
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const notice = read("src/MaxTool.App/MaxTool.App/NoticeCopy.cs");
  const studio = read("src/MaxTool.App/WebUI/appearance-studio-052.js");
  const app = read("src/MaxTool.App/WebUI/app.js");

  assert.ok(cleaner.includes("IsExcludedNonGameProcess") && cleaner.includes("\"antigravity\"") && cleaner.includes("\"wallpaper64\""), "MemoryCleanerService must exclude common desktop/wallpaper apps");
  assert.ok(cleaner.includes("public string? ProtectedReason { get; init; }"), "CleanReport must carry ProtectedReason");
  assert.ok(coord.includes("ProtectedReason"), "MemoryCleanTaskCoordinator must propagate ProtectedReason");
  assert.ok(bridge.includes("DetectMemoryCleanProtectedGame") && bridge.includes("!IsUnverifiedProcessEntry"), "WebUiBridge must exclude unverified non-game entries from memory clean game protection");
  assert.ok(notice.includes("ProtectedReason"), "NoticeCopy must show protected game/process name when present");
  assert.ok(studio.includes("protectedReason:typeof raw.summary.protectedReason"), "appearance-studio-052.js must preserve protectedReason");
  assert.ok(app.includes("r_protGame") && app.includes("protGame"), "Both console and QAM memory clean buttons must surface protectedReason");
});

test("Free-layout editor supports detached widget drag-back to parent card, drag into custom group, auto anti-overlap, and responsive viewport reflow", () => {
  const editor = read("src/MaxTool.App/WebUI/free-layout-editor.js");
  const css = read("src/MaxTool.App/WebUI/maxtool-unified-v066.css");
  const app = read("src/MaxTool.App/WebUI/app.js");
  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");

  assert.ok(editor.includes("resolveDetachedDropTarget"), "startHomeCardMove must resolve dock-back and group drop targets for w:* cards");
  assert.ok(editor.includes('dropTarget?.mode === "dockback"') && editor.includes('dropTarget?.mode === "group"'), "startHomeCardMove onUp must commit dock-back and group-drop");
  assert.ok(editor.includes("resolveCanvasOverlaps") && editor.includes("hasAnyCanvasOverlap"), "free-layout-editor must automatically resolve overlapping cards");
  assert.ok(editor.includes("reflowFreeCanvasForViewport") && editor.includes("data-ui-font-scale"), "free-layout-editor must reflow free canvas on resize and font-scale changes");
  assert.ok(css.includes(".mt-home-layout-entry") && css.includes("flex-wrap: wrap"), "Free-layout toolbar must wrap cleanly on narrow/large-font viewports");
  assert.ok(css.includes("width: 20px;") && css.includes("height: 20px;"), "Card edit pills must use enlarged 20px hit targets");
  assert.ok(app.includes("双向平滑 ") && enUs.includes("Bidirectional smooth $1s"), "Fan bidirectional smoothing UI copy and en-US regex must stay synchronized");
});
