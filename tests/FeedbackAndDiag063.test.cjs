"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const root = path.resolve(__dirname, "..");
const read = (rel) => fs.readFileSync(path.join(root, rel), "utf8");

test("Diagnostic export skips preview modal and defaults details + settings to true", () => {
  const app = read("src/MaxTool.App/WebUI/app.js");
  assert.doesNotMatch(app, /r_previewDiagnosticExport/);
  assert.match(app, /生成诊断包/);
  assert.match(app, /includeDetails:\s*true/);
  assert.match(app, /includeSettings:\s*true/);
  assert.match(app, /r_renderAppFeedbackCard\(\)/);
  assert.match(app, /data-app-feedback-submit/);
  assert.match(app, /r_fb\.attachDiagnostic !== false \? "checked"/);

  const bridge = read("src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs");
  assert.match(bridge, /case "submitAppFeedback":/);
  assert.match(bridge, /SubmitAppFeedbackAsync/);
  assert.match(bridge, /BuildDiagnosticBundleCore/);
  assert.match(bridge, /RaiseNotice\("诊断包已生成到桌面/);

  const html = read("src/MaxTool.App/WebUI/index.html");
  assert.match(html, /app\.js\?v=\d{8}v\d+[a-z]*/);
});
