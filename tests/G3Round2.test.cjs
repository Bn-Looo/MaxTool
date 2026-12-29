// No browser service, raw input, registry, process action or real system setting is touched.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const app=path.join(__dirname,'../src/MaxTool.App');
const read = name => fs.readFileSync(path.join(app,name),'utf8');
const js=read('WebUI/taskmgr/taskmgr.js');
const bridge=read('MaxTool.App.Bridge/WebUiBridge.cs');
const hub=read('MaxTool.App.Native/InputHubService.cs');
test('ASUS: unknown supply never implies AC at startup or a GPU mode decision', () => {
  assert.match(bridge, /if \(ReadReliableAc\(\) == true && \(_configState\.AsusGpuTgpOffsetWatts/);
  const gpu = slice(bridge, 'private Task<object> SetAsusGpuModeAsync', 'AsusGpuApplyResult res = _asusControl.ApplyGpuMode');
  const guard = gpu.indexOf('norm == "optimized" && !linePower.HasValue');
  const stop = gpu.indexOf('TryStopRunningGpuProcesses');
  assert.ok(guard >= 0 && stop > guard);
  assert.ok(gpu.indexOf('norm == "optimized" && ReadReliableAc() != linePower') > stop);
});
test('IT02: disabling isolation queues cleanup even before a receipt exists', () => {
  const save = slice(bridge, 'SyncGlobalVirtualGamepadFromSettings();', 'startupProof = ApplyWindowsStartup');
  assert.match(save, /if \(!_configState\.MuteGameGamepadInOverlay\)\s*\{\s*ReleaseGamepadImeMuteIfIdle\(\);\s*(?:\/\/[^\n]*\s*)?_overlayRelease\.Close\(ReleaseOwnedOverlayInput\);\s*\}\s*StartupProof/);
  assert.match(bridge, /_overlayRelease\.Request\(current =>\s*\{\s*try\s*\{\s*if \(!_configState\.MuteGameGamepadInOverlay\) return;/);
});
function slice(s,b,e) {
  const i=s.indexOf(b),j=s.indexOf(e,i+b.length); assert.ok(i>=0&&j>i,b+'..'+e);return s.slice(i,j);
}
function dom(){
  let focusIn,active;const registry=new Map(),peers=[];
  function el(id,parent){
    const e={id,parentElement:parent,tagName:'DIV',isConnected:true,inert:false,children:[],tabIndex:0,attrs:{},open:false,
      getClientRects(){return [1]},querySelectorAll(){return this.children},focus(){active=this;if(focusIn)focusIn({target:this})},
      closest(sel){return sel==='[inert]'&&(this.inert||this.parentElement?.inert)?this:null},
      contains(target){return this===target||this.children.includes(target)},setAttribute(a,v){this.attrs[a]=v},removeAttribute(a){delete this.attrs[a]}};
    e.classList={add(){e.open=true},remove(){e.open=false}};registry.set(id,e);if(parent)parent.children.push(e);return e;
  }
  const body=el('body'),main=el('main',body),opener=el('opener',main),other=el('hidden-background',body);other.inert=true;
  for(const id of ['runModal','affinityModal','selectColsModal']){const b=el(id,body);el(id==='runModal'?'runInput':id+'first',b);el(id+'last',b);}
  const api={$:k=>registry.get(k),document:{get activeElement(){return active},addEventListener(name,fn){if(name==='focusin')focusIn=fn}}};
  vm.runInNewContext(slice(js,'  let activeDialog = null;', '  // End scoped modal interaction.'),api);
  const key=(k,extra={})=>{const e={key:k,preventDefault(){this.prevented=true},...extra};return {handled:api.handleScopedModalKey(e),prevented:!!e.prevented}};
  return {api,main,opener,other,key,by:id=>registry.get(id)};
}
for(const id of ['runModal','affinityModal','selectColsModal']){
  test('G3Round2 UI-01 modal keyboard/held focus: '+id,()=>{
    const {api,main,opener,other,key,by}=dom();opener.focus();api.openScopedModal(id);
    const box=by(id),first=box.children[0],last=box.children[1];
    assert.equal(api.document.activeElement,first);assert.equal(main.inert,true);assert.equal(box.attrs['aria-modal'],'true');
    for(const k of ['Delete','ArrowDown','ArrowUp','F5']) assert.equal(key(k).handled,true);
    assert.deepEqual(key('f',{ctrlKey:true}),{handled:true,prevented:true});
    last.focus();assert.equal(key('Tab').prevented,true);assert.equal(api.document.activeElement,first);
    key('Tab',{shiftKey:true});assert.equal(api.document.activeElement,last);
    opener.focus();assert.equal(api.document.activeElement,first);
    key('Escape');assert.equal(api.document.activeElement,opener);assert.equal(main.inert,false);assert.equal(other.inert,true);
    assert.equal(key('Delete').handled,false);
  });
}
test('G3Round2 UI-01 production listener refuses background dispatch before all global actions',()=>{
  const cb=slice(js,"window.addEventListener('keydown', (e) => {","window.addEventListener('keyup'");
  assert.ok(cb.indexOf('if (handleScopedModalKey(e)) return;')>=0);
  for(const k of ["state.ctrlHeld","$('globalSearch').focus()","post({ action: 'killTree'"])assert.ok(cb.indexOf(k)>cb.indexOf('handleScopedModalKey'));
  assert.doesNotMatch(js,/\$\('(runModal|affinityModal|selectColsModal)'\)\.classList\.(add|remove)\('open'\)/);
});
test('G3Round2 ST04 suspend intent cannot create or clear display evidence',()=>{
  const pre=slice(bridge,'public void NotifySystemPowerSuspend(', 'public void NotifySystemPowerResume(');
  assert.doesNotMatch(pre,/_displayOffSinceUtc\s*=/);
  assert.match(bridge,/_sleepRequestOwnership\.ObserveDisplay\(displayOn, DateTime\.UtcNow\)/);
  assert.match(bridge,/_sleepRequestOwnership\.Reject\(manualTicket,/);
});
test('G3Round2 I01/IT04/I02 production boundaries connect to live code',()=>{
  const mapped=slice(hub,'private bool HandleConnectedGamepad(', 'private bool TrySampleBackButtonRecording');
  assert.ok(mapped.indexOf('_gamepadModuleDisabled || _restoreNavigationOnNeutral')<mapped.indexOf('ProcessGamepadKeymapTick('));
  assert.match(bridge,/HotkeyWindowReady \+= RegisterPendingTouchRecovery/);
  const joy=read('MaxTool.App.Native/JoyConMergeService.cs');
  assert.match(joy,/_virtualOutputReady = _gamepad\.Submit/);assert.match(joy,/Round2InputPolicy\.CanOwnPairCloak/);
  assert.match(joy,/if \(!_virtualOutputReady\) ReleaseHidHideIfNeeded\(\)/);
});
test('G3Round2 IX01 unsuccessful handoff cannot be reported as a visible window',()=>{
  const application=read('MaxTool.App/App.cs'),signal=slice(application,'internal static bool TrySignalExistingInstanceToShowTaskMgr(', 'private static void SignalExistingInstanceToShowMainConsole');
  const gate=(signal.match(/return (tmEvent\.Set\(\) && visible\.WaitOne\(\d+\));/)||[])[1];assert.ok(gate);
  for(const sent of [false,true])for(const displayed of [false,true]) {
    let waits=0; const ok=vm.runInNewContext(gate,{tmEvent:{Set:()=>sent},visible:{WaitOne:()=>{waits++;return displayed}}});
    assert.equal(ok,sent&&displayed);assert.equal(waits,sent?1:0);
  }
});
