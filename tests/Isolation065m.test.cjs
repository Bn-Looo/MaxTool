const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const read=f=>fs.readFileSync(path.join(__dirname,'../src/MaxTool.App',f),'utf8').replaceAll('\r\n','\n');
const js=read('WebUI/app.js'),b=read('MaxTool.App.Bridge/WebUiBridge.cs'),h=read('MaxTool.App.Native/AsusHotkeyHidService.cs');
function extract(a,z){const i=js.indexOf(a),j=js.indexOf(z,i+1);assert(i>=0&&j>i);return js.slice(i,j)}
test('Fn 状态区分连接中、接口异常、控制权、原厂服务、强制接管',()=>{
 const label=vm.runInNewContext(extract('function r_asusListenLabel','function r_navigateConsoleLocation')+';r_asusListenLabel');
 let c={hotkeysEnabled:true,asusOptimizationRunning:true,listenerState:'missing'};
 assert.match(label(c),/未找到/); c.listenerState='connected';assert.match(label(c),/常规 Fn/);
 c.armouryOptimizationRunning=true;assert.match(label(c),/让路/);c.forceTakeover=true;assert.match(label(c),/强制/);
 c.hotkeysEnabled=false;assert.equal(label(c),'已关闭');
 assert.match(h,/ReadAsync\(buf.AsMemory\(\), session.Token\)/);
 assert.ok(b.indexOf('Task.Run(_asusHotkeys.StartIfAsus)')<b.indexOf('_asusControl.EnsureProbed();'));
 assert.ok(b.includes('_asusHotkeys.Reconnect();'));
});
test('连续写入排队，首笔异常不会吞掉最后一次操作',async()=>{
 const enqueue=vm.runInNewContext(extract('const r_pendingWrites','function r_rpc(')+';r_serialWrite');
 const trace=[];
 const first=enqueue('cmd',async()=>{trace.push(1);await new Promise(r=>setTimeout(r,15));trace.push(2);throw Error('no')});
 const last=enqueue('cmd',async()=>trace.push(3));
 await Promise.allSettled([first,last]);assert.deepEqual(trace,[1,2,3]);
});
test('任务管理分页可找到最后一条，搜索后复位',()=>{
 const txt=read('WebUI/taskmgr/taskmgr.js');
 let bar={children:[{},{},{}],firstChild:{},lastChild:{},style:{}},key='';
 const page=vm.runInNewContext(txt.slice(txt.indexOf('function pageRows'),txt.indexOf('function renderProcesses()'))+';pageRows',{$:id=>id==='globalSearch'?{value:key}:bar});
 let list=Array.from({length:1000},(_,i)=>i), rows=page({id:'x'},list,()=>{});
 assert.equal(rows.length,90);bar.page=11;assert.equal(page({id:'x'},list,()=>{}).at(-1),999);
 key='q';assert.equal(page({id:'x'},list,()=>{})[0],0);
 assert.ok(b.includes('await taskDispatcher.InvokeAsync')&&b.includes('ProbeUi(_uiThread')&&b.includes('ReadSnapshotOffUiAsync'));
});
test('快捷键冲突名称全部可读',()=>{
 const f=vm.runInNewContext(extract('const r_HOTKEY_ACTION_LABELS','function r_renderHotkeyStatusBanner')+';r_hotkeyActionLabel');
 for(const k of ['monitor','screenshot','wheel','touchIme','gamepadIme','taskMgr'])assert.match(f(k),/[一-龥]/);
});
test('校色仅写用户范围，匹配主屏并读回；输入法断线清空',()=>{
 const icc=read('MaxTool.App.Native/DisplayColorProfileService.cs');
 assert.ok(icc.includes('CurrentUser = 1')&&icc.includes('None = 4')&&!icc.includes('paths[0]'));
 assert.ok(!icc.includes('WcsSetDefaultColorProfile(WcsProfileManagementScope.SystemWide')&&icc.includes('ReadUserProfile(target), cleanName'));
 assert.match(read('MaxTool.App.Native/InputHubService.cs'),/DualImeDisconnected\?\.Invoke/);
 assert.ok(read('WebUI/ime/maxtool-gamepad-ime.html').includes('performance.now() - lastPadFrame > 350'));
});
test('状态快照不携带真实密钥，复制接口说明不含令牌',()=>{
 assert.doesNotMatch(b,/settings = _configState[,\r\n]/);
 const api=read('MaxTool.App.Services/LocalAiApiService.cs');
 assert.doesNotMatch(api.slice(api.indexOf('public string BuildApiGuideText'),api.indexOf('public void Configure')),/\{_token\}/);
});
