"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("HybridCoreSchedulerService supports dual_ccd, single_cluster, and CheckCoreParkingConflict", () => {
  const src = read("src/MaxTool.Core/MaxTool.Core.Scheduling/HybridCoreSchedulerService.cs");
  assert.match(src, /dual_ccd/);
  assert.match(src, /single_cluster/);
  assert.match(src, /优先 CCD0/);
  assert.match(src, /优先 CCD1/);
  assert.match(src, /CheckCoreParkingConflict/);
  assert.match(src, /DetectTopology/);
  assert.match(src, /GetModeDisplayName/);
});

test("CpuSchedulerService implements pure-memory dual-CCD fallback and explicit-rule yielding", () => {
  const sched = read("src/MaxTool.Core/MaxTool.Core.Scheduling/CpuSchedulerService.cs");
  assert.match(sched, /GlobalFallbackCcd0Revision\s*=\s*-101L/);
  assert.match(sched, /GlobalFallbackCcd1Revision\s*=\s*-102L/);
  assert.match(sched, /GlobalCorePreference/);
  assert.match(sched, /TryBuildGlobalCcdFallback/);
  assert.match(sched, /hasExplicitRule/);
  assert.match(sched, /active\.ConfigRevision >= 0/);

  const session = read("src/MaxTool.Core/MaxTool.Core.Scheduling/CpuScheduleSession.cs");
  assert.match(session, /IsGlobalFallback\s*=>\s*ConfigRevision < 0/);
});

test("WebUiBridge wires bidirectional conflict check between core scheduling and core parking", () => {
  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  const setHybrid = bridge.match(/private object SetHybridCoreMode[\s\S]*?\n\t\}/);
  assert.ok(setHybrid, "SetHybridCoreMode not found");
  assert.match(setHybrid[0], /CheckCoreParkingConflict/);
  assert.match(setHybrid[0], /SyncCpuScheduling/);

  const setParking = bridge.match(/private object HandleSetCoreParking[\s\S]*?\n\t\}/);
  assert.ok(setParking, "HandleSetCoreParking not found");
  assert.match(setParking[0], /CheckCoreParkingConflict/);
  assert.match(setParking[0], /已自动将核心调度切回「自动」/);
});

test("Frontend homepage and QAM use dynamic 核心调度 without adding cross-page status bar to CPU scheduling page", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  assert.match(app, /function r_buildCoreScheduleUi\(/);
  assert.match(app, /r_renderSegmented\("data-hybrid-core-mode", r_coreSched\.options/);
  assert.match(app, /r_renderSegmented\("data-hybrid-core-mode", r_coreSched_qam\.options/);
  assert.match(app, /核心调度/);
  assert.doesNotMatch(app, /大小核调度/);
  assert.doesNotMatch(app, /当前首页核心调度/);

  const index = read("src/MaxTool.App/WebUI/index.html");
  assert.match(index, /app\.js\?v=\d{8}v\d+[a-z]*/);
});
