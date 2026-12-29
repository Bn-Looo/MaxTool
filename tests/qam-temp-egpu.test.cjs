"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const appPath = path.join(__dirname, "..", "src", "MaxTool.App", "WebUI", "app.js");
const src = fs.readFileSync(appPath, "utf8");

function loadHelper() {
  const m = src.match(/function r_formatQamQuickStatus\(r_sys, r_egpu, r_english\) \{[\s\S]*?\n  \}/);
  assert.ok(m, "r_formatQamQuickStatus must exist in app.js");
  const fn = vm.runInNewContext(`(${m[0]})`, {});
  return (...args) => ({ ...fn(...args) });
}

test("wired into both initial render and r_paintEgpuDetected", () => {
  const calls = src.match(/r_formatQamQuickStatus\(/g) || [];
  assert.ok(calls.length >= 4, `expected declaration + initial render + paint calls, got ${calls.length}`);
  assert.doesNotMatch(src, /data-egpu-quick-status[^>]*>独显：状态未确认</);
});

test("iGPU (8060S) with stale/unknown dGPU shows CPU/GPU temp instead of stale dGPU error", () => {
  const fn = loadHelper();
  const res = fn({ cpuTempC: 32, gpuTempC: 29 }, { mark: "unknown", caption: "独显：状态过期 · 等待刷新" }, false);
  assert.deepEqual(res, { text: "C 32° / G 29°", mark: "temp" });
});

test("connected dGPU keeps dGPU caption", () => {
  const fn = loadHelper();
  const res = fn({ cpuTempC: 55, gpuTempC: 60 }, { mark: "connected", caption: "独显：已连接" }, false);
  assert.deepEqual(res, { text: "独显：已连接", mark: "connected" });
});

test("attached stale dGPU (pending) and read error keep real dGPU warning", () => {
  const fn = loadHelper();
  const staleAttached = fn({ cpuTempC: 45, gpuTempC: 40 }, { mark: "pending", caption: "独显：已接入 · 状态待刷新" }, false);
  assert.deepEqual(staleAttached, { text: "独显：已接入 · 状态待刷新", mark: "pending" });
  const err = fn({ cpuTempC: 45, gpuTempC: 40 }, { mark: "error", caption: "独显：读取异常 · 连接未确认" }, false);
  assert.deepEqual(err, { text: "独显：读取异常 · 连接未确认", mark: "error" });
});

test("unplugged dock (disconnected) falls back to CPU/GPU temp", () => {
  const fn = loadHelper();
  const res = fn({ cpuTempC: 48.6, gpuTempC: 42.2 }, { mark: "disconnected", caption: "独显：未连接" }, false);
  assert.deepEqual(res, { text: "C 49° / G 42°", mark: "temp" });
});

test("no temperature data shows localized iGPU fallback", () => {
  const fn = loadHelper();
  assert.deepEqual(fn({}, { mark: "unknown", caption: "独显：状态未确认" }, false), { text: "核显 · 暂无温度", mark: "unknown" });
  assert.deepEqual(fn({}, { mark: "disconnected", caption: "Disconnected" }, true), { text: "iGPU · No temp", mark: "disconnected" });
});
test("live telemetry and snapshot update the same temperature label", () => {
  assert.ok(src.includes("r_refreshQuickTemperature(r_state.snapshot?.systemControl, r_data_3)"));
  assert.ok(src.includes("if (r_IS_QAM) r_refreshQuickTemperature(r_sys_12, r_egpuStatus())"));
  const node = {dataset:{}};
  const paint = vm.runInNewContext("(" + src.match(/function r_refreshQuickTemperature[\s\S]*?\n  \}/)[0] + ")", {document:{querySelectorAll:()=>[node]}, r_formatQamQuickStatus:loadHelper(), r_egpuIsEnglish:()=>true});
  for (const cpuTempC of [42,53]) {
    paint({cpuTempC,gpuTempC:38},{mark:"unknown"});
    assert.equal(node.textContent, "C "+cpuTempC+"\u00b0 / G 38\u00b0");
  }
});
