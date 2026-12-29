const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const WEBUI = path.join(__dirname, "..", "src", "MaxTool.App", "WebUI");
const freeJs = fs.readFileSync(path.join(WEBUI, "free-layout-editor.js"), "utf8");
const appJs = fs.readFileSync(path.join(WEBUI, "app.js"), "utf8");
const u53Js = fs.readFileSync(path.join(WEBUI, "u53-home-layout.js"), "utf8");
const css = fs.readFileSync(path.join(WEBUI, "maxtool-unified-v066.css"), "utf8");

test("Ironclad [data-sub-hidden=1] & [data-osd-custom-inactive=1] guard prevents zombie sub-items and OSD leak", () => {
  assert.match(css, /\[data-home-card\]\s+\[data-sub-hidden="1"\]/);
  assert.match(css, /\[data-home-card\]\s+\[data-osd-custom-inactive="1"\]/);
  assert.match(css, /:is\(\.ac-linkage-left,\s*\.ac-linkage-right,\s*\.ac-stage-left,\s*\.ac-smart-fps-slot,\s*\.ac-igpu-left,\s*\.ac-hybrid-right\):not\(\[data-sub-hidden="1"\]\):not\(\[data-mod-hidden="1"\]\):not\(\[hidden\]\)/);
  assert.match(appJs, /data-osd-custom-inactive="\$\{r_acOsdLevel < 3 \? "1" : "0"\}"/);
  assert.match(freeJs, /const isCondInactive = target\.getAttribute\("data-osd-custom-inactive"\) === "1"/);
  assert.match(freeJs, /if \(visSubs\.length === 2\) visSubs\[1\]\.classList\.add\("mt-split-last-vis"\)/);
});

test("getPageZoom multiplies #appShell x .ac-home, fontScaleObs observes body, and applyElementEffectiveZoom preserves subScales", () => {
  assert.match(freeJs, /const shell = document\.getElementById\("appShell"\)/);
  assert.match(freeJs, /return sz \* pz;/);
  assert.match(freeJs, /fontScaleObs\.observe\(document\.body,/);
  assert.match(freeJs, /function applyElementEffectiveZoom\(el,\s*cardFitZoom\)/);
  assert.match(freeJs, /el\.dataset\.mtSubScale = sc\.toFixed\(3\)/);
  assert.match(freeJs, /const isSimpleCard = \(id === "charge" \|\| id === "peripherals"\);/);
  assert.match(freeJs, /id:\s*"power\.asus"/);
});

test("Charge .cw-group slim layout, Fan fluid curve, Telemetry row flow/deep 2-row, OSD atomic groups & symmetric tile grids", () => {
  assert.match(css, /\[data-home-card="charge"\]\s*>\s*\.cw-group\s*>\s*\.cw-row/);
  assert.match(css, /\[data-home-card="fan"\]\[data-fan-mode-active="curve"\]\s*>\s*\.ac-fan-preview[\s\S]*?max-height:\s*none\s*!important/);
  assert.match(css, /\[data-home-card="fan"\]\s+\.ac-fan-foot\s+\.ac-chips[\s\S]*?repeat\(7,\s*minmax\(0,\s*1fr\)\)/);
  assert.match(css, /\.ac-home\[data-home-layout="deep"\]\s*>\s*\.ac-strip\.mt-home-telemetry-band/);
  assert.match(css, /\[data-home-card="telemetry"\]:not\(\[hidden\]\)[\s\S]*?grid-auto-flow:\s*row\s*!important/);
  assert.match(css, /\.ac-osd-split-grp/);
  assert.match(css, /@container mttilecard \(max-width:\s*315px\)/);
  assert.match(css, /body\[data-theme\]\[data-tone="light"\]\s+#appShell\s+:is\(\.seg-group,\s*\.segmented,\s*\.ac-seg\)\s*>\s*:is\(\.seg-btn,\s*\.segmented-btn,\s*\.ac-seg-btn\)\.active[\s\S]*?color:\s*#ffffff\s*!important;[\s\S]*?-webkit-text-fill-color:\s*#ffffff\s*!important/);
  assert.match(css, /\.mt-group-item-wrap\.is-kind-tile\s*>\s*button:not\(\.mt-sub-dockback\)/);
  assert.match(css, /\.mt-group-item-wrap\.is-kind-sub\s*>\s*:not\(\.mt-sub-dockback\):not\(\.mt-sub-resize\)/);
});

test("Smart hideHead keeps header controls, Edit Home preserves free canvas on visibility toggle, Reset restores columns & disabled modules marked", () => {
  assert.match(css, /\[data-mt-card-hide-head="1"\]:not\(\[data-home-card="display"\]\)[\s\S]*?>\s*:is\(span:first-child,\s*\.hh-card-title,\s*\.ac-av-title\)/);
  assert.match(appJs, /const r_preserveCanvas = !r_homeLayoutDraft\._restoredLayout && \(r_homeLayoutDraft\.panel === "telemetry" \|\| !r_layoutOrColsChanged\)/);
  assert.match(freeJs, /root\.MaxToolHomeLayout\.change\(\{\s*\.\.\.curPrefs,\s*panel:\s*"layout"\s*\},\s*"restore"\)/);
  assert.match(u53Js, /function isCardDisabledByModule\(id\)/);
  assert.match(appJs, /\[data-detached-widget="toolbox\.btnHomeCleanMem"\]/);
  assert.match(appJs, /\[data-home-card="eco"\] \.ac-row:has\(#swHomeSleepGuard\)/);
});
