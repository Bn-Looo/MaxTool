"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");
const appCode = read("src/MaxTool.App/WebUI/app.js");
const plain = (v) => JSON.parse(JSON.stringify(v));

function sliceBetween(src, from, to) {
  const i = src.indexOf(from);
  assert.ok(i >= 0, `Start marker not found: ${from}`);
  const j = src.indexOf(to, i);
  assert.ok(j > i, `End marker not found after ${from}: ${to}`);
  return src.slice(i, j);
}

test("MT-12, NEW-02, NEW-07, NEW-08: CPU topology invalid gate, E-core 1-core mapping, hybrid preset budget, and rollback alert", () => {
  const pageCode = read("src/MaxTool.App/WebUI/cpu-power-tune-page.js");
  const ctx = { window: {} };
  vm.runInNewContext(pageCode, ctx);
  const api = ctx.window.MaxToolCpuPowerTune;
  assert.ok(api && typeof api.allocateHybridPreset === "function");

  // NEW-07: 8P+4E hybrid budget allocation
  assert.deepEqual(plain(api.allocateHybridPreset(6, 8, 4)), { maxCores: 6, maxPCores: 4, maxECores: 2 });
  assert.deepEqual(plain(api.allocateHybridPreset(4, 8, 4)), { maxCores: 4, maxPCores: 2, maxECores: 2 });

  // MT-12: invalid topology refuses fabricated 1-core identity and disables write controls
  const invalidHtml = api.render({
    topology: { topologyValid: false, totalPhysicalCores: 0, pCoreCount: 0, eCoreCount: 0 },
    coreParking: { supported: false, message: "尚未读取到有效的处理器核心拓扑" },
    undervolt: {},
    guard: {}
  }, {}, () => "");
  assert.ok(invalidHtml.includes("尚未确认处理器信息，调节已暂停"), "invalid topology notice expected");
  assert.ok(!invalidHtml.includes("1 核 1 线程"), "must not fabricate 1-core 1-thread");

  // NEW-08: pending rollback renders explicit warning with unrestored slots
  const rollbackHtml = api.render({
    topology: { topologyValid: true, totalPhysicalCores: 12, totalLogicalProcessors: 20, isHybrid: true, pCoreCount: 8, eCoreCount: 4 },
    coreParking: {
      supported: true,
      hasPendingRollback: true,
      unrestoredSlots: ["E核下限(当前25%/应为100%)"],
      ac: {},
      dc: {}
    },
    undervolt: {},
    guard: {}
  }, {}, () => "");
  assert.ok(rollbackHtml.includes("上次软关核自动恢复未完成"));
  assert.ok(rollbackHtml.includes("E核下限(当前25%/应为100%)"));

  // r_parkingIdentity in app.js returns empty string when topologyValid === false
  const parkIdFn = vm.runInNewContext(
    sliceBetween(appCode, "function r_isValidParkingTopology(", "function r_mergeCpuPowerTuneStatus(") + ";r_parkingIdentity",
    { window: { MaxToolCpuPowerTune: api }, r_state: { snapshot: { cpuPowerTuneStatus: { topology: { topologyValid: false, totalPhysicalCores: 0 } } } } }
  );
  assert.equal(parkIdFn(), "");
  const parkIdValidFn = vm.runInNewContext(
    sliceBetween(appCode, "function r_isValidParkingTopology(", "function r_mergeCpuPowerTuneStatus(") + ";r_parkingIdentity",
    { window: { MaxToolCpuPowerTune: api }, r_state: { snapshot: { cpuPowerTuneStatus: { topology: { topologyValid: true, totalPhysicalCores: 1, pCoreCount: 1, eCoreCount: 0 } } } } }
  );
  assert.equal(parkIdValidFn(), "1:1:0");
});

