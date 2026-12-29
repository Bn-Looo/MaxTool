"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("AppDownloadService contains 72+ general-purpose apps without handheld-only wording", () => {
  const src = read("src/MaxTool.App/MaxTool.App.Services/AppDownloadService.cs");
  const ids = [
    "amd_gpu", "amd_chipset", "nvidia_app", "ddu", "tbtool", "flydigi",
    "fdm", "todesk", "afterburner", "watttoolkit", "vc_redist_x86",
    "ea_app", "ubisoft", "heroic", "cpuz", "gpuz", "cdi", "cdm", "rustdesk", "nanazip",
    "wps", "douyin", "jianying", "huorong", "wetype", "powertoys",
    "tencent_meeting", "dingtalk", "feishu", "baidu_netdisk", "quark_drive",
    "qqmusic", "tencent_video", "bandizip", "motrix", "pixpin", "aida64", "furmark",
    "vscode", "obsidian", "discord", "kook"
  ];
  for (const id of ids) {
    assert.match(src, new RegExp(`Id = "${id}"`), `Missing app id: ${id}`);
  }
  const matches = src.match(/new StoreAppDef\s*\{/g) || [];
  assert.ok(matches.length >= 72, `Expected >= 72 StoreAppDef entries, got ${matches.length}`);
  assert.doesNotMatch(src, /掌机工具/);
  assert.doesNotMatch(src, /掌机省电/);
  assert.doesNotMatch(src, /掌机大屏模式/);
});

test("AppDownloadService uses atomic .part downloads, cleans up on cancel, and blocks kill during installing", () => {
  const src = read("src/MaxTool.App/MaxTool.App.Services/AppDownloadService.cs");
  assert.match(src, /new FileStream\(partialCandidate, FileMode\.CreateNew/);
  assert.match(src, /File\.Move\(partPath, outPath, overwrite: false\)/);
  assert.match(src, /catch \(OperationCanceledException\)[\s\S]*?File\.Delete\(partPath\)/);
  assert.match(src, /item\.Status == "installing"/);
  assert.match(src, /blockedInstalling = true/);
  assert.match(src, /ResolveDynamicDirectUrlAsync/);
  assert.match(src, /app\.Referer/);
  assert.match(src, /InteractiveOnly/);
});

test("app-store.js exposes universal categories, office presets, and install-time cancel protection", () => {
  const js = read("src/MaxTool.App/WebUI/app-store.js");
  assert.match(js, /id: "drivers", label: "驱动硬件"/);
  assert.match(js, /id: "tools", label: "常用工具"/);
  assert.match(js, /id: "office", label: "办公效率"/);
  assert.match(js, /办公全家桶 \(5\)/);
  assert.match(js, /驱动验机 \(4\)/);
  assert.match(js, /task\.status === "installing"/);
  assert.match(js, /下载并安装/);
  assert.doesNotMatch(js, /掌机工具/);

  const html = read("src/MaxTool.App/WebUI/index.html");
  assert.match(html, /app-store\.js\?v=\d{8}v\d+[a-z]*/);
});
