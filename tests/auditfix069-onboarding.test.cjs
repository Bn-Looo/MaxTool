const assert = require("node:assert/strict");
const test = require("node:test");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const ui = path.join(__dirname, "../src/MaxTool.App/WebUI");
const context = vm.createContext({});
for (const n of ["onboarding-wizard.js", "u53-home-layout.js"]) vm.runInContext(fs.readFileSync(path.join(ui,n),"utf8"),context);
const guide = context.MaxToolOnboarding, layout = context.MaxToolHomeLayout;
const mods = ["gamepad","egpu","overlay","apps"].map(id => ({id,title:id}));
function state() { return {...guide.detectDefaults({},mods),origTheme:"aurora",origStyle:"default",origAutoStart:false,uiTheme:"frost",uiStyle:"capsule",autoStartMinimized:true,enabledModules:new Set(["gamepad","egpu","overlay"])}; }
// Cross-realm Set used by renderDialog must be created in the same realm.
function frozenFixture(fail) {
  const calls = [];
  let settings = {uiTheme:"aurora",uiStyle:"default",launchAtWindowsStartup:false,disabledModules:[],onboardingCompleted:false};
  let startup = {verified:true}, persisted=false;
  let currentFail = fail;
  const deps = {
    rpc:async (m,p) => {
      calls.push(m);
      if (m === "saveSettings") {
        settings = {...settings,launchAtWindowsStartup:p.launchAtWindowsStartup};
        startup = {verified:currentFail !== m};
        assert.equal(p.retryStartupRegistration,true);
        return {ok:startup.verified,preferenceSaved:true,settings,startup};
      }
      if (currentFail===m) return {ok:false,settings};
      if(m==="setDisabledModules"){settings={...settings,disabledModules:p.disabledModules};return {ok:true,settings};}
      if(m==="setUiTheme")return {ok:true,theme:p.theme};
      if(m==="setUiStyle")return {ok:true,style:p.style};
      if(m==="completeOnboarding"){settings={...settings,onboardingCompleted:p.completed,onboardingDeviceType:p.deviceType};return {ok:true,settings};}
      throw Error("unexpected RPC");
    },
    getSettings:()=>settings,getStartupProof:()=>startup,acceptSettings:s=>{settings=s},
    acceptPreference:(k,v)=>{settings={...settings,[k]:v}},acceptStartup:p=>{startup=p},
    prepareLayout:async()=>{},
    layoutMatches:()=>persisted,commitLayout:()=>{calls.push("commitLayout");return persisted=currentFail!=="commitLayout"},
    saveLayoutBackup:async()=>{calls.push("saveLayoutBackup");return currentFail!=="saveLayoutBackup"}
  };
  return {calls,deps,getSettings:()=>settings,allow:()=>{currentFail=null}};
}

