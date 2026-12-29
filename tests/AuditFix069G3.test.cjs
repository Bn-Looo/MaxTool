const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const project = path.resolve(__dirname,'..','src');
const read = f => fs.readFileSync(path.join(project,f),'utf8');
const eng = read('MaxTool.TaskMgr.Core/Services/TaskMgrEngine.cs');
const form = read('MaxTool.App/MaxTool.App.TaskMgr/TaskMgrWindowForm.cs');
const ui = read('MaxTool.App/WebUI/taskmgr/taskmgr.js');
const joy = read('MaxTool.App/MaxTool.App.Native/JoyConMergeService.cs');
const hub = read('MaxTool.App/MaxTool.App.Native/InputHubService.cs');
const peri = read('MaxTool.App/MaxTool.App.Native/PeripheralBatteryService.cs');
const app = read('MaxTool.App/WebUI/app.js');
const program = read('MaxTool.App/MaxTool.App/Program.cs');
function section(source,a,b) {
 const start=source.indexOf(a),end=source.indexOf(b,start+a.length);
 assert.ok(start>=0&&end>start, a);
 return source.slice(start,end);
}
test('E01 current PID guarded in execution and freeze buttons',()=>{
 const action=section(eng,'public ActionResultDto SetFrozen','public ActionResultDto ');
 assert.match(action,/pid == Environment\.ProcessId/);
 assert.ok(action.indexOf('pid == Environment.ProcessId')<action.indexOf('SuspendOrResume'));
 assert.match(form,/expectedBirth <= 0/);
 assert.match(ui,/p && !p\.protected && !p\.antiCheat[^\n]*setFreeze/);
});
test('E02 exact process identity and owned single suspension',()=>{
 const action=section(eng,'public ActionResultDto SetFrozen','public ActionResultDto ');
 assert.match(action,/expectedBirth != raw\.CreateTime/);
 assert.match(action,/freeze == owned/);
 assert.match(action,/SuspendOrResume\(pid, freeze, raw\.CreateTime\)/);
});
test('E04 invalid current GPU and disk values have explicit validity and no GPU0 fallback',()=>{
 const gpu=section(eng,'private static int ResolveGpuIndexByLuid','private void RecordHistory');
 assert.match(gpu,/return -1;/);
 assert.match(ui,/p\.gpuSampleValid === false \? '—'/);
 assert.match(ui,/hw\.diskSampleValid === false \? '—'/);
});
test('E05 metadata keyed by process identity, failure does not permanently cache default',()=>{
 assert.match(eng,/ProcessIdentityKey\(r\.Pid, r\.CreateTime\)/);
 assert.match(eng,/if \(!string\.IsNullOrEmpty\(path\) && r\.CreateTime > 0\) _metaCache\[identity\]/);
 assert.match(eng,/_metaCache\.Keys\.Where\(k => !liveIdentity/);
});
test('E06 native trim failure is not a successful operation',()=>{
 const native=read('MaxTool.TaskMgr.Core/Native/Win32Native.cs');
 assert.match(native,/if \(!EmptyWorkingSet\(h\)\) return \(false,/);
 assert.match(eng,/if \(!ok\) return new ActionResultDto \{ Ok = false, Message = err \};/);
});
test('E07 pairing swaps generation and reopens only after clearing prior handles',()=>{
 const pair=section(joy,'public (bool Ok, string Message) Pair','private static bool SameActivePair');
 assert.match(pair,/ResetPairLocked\(\)/);
 const reset=section(joy,'private void ResetPairLocked','private void SubmitNeutralReport');
 assert.match(reset,/_inputEpoch\+\+/);
 assert.match(reset,/CloseHandlesLocked/);
 assert.match(joy,/if \(inputEpoch != _inputEpoch\) continue;/);
});
test('E09 setting writes atomic and failed save restores prior state',()=>{
 assert.match(eng,/File\.Move\(temporary, _settingsFile, overwrite: true\)/);
 assert.match(eng,/_settings = previous;\s*return new ActionResultDto \{ Ok = false/);
 assert.match(form,/if \(!result\.Ok\)[^\n]*SendToast\(result.Message\)/);
});
test('E10 input consumers release synthetic held keys before early return',()=>{
 const guardedWheel='if (!_gamepadModuleDisabled && PollGlobalWheel(gamepad, num))';
 const ime=section(hub,'if (DualImeGamepadConsumer != null && DualImeGamepadConsumer(gamepad))',guardedWheel);
 const wheel=section(hub,guardedWheel,'EvaluateExtendedCombos');
 for (const block of [ime,wheel]) {
  assert.ok(block.indexOf('ReleaseAllKeymapInputs()')>=0);
  assert.ok(block.indexOf('ReleaseAllKeymapInputs()')<block.indexOf('return '));
  assert.match(block,/ReleaseHeldMouseButtons/);
  assert.ok(block.indexOf("ReleaseHeldMouseButtons()")<block.indexOf("return "), "release mouse too before the consumer returns");
 }
});
test('E11 held JoyCon buttons are fenced through release',()=>{
 assert.match(joy,/FilterHeldButtons\(ref _blockedUntilRelease, joyConButtons\)/);
 assert.match(joy,/held &= buttons;\s*return buttons & ~held;/);
 assert.match(joy,/_blockedUntilRelease = \(JoyConButtons\)uint\.MaxValue/);
});
test('E12 no cross-source name-only hiding, E13 reject earlier generation, E14 show estimates',()=>{
 assert.match(peri,/ShouldSkipXInputSlot[^\{]*\{[^\}]*return false;/);
 assert.match(peri,/PossiblyDuplicate = possibleDuplicate/);
 assert.match(peri,/request >= _publishedSequence/);
 assert.match(app,/generation >= r_peripheralGeneration/);
 assert.match(app,/isEstimated \? \(en \? "Est\. " : "约"\)/);
});
test('F01 timeouts continue waiting for later standalone task-manager calls',()=>{
 assert.match(program,/while \(!stopping\(\)\)[\s\S]{0,100}if \(!waitForSignal\(\)\) continue;/);
 assert.match(program,/RunTaskMgrWakeLoop\(\(\) => form\.IsDisposed, \(\) => gateRef\.WaitOne\(300\)/);
 assert.match(program,/\breturn wake\.Set\(\) \? 0 : 1;/);
 assert.match(program,/_ = form\.Handle;/);
});
test('A10 task-manager replacement checks precise ownership and restores recorded prior value',()=>{
 const policy=read('MaxTool.TaskMgr.Core/Services/TaskMgrReplacementPolicy.cs');
 assert.match(policy,/RegistryValueKind\.String && string\.Equals\(live\.Text\.Trim\(\), command/);
 assert.match(policy,/if \(!Owns\(original, command\)\) return \(true,/);
 assert.match(policy,/store\.WriteDebugger\(previous\)/);
 assert.match(policy,/store\.ReadDebugger\(\) != previous/);
});

test('E13 stale generation invalidation occurs before scheduling; B05 visible host required',()=>{
 const start=peri.indexOf('GetSnapshotAndTriggerBackgroundRefresh(out long generation');const end=peri.indexOf('public List<PeripheralBatteryItem> RefreshNow()',start); const method=peri.slice(start,end);
 assert.ok(method.indexOf('_publishedSequence = Interlocked.Increment')>=0 && method.indexOf('_publishedSequence = Interlocked.Increment')<method.indexOf('TriggerBackgroundRefresh();'));
 assert.match(app,/if \(!r_mayPaintTelemetry\(\) \|\| r_periPulseBusy \|\| performance\.now\(\) - r_periPulseLast < 25000\)/);
});
