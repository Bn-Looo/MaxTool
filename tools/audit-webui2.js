// WebUI 静态体检 v2：找出「只被 getElementById 引用一次、且从未在任何地方生成」的悬空 id
const fs = require('fs');
const path = require('path');

const w = process.argv[2] || 'C:/DSH工作区/掌机中控/src/MaxTool.App/WebUI';
const html = fs.readFileSync(path.join(w, 'index.html'), 'utf8');
const js = fs.readFileSync(path.join(w, 'app.js'), 'utf8');
const all = html + '\n' + js;

const refs = new Map();
for (const m of js.matchAll(/getElementById\(\s*['"`]([^'"`$]+)['"`]\s*\)/g)) refs.set(m[1], (refs.get(m[1]) || 0) + 1);
for (const m of js.matchAll(/querySelector(?:All)?\(\s*['"`]#([\w-]+)['"`]\s*\)/g)) refs.set(m[1], (refs.get(m[1]) || 0) + 1);

function quotedCount(id) {
  let n = 0;
  for (const re of [new RegExp('["\'`]' + id + '["\'`]', 'g'), new RegExp('id=["\']' + id + '["\']', 'g')]) {
    n += (all.match(re) || []).length;
  }
  return n;
}

const suspicious = [];
for (const [id, refCount] of refs) {
  if (html.includes(`id="${id}"`) || html.includes(`id='${id}'`)) continue;
  const total = quotedCount(id);
  if (total <= refCount) suspicious.push(`${id}(ref ${refCount}, 总出现 ${total})`);
}

// 顺带：检查 overlay 设置区的关键绑定是否存在
const overlayRefs = {
  overlayBgOpacity: (js.match(/overlayBgOpacity/g) || []).length,
  overlayOpacity: (js.match(/overlayOpacity/g) || []).length,
  overlayTextScale: (js.match(/overlayTextScale/g) || []).length,
  overlayTextColor: (js.match(/overlayTextColor/g) || []).length,
  overlayRenderer: (js.match(/overlayRenderer/g) || []).length,
  overlayCustomItemIds: (js.match(/overlayCustomItemIds/g) || []).length,
};

const out = [];
out.push('=== 可能悬空的 id（只被引用、从未生成）===');
out.push(suspicious.length ? suspicious.join('\n') : '无');
out.push('');
out.push('=== overlay 关键字段引用次数 ===');
for (const [k, v] of Object.entries(overlayRefs)) out.push(`${k}: ${v}`);
fs.writeFileSync(path.join(w, '..', '..', '..', 'tools', 'audit-webui-report2.txt'), out.join('\n'), 'utf8');
console.log(out.join('\n'));
