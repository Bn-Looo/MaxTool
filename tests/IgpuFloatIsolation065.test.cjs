const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const src = file => fs.readFileSync(path.join(__dirname, "../src/MaxTool.App", file), "utf8");
const service = src("MaxTool.App.Native/SystemControlService.cs");
const state = src("MaxTool.App.Native/SystemControlState.cs");
const snapshot = src("MaxTool.App.Native/AmdTelemetrySnapshot.cs");
const amd = src("MaxTool.App.Native/AmdGpuTelemetryService.cs");
const bridge = src("MaxTool.App.Bridge/WebUiBridge.cs");
function block(code, start, end) {
  const i = code.indexOf(start), j = code.indexOf(end, i+1);
  assert.ok(i >= 0 && j > i, start);
  return code.slice(i, j);
}
test("BE12: current successful ADL PMLog raw slots establish independent validity; default unknown", () => {
  for (const code of [state, snapshot]) {
    assert.match(code, /bool IgpuUsageValid\s*\{\s*get;\s*set;\s*\}/);
    assert.match(code, /bool IgpuClockValid\s*\{\s*get;\s*set;\s*\}/);
    assert.match(code, /long IgpuTelemetryCapturedTickMs\s*\{\s*get;\s*set;\s*\}/);
  }
  const fill = block(amd, "private void FillFromAdl", "public void RecordHistoryPoint");
  assert.match(fill, /if\s*\(QuerySensors\(_adlAdapterIndex,[^]*?if\s*\(_igpuAdlIdentityConfirmed\)/);
  assert.match(fill, /IgpuUsageValid\s*=\s*IgpuFloatTelemetry\.IsUsageReadingValid\(slots\[19\]\.Supported\s*!=\s*0,\s*slots\[19\]\.Value\)/);
  assert.match(fill, /IgpuClockValid\s*=\s*IgpuFloatTelemetry\.IsClockReadingValid\(slots\[1\]\.Supported\s*!=\s*0,\s*slots\[1\]\.Value\)/);
  assert.match(fill, /capturedTick\s*=\s*Environment\.TickCount64/);
  assert.match(fill, /IgpuTelemetryCapturedTickMs\s*=\s*capturedTick/);
});
test("BE12: telemetry survives eGPU monitor override independently", () => {
  for (const field of ["IgpuUsageValid", "IgpuClockValid", "IgpuTelemetryCapturedTickMs"]) {
    assert.match(service, new RegExp("systemControlState\\."+ field +"\\s*=\\s*amdTelemetrySnapshot\\."+field+";"));
  }
  assert.match(service, /systemControlState\.IgpuName\s*=\s*amdTelemetrySnapshot\.AdapterLabel;/);
  assert.match(service, /systemControlState\.IgpuUsagePercent\s*=\s*amdTelemetrySnapshot\.GpuUsagePercent;/);
  assert.match(service, /systemControlState\.IgpuClockMhz\s*=\s*amdTelemetrySnapshot\.GfxClockMhz;/);
  const over = block(service, "private void ApplyGpuSourceOverride", "private NvidiaGpuSensors? GetNvidiaSensorsCached");
  assert.doesNotMatch(over, /snapshot\.Igpu(?:Name|UsagePercent|ClockMhz|UsageValid|ClockValid|TelemetryCapturedTickMs)\s*=/);
});
test("BE12: only valid, fresh integrated samples reach periodic float controller; auto and fixed separate", () => {
  const tick = block(bridge, "private void TickIgpuClockControl", "private object SetIgpuClock");
  assert.match(tick, /if\s*\(text\s*==\s*"auto"\)\s*\{\s*return;/);
  assert.match(tick, /if\s*\(text\s*==\s*"fixed"\)[^]*?SetIgpuClock\(num\)[^]*?else if\s*\(text\s*==\s*"float"\)/);
  assert.match(tick, /if\s*\(!IgpuFloatTelemetry\.TryCreate\(sys\.HardwareService\.IgpuClockSupported,\s*text,\s*sys\.IgpuUsageValid,\s*sys\.IgpuClockValid,\s*sys\.IgpuUsagePercent,\s*sys\.IgpuClockMhz,\s*sys\.IgpuTelemetryCapturedTickMs,\s*Environment\.TickCount64,[^]*?\)\)\s*return;/);
  assert.match(tick, /_igpuFloatController\.Evaluate\(nowUtc,\s*telemetry\.UsagePercent,[^]*?telemetry\.ClockMhz\)/);
  assert.doesNotMatch(tick, /\.(?:GpuUsagePercent|GfxClockMhz)\b/);
});
test("BE12: explicit float pending sample cannot write an auto/zero or another GPU; fixed/auto retain own paths", () => {
  const set = block(bridge, "private object SetIgpuClock", "private static bool ShouldRejectIgpuLock");
  const resolve = block(bridge, "private int? ResolveIgpuTargetMhz", "private (bool ok, int appliedMhz, string error) PushIgpuClock");
  assert.match(set, /int\? targetMhz\s*=\s*ResolveIgpuTargetMhz[^]*?if\s*\(targetMhz\.HasValue\)\s*\(flag, appliedMhz, hwError\)\s*=\s*PushIgpuClock\(mode,\s*targetMhz\.Value\)/);
  assert.match(resolve, /if\s*\(!IgpuFloatTelemetry\.TryCreate\(curSys\.HardwareService\.IgpuClockSupported,\s*mode,\s*curSys\.IgpuUsageValid,\s*curSys\.IgpuClockValid,\s*curSys\.IgpuUsagePercent,\s*curSys\.IgpuClockMhz,\s*curSys\.IgpuTelemetryCapturedTickMs,\s*Environment\.TickCount64,[^]*?\)\)\s*return null;/);
  assert.match(resolve, /_igpuFloatController\.Evaluate\(DateTime\.UtcNow,\s*telemetry\.UsagePercent,[^]*?telemetry\.ClockMhz\)/);
  assert.doesNotMatch(resolve, /\.(?:GpuUsagePercent|GfxClockMhz)\b/);
  assert.match(resolve, /return 0;/);
  assert.match(resolve, /RecommendClockForTdp\(spec,\s*_configState\.CurrentTdpWatts\)/);
  assert.doesNotMatch(bridge, /IgpuClockCatalog\.Match\([^,]*\.GpuName\b/);
  assert.ok((bridge.match(/IgpuClockCatalog\.Match\([^,]*\.IgpuName\b/g) || []).length >= 3);
});
