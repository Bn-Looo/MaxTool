// WebUI 静态体检：id 一致性、重复 id、重复函数声明、重复 const/let 顶层变量、事件绑定锚点
const fs = require('fs');
const path = require('path');

const w = process.argv[2] || 'C:/DSH工作区/掌机中控/src/MaxTool.App/WebUI';
const html = fs.readFileSync(path.join(w, 'index.html'), 'utf8');
const js = fs.readFileSync(path.join(w, 'app.js'), 'utf8');

const report = [];

// 1) index.html 里的重复 id
const htmlIds = new Map();
for (const m of html.matchAll(/\bid=["']([^"'{}]+)["']/g)) {
  htmlIds.set(m[1], (htmlIds.get(m[1]) || 0) + 1);
}
const dupHtmlIds = [...htmlIds].filter(([, c]) => c > 1);
report.push(['index.html 重复 id', dupHtmlIds.length ? dupHtmlIds.map(([k, c]) => `${k}×${c}`).join(', ') : '无']);

// 2) app.js 里模板生成的 id
const jsIds = new Set();
for (const m of js.matchAll(/\bid=["']([^"'{}]+)["']/g)) jsIds.add(m[1]);
for (const m of js.matchAll(/id=["'`]\$\{[^}]+\}["'`]/g)) { /* 动态拼接，跳过 */ }

// 3) app.js 引用但两边都没有的 id
const refs = new Map();
for (const m of js.matchAll(/getElementById\(\s*['"`]([^'"`$]+)['"`]\s*\)/g)) refs.set(m[1], (refs.get(m[1]) || 0) + 1);
for (const m of js.matchAll(/querySelector(?:All)?\(\s*['"`]#([\w-]+)['"`]\s*\)/g)) refs.set(m[1], (refs.get(m[1]) || 0) + 1);
const missing = [...refs.keys()].filter((k) => !htmlIds.has(k) && !jsIds.has(k));
report.push(['引用但未定义的 id 数量', String(missing.length)]);
if (missing.length) report.push(['引用但未定义的 id', missing.slice(0, 60).join(', ')]);

// 4) app.js 重复 function 声明
const fnNames = new Map();
for (const m of js.matchAll(/^\s{0,2}(?:async\s+)?function\s+([A-Za-z_$][\w$]*)\s*\(/gm)) {
  fnNames.set(m[1], (fnNames.get(m[1]) || 0) + 1);
}
const dupFn = [...fnNames].filter(([, c]) => c > 1);
report.push(['重复 function 声明', dupFn.length ? dupFn.map(([k, c]) => `${k}×${c}`).join(', ') : '无']);

// 5) 顶层 const/let 重复声明（同名多次初始化往往是复制粘贴 bug）
const declNames = new Map();
for (const m of js.matchAll(/^(?:const|let)\s+([A-Za-z_$][\w$]*)\s*=/gm)) {
  declNames.set(m[1], (declNames.get(m[1]) || 0) + 1);
}
const dupDecl = [...declNames].filter(([, c]) => c > 1);
report.push(['顶层 const/let 重复', dupDecl.length ? dupDecl.map(([k, c]) => `${k}×${c}`).join(', ') : '无']);

// 6) 关键：给「监控背景透明度」滑块的绑定是否存在
report.push(['含 overlayBgOpacity 的引用', String((js.match(/overlayBgOpacity/g) || []).length)]);
report.push(['含 overlayRenderer 的引用', String((js.match(/overlayRenderer/g) || []).length)]);

// 7) 明显遗留调试残留
const debugLeftovers = (js.match(/console\.(log|debug)\(/g) || []).length;
report.push(['console.log/debug 数量', String(debugLeftovers)]);
const todo = (js.match(/TODO|FIXME|XXX/g) || []).length;
report.push(['TODO/FIXME 数量', String(todo)]);

const lines = report.map(([k, v]) => `${k}: ${v}`);
fs.writeFileSync(path.join(w, '..', '..', '..', 'tools', 'audit-webui-report.txt'), lines.join('\n'), 'utf8');
console.log(lines.join('\n'));
