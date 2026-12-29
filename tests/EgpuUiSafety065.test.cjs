'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.join(__dirname, '..');
const ui = path.join(root, 'src', 'MaxTool.App', 'WebUI');
const {createDriverIntent, frayxelUiSignature, frayxelSelection} = require(path.join(ui, 'egpu-ui-contract-065.js'));
const flush = () => new Promise(resolve => setImmediate(resolve));
function fixture() {
  const calls = [], warnings = [], renders = [];
  const driver = createDriverIntent({send: enabled => new Promise((resolve, reject) => calls.push({enabled,resolve,reject})), warn: x => warnings.push(x), render: x => renders.push(x)});
  const read = (value, rev = 0) => driver.acceptRead(driver.beginRead(), {ok:true,autoPause:value,autoDriverRevision:rev,backgroundCaption:'实际服务仍在运行'});
  return {driver,calls,warnings,renders,read};
}
test('D01 initial unknown cannot send a setting or fake an off state', () => {
  const f = fixture(); assert.equal(f.driver.toggle(), false); assert.equal(f.calls.length, 0);
  assert.equal(f.driver.state().known, false); f.read(true); assert.equal(f.driver.toggle(), true);
  assert.equal(f.calls[0].enabled, false);
});
test('D01 fast inverse clicks are serial and latest user choice is persisted', async () => {
  const f = fixture(); f.read(false,1); f.driver.toggle(); f.driver.toggle();
  assert.equal(f.calls.length,1); assert.equal(f.driver.state().desired,false);
  f.calls[0].resolve({ok:true,autoDriverEnabled:true,autoDriverRevision:2}); await flush();
  assert.equal(f.calls.length,2); assert.equal(f.calls[1].enabled,false);
  f.calls[1].resolve({ok:true,autoDriverEnabled:false,autoDriverRevision:3}); await flush();
  assert.deepEqual(f.driver.state(),{known:true,confirmed:false,desired:false,pending:false,caption:null});
});
test('D01 third click back to first desired state does not enqueue duplicate write', async () => {
  const f=fixture();f.read(false);f.driver.toggle();f.driver.toggle();f.driver.toggle();
  f.calls[0].resolve({ok:true,autoDriverEnabled:true,autoDriverRevision:1});await flush();assert.equal(f.calls.length,1);assert.equal(f.driver.state().confirmed,true);
});
test('D01 old read after a write or closed view cannot overwrite the latest confirmed setting', async () => {
  const f=fixture();f.read(false,1);const old=f.driver.beginRead();f.driver.toggle();
  assert.equal(f.driver.acceptRead(old,{ok:true,autoPause:false,autoDriverRevision:1}),false);
  f.calls[0].resolve({ok:true,autoDriverEnabled:true,autoDriverRevision:2});await flush();
  assert.equal(f.driver.acceptRead(old,{ok:true,autoPause:false,autoDriverRevision:1}),false);
  const previous=f.driver.beginRead();f.driver.invalidateView();assert.equal(f.driver.state().known,false);
  assert.equal(f.driver.acceptRead(previous,{ok:true,autoPause:false,autoDriverRevision:2}),false);
  assert.equal(f.read(true,2),true);assert.equal(f.driver.state().confirmed,true);
});
test('D01 readback revision prevents older persistence receipt from masquerading as current', () => {
  const f=fixture();f.read(true,7);assert.equal(f.driver.acceptRead(f.driver.beginRead(),{ok:true,autoPause:false,autoDriverRevision:6}),false);assert.equal(f.driver.state().desired,true);
});
test('D01 acknowledged save failure reverts to explicitly confirmed retained setting', async () => {
  const f=fixture();f.read(false);f.driver.toggle();f.calls[0].resolve({ok:false,autoDriverEnabled:false,autoDriverRevision:0,message:'保存失败'});await flush();
  assert.equal(f.driver.state().confirmed,false);assert.equal(f.driver.state().desired,false);assert.equal(f.calls.length,1);assert.deepEqual(f.warnings,['保存失败']);
});
test('D01 unknown transport/missing ack does not pretend saved or silently invert', async () => {
  const f=fixture();f.read(true);f.driver.toggle();f.calls[0].reject(new Error('transport'));await flush();
  assert.equal(f.driver.state().known,false);assert.equal(f.driver.toggle(),false);assert.equal(f.calls.length,1);f.read(false);assert.equal(f.driver.state().confirmed,false);
});
test('D01 old service caption is never presented as service completion of setting change', async () => {
  const f=fixture();f.read(false);assert.equal(f.driver.state().caption,'实际服务仍在运行');f.driver.toggle();
  f.calls[0].resolve({ok:true,autoDriverEnabled:true,autoDriverRevision:1});await flush();assert.equal(f.driver.state().caption,null);assert.equal(f.driver.state().confirmed,true);
  f.read(true,1);assert.equal(f.driver.state().caption,'实际服务仍在运行');
});
test('D02 same-length different GPU LUID or labels affect control-render signature', () => {
  const a={available:true,gpuLuid:'abcd',availableGpus:[{luid:'abcd',name:'GPU A',roleLabel:'独显'}]};
  assert.notDeepEqual(frayxelUiSignature(a),frayxelUiSignature({...a,availableGpus:[{luid:'cdef',name:'GPU A',roleLabel:'独显'}]}));
  assert.notDeepEqual(frayxelUiSignature(a),frayxelUiSignature({...a,availableGpus:[]}));
  assert.notDeepEqual(frayxelUiSignature(a),frayxelUiSignature({...a,gpuLuid:'',availableGpus:a.availableGpus}));
  assert.notDeepEqual(frayxelUiSignature(a),frayxelUiSignature({...a,availableGpus:[{...a.availableGpus[0],roleLabel:'核显'}]}));
  assert.deepEqual(frayxelUiSignature(a),frayxelUiSignature({...a,flowMs:1.5,fusionMs:2.5}));
});
test('D02 temporary empty list retains the current selection, no fake auto or duplicate options', () => {
  assert.deepEqual(frayxelSelection({gpuLuid:'ABC1',availableGpus:[]}),{selected:'abc1',options:[],awaiting:true});
  const opts=frayxelSelection({gpuLuid:'ABC1',availableGpus:[{luid:'abc1',name:'A'},{luid:'ABC1',name:'duplicate'},{luid:'',name:'unknown'}]});
  assert.equal(opts.awaiting,false);assert.equal(opts.options.length,1);assert.equal(opts.selected,'abc1');
});
test('D01/D02 actual script registration, disabled initial, both render signatures use new contract', () => {
  const html=fs.readFileSync(path.join(ui,'index.html'),'utf8'), app=fs.readFileSync(path.join(ui,'app.js'),'utf8');
  assert.match(html,/id='egpuAutoDriverToggle' disabled aria-busy='false'/);
  assert.match(html,/egpu-ui-contract-065\.js\?v=20261229v072c/);
  assert.match(app,/frayxelUiSignature\(r_s_q\.frayxelStatus\)/);assert.match(app,/frayxelUiSignature\(r_fx\)/);
  assert.match(app,/r_fxSelection\.awaiting/); assert.doesNotMatch(app,/!r_S\.probe\?\.autoDriverEnabled/);
  assert.match(app,/r_driverIntent\.acceptRead\(ticket, data\)/);assert.match(app,/r_driverIntent\.invalidateView\(\)/);
});
test('D03 actual DXGI model distinguishes physical LUID, VendorId and exact guarded reading', () => {
  const sampler=fs.readFileSync(path.join(root,'src','MaxTool.TaskMgr.Core','Services','HardwarePerfSampler.cs'),'utf8');
  const service=fs.readFileSync(path.join(root,'src','MaxTool.App','MaxTool.App.Native','SystemControlService.cs'),'utf8');
  const bridge=fs.readFileSync(path.join(root,'src','MaxTool.App','MaxTool.App.TaskMgr','MaxToolTaskMgrBridge.cs'),'utf8');
  assert.match(sampler,/dx\.LuidKey != 0 && c\.gpu\.LuidKey == dx\.LuidKey/);assert.match(sampler,/VendorId = dx\.VendorId/);assert.match(sampler,/VendorId = g\.VendorId/);
  assert.match(service,/ReadSensors\(identifyAdapters: true\)/);assert.match(service,/DgpuTelemetryContract\.Select/);assert.match(bridge,/ReadTaskMgrDgpuTelemetry\(gpu\.LuidKey, gpu\.NvidiaPhysicalLuids\)/);assert.match(service,/DgpuTelemetryContract\.MatchesTopology/);
  assert.match(bridge,/gpu\.VendorId != 0x10DE/);assert.doesNotMatch(bridge,/gpu\.PowerWatts = Math\.Round\(sys\.DgpuPowerWatts/);
});

 test('D01 missing or mismatching revision/setting acknowledgement is unconfirmed', async () => {
  const f=fixture();f.read(false,3);f.driver.toggle();f.calls[0].resolve({ok:true,autoDriverEnabled:true});await flush();
  assert.equal(f.driver.state().known,false);assert.equal(f.driver.toggle(),false);
  f.read(true,4);assert.equal(f.driver.acceptRead(f.driver.beginRead(),{ok:true,autoDriverEnabled:true,autoPause:false,autoDriverRevision:4}),true);
  assert.equal(f.driver.state().known,false);
 });
 test('D03 task manager clock display uses nullness, not truthiness; all cache entry points updated', () => {
  const js=fs.readFileSync(path.join(ui,'taskmgr','taskmgr.js'),'utf8'),html=fs.readFileSync(path.join(ui,'taskmgr','index.html'),'utf8');
  const line=js.split(/\r?\n/).find(x=>x.includes('const clkTxt ='));
  const evaluate=new Function('g',line+'; return clkTxt;');
  assert.equal(evaluate({coreClockMhz:0,memClockMhz:null}),'0 / -- MHz');
  assert.equal(evaluate({coreClockMhz:null,memClockMhz:null}),'--');
  assert.equal(evaluate({coreClockMhz:null,memClockMhz:0}),'-- / 0 MHz');
  assert.match(html,/taskmgr.js\?v=20261229v072c/);
 });