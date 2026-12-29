'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const bridgePath = path.join(__dirname, '..', 'src', 'MaxTool.App', 'MaxTool.App.Bridge', 'WebUiBridge.cs');
const bridge = fs.readFileSync(bridgePath, 'utf8');

function sliceMethod(source, signature) {
  const start = source.indexOf(signature);
  assert.ok(start >= 0, `未找到方法: ${signature}`);
  const next = source.indexOf('\n\tprivate ', start + signature.length);
  const nextPub = source.indexOf('\n\tpublic ', start + signature.length);
  const endCandidates = [next, nextPub].filter((i) => i > start);
  const end = endCandidates.length ? Math.min(...endCandidates) : source.length;
  return source.slice(start, end);
}

const copyApi = sliceMethod(bridge, 'private object CopyApiLocked(JsonElement payload)');
assert.ok(
  copyApi.includes('using var api = new LocalAiApiService('),
  'CopyApiLocked 临时 LocalAiApiService 必须使用 using 及时释放'
);
assert.ok(
  copyApi.includes('enabled: false'),
  'CopyApiLocked 必须以 enabled: false 渲染配置，禁止意外启动监听服务'
);
assert.ok(
  !copyApi.includes('EnsureLocalAiApiInitialized()'),
  'CopyApiLocked 不应直接调用共享 _localAiApi 实例，避免改变运行态权限或监听状态'
);

const exportSkill = sliceMethod(bridge, 'private object ExportAiSkill(JsonElement payload)');

// 1. 导出 AI Skill 必须使用最新 _configState 端口与权限，且不得调用 EnsureLocalAiApiInitialized() 误改运行态或启动服务
assert.ok(
  exportSkill.includes('using var previewApi = new LocalAiApiService('),
  'ExportAiSkill 临时 LocalAiApiService 必须使用 using 及时释放'
);
assert.ok(
  exportSkill.includes('_configState.AiApiPermissionLevel') && exportSkill.includes('_configState.AiApiPort'),
  'ExportAiSkill 必须读取最新 _configState.AiApiPermissionLevel 与 _configState.AiApiPort'
);
assert.ok(
  exportSkill.includes('enabled: false'),
  'ExportAiSkill 必须以 enabled: false 渲染配置，禁止意外启动监听服务'
);
assert.ok(
  exportSkill.includes('token: string.Empty'),
  'ExportAiSkill 必须传空密钥，确保导出 SKILL.md 不携带访问密钥'
);
assert.ok(
  !exportSkill.includes('EnsureLocalAiApiInitialized()'),
  'ExportAiSkill 不应直接调用共享 _localAiApi 实例，避免改变运行态权限或监听状态'
);
assert.ok(
  exportSkill.includes('BuildAiSkillMarkdown()'),
  'ExportAiSkill 必须调用 BuildAiSkillMarkdown()'
);

// 2. 任务管理器信号入口异步异常兜底与状态复位
const signalMethod = sliceMethod(bridge, 'public async void OpenOrFocusTaskManagerFromSignal()');
assert.ok(
  signalMethod.includes('try') && signalMethod.includes('catch (Exception ex)') && signalMethod.includes('LogDiag("[task-signal]'),
  'OpenOrFocusTaskManagerFromSignal 必须有 try/catch 并记录诊断日志'
);

const openMethod = sliceMethod(bridge, 'private async Task<object> OpenOrFocusTaskManagerAsync(');
assert.ok(
  openMethod.includes('finally') && openMethod.includes('Volatile.Write(ref _taskMgrOpening, 0);'),
  'OpenOrFocusTaskManagerAsync 必须在 finally 中复位 _taskMgrOpening'
);

console.log('bridge-config.test.cjs passed (7/7 assertions)');

const copyPreview = sliceMethod(bridge, "private object CopyApiLocked");
assert.ok(copyPreview.includes("enabled: false") && copyPreview.includes("token: _configState.AiApiToken") && !copyPreview.includes("EnsureLocalAiApiInitialized"));