test("MT-14: GPU monitor source state survives re-renders and rolls back to last confirmed value after consecutive failures", () => {
  assert.ok(appCode.includes("lastConfirmedEgpuSrc"), "r_state must persist lastConfirmedEgpuSrc");
  assert.ok(appCode.includes("r_state.egpuSrcSeq"), "request sequence must live on r_state across re-renders");
  assert.doesNotMatch(appCode, /let previous\s*=\s*sel\.value/, "must not overwrite rollback target with unconfirmed select value");
});

test("MT-23 & MT-30: boost tri-state (live/last_known/unknown) and sensor validity/freshness gates", () => {
  const snippet = sliceBetween(appCode, "function r_readValidApuWatts(", "function r_patchLiveTelemetryDom(");
  const env = {
    r_readFrameEvidence: () => ({ fps: 0 }),
    r_stripSampleFresh: (sys) => Boolean(sys?._fresh)
  };
  vm.runInNewContext(snippet, env);

  // MT-23: boost UI never defaults to aggressive on unknown or failed readback
  assert.deepEqual(plain(env.r_resolveBoostUi({ cpuBoostKnown: false, cpuBoostState: "unknown", cpuBoostMode: "" })), {
    activeMode: "",
    state: "unknown",
    shortText: "--",
    badgeText: "--"
  });
  const lastKnown = plain(env.r_resolveBoostUi({
    cpuBoostKnown: false,
    cpuBoostState: "last_known",
    cpuBoostLastKnownMode: "efficient",
    cpuBoostMode: ""
  }));
  assert.equal(lastKnown.activeMode, "");
  assert.equal(lastKnown.state, "last_known");
  assert.equal(lastKnown.shortText, "上次·平衡");

  // MT-30: invalid or stale samples clear to null, while genuine 0% and 0.0W with valid flags survive
  const invalidView = env.nativeMonitorView({
    _fresh: true,
    gpuUsageValid: false,
    gpuUsagePercent: 0,
    apuPowerValid: false,
    apuPowerWatts: 0,
    hasBattery: false,
    batteryPercentKnown: false,
    batteryPercent: 100
  });
  assert.equal(invalidView.gpuUsagePercent, null);
  assert.equal(invalidView.apuPowerWatts, null);
  assert.equal(invalidView.batteryPercent, null);

  const zeroValidView = env.nativeMonitorView({
    _fresh: true,
    cpuUsagePercent: 0,
    gpuUsageValid: true,
    gpuUsagePercent: 0,
    apuPowerValid: true,
    apuPowerWatts: 0,
    hasBattery: true,
    batteryPercentKnown: true,
    batteryPercent: 0
  });
  assert.equal(zeroValidView.cpuUsagePercent, 0);
  assert.equal(zeroValidView.gpuUsagePercent, 0);
  assert.equal(zeroValidView.apuPowerWatts, 0);
  assert.equal(zeroValidView.batteryPercent, 0);

  const staleView = env.nativeMonitorView({
    _fresh: false,
    cpuUsagePercent: 55,
    gpuUsageValid: true,
    gpuUsagePercent: 80,
    apuPowerValid: true,
    apuPowerWatts: 28.5,
    cpuTempC: 72,
    hasBattery: true,
    batteryPercentKnown: true,
    batteryPercent: 88
  });
  assert.equal(staleView.cpuUsagePercent, null);
  assert.equal(staleView.gpuUsagePercent, null);
  assert.equal(staleView.apuPowerWatts, null);
  assert.equal(staleView.cpuTempC, null);
  assert.equal(staleView.batteryPercent, null);
});