test("D01 real snapshot fields, no internal NVIDIA inference, handheld preserves inputs", () => {
  assert.equal(guide.detectDefaults({connectedControllers:2,egpuReadiness:{connection:"attached",driverReady:true,identityVerified:true},hardwareProfile:{displayModel:"Notebook"}},mods).useGamepad,true);
  const dock=guide.detectDefaults({egpuReadiness:{connection:"attached",driverReady:false}},mods);assert.equal(dock.useEgpu,true);
  const wrong=guide.detectDefaults({connectedControllers:0,egpuReadiness:{connection:"detached"},nvidiaGpu:{present:true},systemControl:{hasNvidiaGpu:true,nvidiaGpuTempC:60}},mods);assert.equal(wrong.useEgpu,false);assert.equal(wrong.useGamepad,false);
  const handheld=guide.detectDefaults({hardwareProfile:{displayModel:"GPD WIN MAX"},connectedControllers:0},mods);assert.equal(handheld.useGamepad,true);
});
for (const fail of ["setDisabledModules","setUiTheme","setUiStyle","saveSettings","commitLayout","saveLayoutBackup","completeOnboarding"]) {
  test("D02/D03 failed "+fail+" cannot complete; retry continues from confirmed stages",async()=>{
    const f=frozenFixture(fail),st=state(),prefs={layout:"deep"};
    await assert.rejects(guide.applySetup(st,mods,prefs,f.deps));
    assert.equal(f.getSettings().onboardingCompleted,false);
    if(fail!=="completeOnboarding")assert.equal(f.calls.includes("completeOnboarding"),false);
    const prior=f.calls.slice(),key=f.calls.indexOf(fail);
    f.allow();
    await guide.applySetup(st,mods,prefs,f.deps);
    assert.equal(f.getSettings().onboardingCompleted,true);
    for(const m of ["setDisabledModules","setUiTheme","setUiStyle","saveSettings","commitLayout"]){
      if(prior.indexOf(m)>=0&&prior.indexOf(m)<key) assert.equal(f.calls.filter(x=>x===m).length,1,m);
    }
    if(fail==="saveSettings")assert.equal(f.calls.filter(m=>m==="saveSettings").length,2);
    if(fail==="saveLayoutBackup")assert.equal(f.calls.filter(m=>m==="commitLayout").length,1);
  });
}
test("D03 strict layout commit detects storage write rejection, dropped write and failed removal, restores prior values",()=>{
  const original = new Map([["maxTool.homePresentation.v2",'{"v":2,"layout":"standard"}'],["maxTool.homeFreeCanvas.v1","old-canvas"]]);
  for(const failure of ["throw","drop","remove"]){
    const values=new Map(original),storage={getItem:k=>values.has(k)?values.get(k):null,setItem(k,v){if(failure==="throw")throw Error("quota");if(failure!=="drop")values.set(k,v)},removeItem(k){if(failure==="remove")throw Error("blocked");values.delete(k)}};
    const prefs=layout.buildDevicePresetPrefs("desktop",{});
    prefs.layout="deep";
    assert.equal(layout.commit(()=>storage,prefs,"bento",{requireVerifiedStorage:true,clearSubState:true,preserveFreeCanvas:false}),false);
    assert.deepEqual([...values],[...original]);
  }
});
test("D04 dynamic English metadata is paired with original labels",()=>{
  const html=guide.renderDialog({...state(),step:5,advancedOpen:true},mods);
  assert.match(html,/data-i18n-en="Laptop · Gaming"/);
  assert.match(html,/data-i18n-en="Keep \d+ · Disable \d+"/);
  assert.match(html,/Hide \d+ module choices/);
});
test("D02 stage error stays in dialog; every wizard button disabled during save",()=>{
  const h=guide.renderDialog({...state(),step:5,_saving:true},mods);
  for (const tag of h.match(/<button\b[^>]*>/g)) assert.match(tag,/\bdisabled\b/);
  const err=guide.renderDialog({...state(),step:5,_failedStage:"startup",_applyStarted:true},mods);
  assert.match(err,/role="alert"/);assert.match(err,/startup registration was not verified/);assert.match(err,/Finish later/);
});

test("D02 success-shaped but invalid/partial startup proof cannot complete", async () => {
  const f=frozenFixture(null),st=state();
  const rpc=f.deps.rpc;
  f.deps.rpc=async(m,p)=>{
    const reply=await rpc(m,p);
    if(m==="saveSettings") return {...reply,ok:true,startup:{verified:false}};
    return reply;
  };
  await assert.rejects(guide.applySetup(st,mods,{layout:"deep"},f.deps));
  assert.equal(f.getSettings().onboardingCompleted,false);
  assert.equal(f.calls.includes("completeOnboarding"),false);
});
test("D02 a theme receipt with unexpected theme cannot complete", async () => {
  const f=frozenFixture(null),st=state(),rpc=f.deps.rpc;
  f.deps.rpc=async(m,p)=>m==="setUiTheme"?{ok:true,theme:"aurora"}:rpc(m,p);
  await assert.rejects(guide.applySetup(st,mods,{layout:"deep"},f.deps));
  assert.equal(f.calls.includes("completeOnboarding"),false);
});
