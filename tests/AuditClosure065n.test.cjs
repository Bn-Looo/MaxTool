const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const read = (f) => fs.readFileSync(path.join(__dirname, '../src/MaxTool.App', f), 'utf8').replaceAll('\r\n', '\n');

test('MT65-003: 校色弹窗绑定原显示器 targetId，换屏拦截并刷新', () => {
  const cs = read('MaxTool.App.Native/DisplayColorProfileService.cs');
  const bridge = read('MaxTool.App.Bridge/WebUiBridge.cs');
  const js = read('WebUI/app.js');
  assert.ok(cs.includes('FormatTargetId') && cs.includes('IsTargetIdentityMatched'));
  assert.ok(cs.includes('主显示器已变化，已取消本次校色修改'));
  assert.ok(bridge.includes('expectedTargetId') && bridge.includes('targetChanged'));
  assert.ok(js.includes('r_boundTargetId') && js.includes('expectedTargetId: r_boundTargetId'));
  assert.ok(js.includes('r_res?.targetChanged'));
});

test('MT65-009: AI 接口区分已生效与已落盘状态，失败时前端显示未落盘提醒', () => {
  const api = read('MaxTool.App.Services/LocalAiApiService.cs');
  const bridge = read('MaxTool.App.Bridge/WebUiBridge.cs');
  const js = read('WebUI/app.js');
  assert.ok(api.includes('ExecuteSaveTransition') && api.includes('persisted,'));
  assert.ok(bridge.includes('_aiApiPersistDirty') && bridge.includes('GetAiApiStatusPayload'));
  assert.ok(js.includes('未落盘（重启可能还原）') && js.includes('r_state.snapshot.aiApi = r_st'));
});

test('MT65-020: 任务管理器先校验快照结构，坏包不误清过期提示', () => {
  const tm = read('WebUI/taskmgr/taskmgr.js');
  const fnStart = tm.indexOf('function isValidSnapshotPayload(');
  const fnEnd = tm.indexOf('function staleNotice(', fnStart);
  assert.ok(fnStart >= 0 && fnEnd > fnStart);
  const isValid = vm.runInNewContext(tm.slice(fnStart, fnEnd) + ';isValidSnapshotPayload');
  assert.equal(isValid(null), false);
  assert.equal(isValid({}), false);
  assert.equal(isValid({ hardware: { cpuTotalPercent: 'bad', memoryTotalGb: 32 }, processes: [] }), false);
  assert.equal(isValid({ hardware: { cpuTotalPercent: 12.5, memoryTotalGb: 32 }, processes: 'oops', spikes: [] }), false);
  assert.equal(isValid({ hardware: { cpuTotalPercent: 12.5, memoryTotalGb: 32 }, processes: [] }), false);
  assert.equal(isValid({ hardware: { cpuTotalPercent: 12.5, memoryTotalGb: 32 }, processes: [], spikes: [] }), true);
  assert.ok(tm.indexOf('if (!isValidSnapshotPayload(msg.payload))') < tm.indexOf('received = performance.now(); staleNotice(false);'));
});

test('MT65-019: 任务管理器启用事件委托与行复用增量更新', () => {
  const tm = read('WebUI/taskmgr/taskmgr.js');
  assert.ok(tm.includes('ensureProcTbodyDelegation'));
  assert.ok(tm.includes('ensureDetailTbodyDelegation'));
  assert.ok(tm.includes('syncTableRows(tbody, rowItems, visCols.length + 1)'));
  assert.ok(tm.includes('syncTableRows(tbody, detailItems, visCols.length + 1)'));
  assert.ok(!tm.includes("tbody.querySelectorAll('tr[data-pid]')"));
});

test('缓存戳统一升级为 20261229v072c', () => {
  assert.ok(read('WebUI/index.html').includes('?v=20261229v072c'));
  assert.ok(read('WebUI/taskmgr/index.html').includes('?v=20261229v072c'));
  assert.ok(!read('WebUI/index.html').includes('?v=20261226v065m'));
  assert.ok(!read('WebUI/taskmgr/index.html').includes('?v=20261226v065m'));
});

test('组件更新完成或失败后必清进度条（前后端双保险）', () => {
  const bridge = read('MaxTool.App.Bridge/WebUiBridge.cs');
  const js = read('WebUI/app.js');
  const doneMatches = bridge.match(/done\s*=\s*true/g) || [];
  assert.ok(doneMatches.length >= 2, 'UpdateAllComponentsAsync and InstallComponentAsync must broadcast done=true in finally');
  assert.ok(js.includes('if (r_data.done || !Number.isFinite(r_pct) || r_pct <= 0 || r_pct >= 100)'));
  assert.ok(js.includes('delete r_state.progressBySlot[r_data.slot]'));
  assert.ok(js.includes('r_state.progressBySlot = {};'));
  assert.ok(js.includes('delete r_state.progressBySlot[r_slot_11];'));
});
