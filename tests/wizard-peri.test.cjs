const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const root = path.resolve(__dirname, "..");
const appJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/app.js"), "utf8");
const onbJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/onboarding-wizard.js"), "utf8");
const enUsJs = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/i18n/en-US.js"), "utf8");
const indexHtml = fs.readFileSync(path.join(root, "src/MaxTool.App/WebUI/index.html"), "utf8");
const taskMgrCs = fs.readFileSync(path.join(root, "src/MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs"), "utf8");

let passed = 0;
function test(name, fn) {
  fn();
  passed++;
  console.log(`PASS ${name}`);
}

test("r_periDisplayName supports en-US and en", () => {
  const mIsEn = appJs.match(/function r_periIsEn\(\)\s*\{[\s\S]*?\n  \}/);
  const m = appJs.match(/function r_periDisplayName\(it\)\s*\{[\s\S]*?\n  \}/);
  assert.ok(mIsEn && m, "r_periIsEn or r_periDisplayName not found");
  const ctx = {
    document: { documentElement: { dataset: { lang: "en-US" } }, body: { dataset: { lang: "en-US" } } }
  };
  vm.runInNewContext(`${mIsEn[0]}; ${m[0]}; globalThis.fn = r_periDisplayName;`, ctx);
  assert.equal(ctx.fn({ kind: "mouse", displayName: "鼠标2", source: "ble" }), "Mouse 2");
  ctx.document.documentElement.dataset.lang = "en";
  ctx.document.body.dataset.lang = "en";
  assert.equal(ctx.fn({ kind: "gamepad", displayName: "手柄", source: "ble" }), "Gamepad");
  ctx.document.documentElement.dataset.lang = "zh-CN";
  ctx.document.body.dataset.lang = "zh-CN";
  assert.equal(ctx.fn({ kind: "mouse", displayName: "鼠标1", source: "ble" }), "鼠标1");
});

test("en-US.js translates peripheral empty states, counts, and onboarding summary", () => {
  const ctx = { window: {} };
  vm.runInNewContext(enUsJs, ctx);
  const locale = ctx.window.MaxTool_I18N_LOCALES["en-US"];
  assert.ok(locale.exact["暂未检测到在线蓝牙或无线手柄外设"]);
  assert.ok(locale.exact["暂未检测到在线蓝牙或无线手柄外设（不支持 2.4G 私有接收器键鼠）"]);
  assert.ok(locale.exact["未连接"]);
  assert.ok(locale.exact["已完成新手引导并应用布局与模块精简"]);
  assert.ok(locale.exact["保存新手引导失败，请重试"]);
  const hasCountOnline = locale.patterns.some(([re]) => re.test("2 台在线"));
  const hasCountShort = locale.patterns.some(([re]) => re.test("2 台"));
  const hasOnbSummary = locale.patterns.some(([re]) => re.test("将隐藏并停用 3 项"));
  assert.ok(hasCountOnline, "missing ^(\\d+) 台在线$ pattern");
  assert.ok(hasCountShort, "missing ^(\\d+) 台$ pattern");
  assert.ok(hasOnbSummary, "missing ^将隐藏并停用 (\\d+) 项$ pattern");
});

test("5-step onboarding preserves manual module edits, live previews theme/style, and restores on skip", () => {
  assert.ok(appJs.includes("existingDisabled: new Set(curDisabled)"));
  assert.ok(appJs.includes("if (!r_onboardingState._manualTouched)"));
  assert.ok(appJs.includes("r_onboardingState._manualTouched = true;"));
  assert.ok(appJs.includes("r_syncThemeDom(r_onboardingState?.uiTheme || r_snap_3?.settings?.uiTheme || \"aurora\")"));
  assert.ok(appJs.includes("if (st.origTheme) r_syncThemeDom(st.origTheme);"));
  assert.ok(appJs.includes("if (st.origStyle) r_syncUiStyleDom(st.origStyle);"));
  assert.ok(onbJs.includes("data-onb-toggle-adv"));
});

test("onboarding finish delegates to tested coordinator and guards local persistence", () => {
  const finishIdx = appJs.indexOf('if (r_onbCtrl.hasAttribute("data-onb-finish"))');
  assert.ok(finishIdx >= 0);
  const block = appJs.slice(finishIdx, finishIdx + 3600);
  assert.ok(block.includes("MaxToolOnboarding.applySetup"));
  assert.ok(block.includes("requireVerifiedStorage: true"));
  assert.ok(block.includes("flushVerifiedLayoutBackup"));
  assert.ok(block.includes('r_showToast("保存新手引导失败，请重试", "error")'));
  assert.ok(block.includes("r_onboardingState = st;"));
});

test("cache stamps are consistent across index.html and TaskMgrWindowForm.cs", () => {
  const stamps = new Set([...indexHtml.matchAll(/\?v=(\d{8}v[\w-]+)/g)].map(m => m[1]));
  assert.equal(stamps.size, 1, "all front-end resources must share one cache stamp");
  const [stamp] = stamps;
  assert.ok(stamp >= "20261229v072c", "cache stamp must not roll back below 0.71");
  assert.ok(taskMgrCs.includes("?v="+stamp), "TaskMgrWindowForm.cs cache stamp mismatch");
});

test("r_periIsEn and r_periBadgeText prevent 1-frame Chinese flash in en-US mode", () => {
  const mIsEn = appJs.match(/function r_periIsEn\(\)\s*\{[\s\S]*?\n  \}/);
  const mBadge = appJs.match(/function r_periBadgeText\(count, isCompact\)\s*\{[\s\S]*?\n  \}/);
  assert.ok(mIsEn && mBadge, "r_periIsEn or r_periBadgeText not found");
  const ctx = {
    document: { documentElement: { dataset: { lang: "en-US" } }, body: { dataset: { lang: "en-US" } } }
  };
  vm.runInNewContext(`${mIsEn[0]}; ${mBadge[0]}; globalThis.isEn = r_periIsEn; globalThis.badge = r_periBadgeText;`, ctx);
  assert.equal(ctx.isEn(), true);
  assert.equal(ctx.badge(0, false), "Disconnected");
  assert.equal(ctx.badge(2, false), "2 online");
  assert.equal(ctx.badge(2, true), "2 connected");
  assert.ok(appJs.includes('No online Bluetooth or wireless gamepad detected (2.4G proprietary receiver keyboards/mice not supported)'));
  assert.ok(appJs.includes('const text = r_periBadgeText(items.length, false);'));
  assert.ok(appJs.includes('const text = r_periBadgeText(items.length, true);'));
});

console.log(`SUMMARY ${passed}/6 passed`);

assert.match(onbJs, /mt-onb-summary">[^<>]+\$\{disabledCount\}[^<>]+<\/span>/);