test("NEW-06 & MT-31/NEW-01: unverified foreground processes cannot enter OP/trainer actions, and Big Picture poster arrows stay unified", () => {
  const fnCode = sliceBetween(appCode, "function r_isConfirmedGameTarget(", "function r_getActiveGame(");
  const isConfirmed = vm.runInNewContext(fnCode + ";r_isConfirmedGameTarget", { r_state: { snapshot: { games: [{ id: "steam:730", platform: "Steam" }] } } });
  assert.equal(isConfirmed({ id: "proc:999", platform: "RunningProcess" }), false);
  assert.equal(isConfirmed({ id: "running:notepad", platform: "Steam" }), false);
  assert.equal(isConfirmed({ id: "steam:730", platform: "Steam" }), true);

  const trainerJs = read("src/MaxTool.App/WebUI/trainer-page.js");
  const trnCtx = { window: {}, document: { addEventListener() {} } };
  vm.runInNewContext(trainerJs, trnCtx);
  const api = { state: { snapshot: { games: [{ id: "steam:730", platform: "Steam", title: "CS2" }] } } };
  const unverifiedDock = trnCtx.window.HZTrainer.dockButton(api, { id: "proc:123", platform: "RunningProcess", title: "Notepad" });
  assert.ok(unverifiedDock.includes("disabled"), "unverified RunningProcess must disable trainer dock button");
  const verifiedDock = trnCtx.window.HZTrainer.dockButton(api, { id: "steam:730", platform: "Steam", title: "CS2" });
  assert.ok(verifiedDock.includes("data-trn-dock"), "confirmed library game renders active trainer dock button");

  // MT-31 & NEW-01: ArrowLeft/ArrowRight poster sync only runs when focus is on non-editable [data-bp-select], never inside #bpSearchInput
  assert.ok(appCode.includes('const r_nativeInput = r_e_53.target?.closest?.("input, textarea, select, [contenteditable], [contenteditable=true], [data-native-arrows]");'));
  assert.ok(appCode.includes('if (r_nativeInput) return;'));
  assert.ok(appCode.includes('const r_posterEl = r_e_53.target?.closest?.("[data-bp-select]") || r_activeEl?.closest?.("[data-bp-select]")'));
  assert.doesNotMatch(appCode, /const idx = cards\.findIndex\(c => c\.id === state\.selectedId\);\s*if \(e\.key === "ArrowRight"/);
});

test("MT-38 & NEW-10: App Store tracks rising completion per taskId and protects newer download directory picks", () => {
  const storeJs = read("src/MaxTool.App/WebUI/app-store.js");
  assert.ok(storeJs.includes("seenInstalledTaskIds"), "must track completion by unique taskId");
  assert.ok(storeJs.includes("countInstallCompletedByApp"), "must support taskId-less count rising edge fallback");
  assert.ok(storeJs.includes("if (dirAtRequest === dirGeneration && res.downloadDir)"), "stale status poll must not overwrite newer picked folder");
});

test("MT-41, MT-42, NEW-03, NEW-05, NEW-09: QAM wrapping CSS, 640px keybar wrap, touch preset labels/toasts, and serialized global input toggles", () => {
  const css = read("src/MaxTool.App/WebUI/theme-system-060g.css");
  assert.match(css, /grid-auto-flow:\s*row\s*!important/);
  assert.match(css, /grid-auto-columns:\s*unset\s*!important/);
  assert.match(css, /@media\s*\(max-width:\s*820px\)[\s\S]*?\.ac-kbl-row[\s\S]*?grid-template-columns:\s*repeat\(3,\s*minmax\(0,\s*1fr\)\)\s*!important/);

  const enUs = read("src/MaxTool.App/WebUI/i18n/en-US.js");
  for (const k of ["双触控", "PS4 触控", "极简双触控+鼠标", "PS4 双触控板"]) {
    assert.ok(enUs.includes(`"${k}"`), `en-US.js missing key: ${k}`);
  }

  const inputJs = read("src/MaxTool.App/WebUI/global-input-pages.js");
  assert.doesNotMatch(inputJs, /btn\.textContent\.trim\(\)/, "must not read full button textContent combining short+long spans");
  assert.ok(inputJs.includes("targetNext = !(settings?.globalWheelEnabled === true);"), "wheel toggle must invert latest queued state");
  assert.ok(inputJs.includes("targetNext = !(settings?.globalTouchpadEnabled === true);"), "touchpad toggle must invert latest queued state");
});
