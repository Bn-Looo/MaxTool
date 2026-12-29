const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs"), path = require("node:path"), vm = require("node:vm");
const source = name => fs.readFileSync(path.join(__dirname, "../src/MaxTool.App", name), "utf8");
const code = source("WebUI/app.js");
const block = (from, to) => {
  const i = code.indexOf(from), j = code.indexOf(to, i);
  assert.ok(i >= 0 && j > i, from);
  return code.slice(i, j);
};
test("fan display uses fresh numeric readings, never a fabricated second fan", () => {
  const fan = vm.runInNewContext(block("function r_formatFanRpmCompact", "function r_resolveActualFanPct") + ";r_formatFanRpmCompact", {r_freshFanTime:t=>t===1});
  const hw={ecReady:true,serviceRunning:true,fanRpmSampleUtc:1,fan1RpmReadback:6666,fan2RpmReadback:5522};
  assert.equal(fan(hw),"6666/5522");
  assert.equal(fan({...hw,fan2RpmReadback:null}),"6666");
  assert.equal(fan({...hw,fanRpmSampleUtc:0}),"");
});
test("only change a confirmed value in the selected sleep policy", async () => {
  const handler = block('document.getElementById("swSleepWakePwd")?.addEventListener', 'document.querySelectorAll("[data-device-resume-choice]")');
  for (const mode of ["ac","dc"]) for (const value of [false,true,null]) {
    let click; const writes=[];
    const key = mode+"RequireWakePassword";
    const state={sleepPolicyMode:mode,sleepCenter:{policy:{[key]:value}}};
    vm.runInNewContext(handler,{document:{getElementById:()=>({addEventListener:(_,cb)=>click=cb})},r_state:state,r_render(){},r_saveSleepPolicy:p=>writes.push({...p})});
    await click();
    assert.deepEqual(writes,value===null ? [] : [{[key]:!value}]);
    assert.ok(!state.wakePwdSaving);
  }
});
test("Joy-Con rule changes are reachable independently of profile selection",()=>{
  assert.match(code,/if \(t\.dataset\.jcProfile\) \{[^]*?return;\s*\}\s*if \(t\.dataset\.jcFlag\)/);
  assert.ok(code.includes('r_enqueueSettingEdit("joyConAppRules"'));
});
test("unavailable game sharing is removed and interactive installers stay interactive",()=>{
  assert.doesNotMatch(source("MaxTool.App.Bridge/WebUiBridge.cs"),/PortableGameProfile/);
  assert.ok(source("MaxTool.App.Services/AppDownloadService.cs").includes('(!app.InteractiveOnly || item.Mode == "download")'));
});
