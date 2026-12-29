const test=require("node:test"), assert=require("node:assert/strict");
const fs=require("node:fs"), vm=require("node:vm"), path=require("node:path");
const src=fs.readFileSync(path.join(__dirname,"../src/MaxTool.App/WebUI/app.js"),"utf8");
function exactFunction(start,end){ return src.slice(src.indexOf(start),src.indexOf(end,src.indexOf(start))); }
function makeContext(){
  const btn={disabled:false};
  const calls=[];
  const state={appUpdateProgress:{status:"downloading",transactionId:7},snapshot:{latestUpdate:{latestVersion:"0.69"}},appUpdateChecking:false};
  const ctx={r_state:state,document:{querySelectorAll:()=>[btn]},r_rpc:async (...args)=>{calls.push(args);return {ok:true,message:"yes"};},r_showToast:()=>{},r_modalTicket:()=>()=>true,r_render:()=>{},r_syncTopAppVersionChip:()=>{},r_openAppUpdateModal:()=>{}};
  vm.createContext(ctx); vm.runInContext(exactFunction("  async function r_cancelAppUpdateDownload()","  document.addEventListener"),ctx);vm.runInContext(exactFunction("  async function r_checkAppUpdate(","  async function r_startAppUpdateDownload()"),ctx);
  return {ctx,btn,calls,state};
}
test("A07 actual frontend cancel uses transaction and suppresses duplicate/installation stage", async()=>{
 const {ctx,btn,calls,state}=makeContext();
 await ctx.r_cancelAppUpdateDownload();
 assert.equal(calls.length,1); assert.equal(calls[0][0],"cancelAppUpdateDownload"); assert.equal(calls[0][1].transactionId,7); assert.equal(btn.disabled,true);
 await ctx.r_cancelAppUpdateDownload(); assert.equal(calls.length,1);
 state.appUpdateProgress={status:"launching",transactionId:7};
 await ctx.r_cancelAppUpdateDownload(); assert.equal(calls.length,1);
});
test("A07 failed cancellation allows retry during same download", async()=>{
 const {ctx,btn,state}=makeContext();ctx.r_rpc=async()=>({ok:false,message:"no"});
 await ctx.r_cancelAppUpdateDownload();assert.equal(state.appUpdateCancelPending,null);assert.equal(btn.disabled,false);
});
test("A08 failed check invalidates older affirmative snapshot instead of claiming latest",async()=>{
 const {ctx,state}=makeContext();ctx.r_rpc=async()=>({ok:false,update:{latestVersion:"0.69"},message:"maintenance"});
 await ctx.r_checkAppUpdate(true);assert.equal(state.snapshot.latestUpdate,null);
 ctx.r_rpc=async()=>({ok:true,update:{latestVersion:"0.70",hasUpdate:true}});
 await ctx.r_checkAppUpdate(true);assert.equal(state.snapshot.latestUpdate.latestVersion,"0.70");
});


test("A08 transport rejection redraws only the valid update modal",async()=>{
 const {ctx,state}=makeContext();let redraw=0,sync=0;
 ctx.r_rpc=async()=>{throw Error("fixture transport down")};ctx.r_openAppUpdateModal=()=>redraw++;ctx.r_syncTopAppVersionChip=()=>sync++;
 await ctx.r_checkAppUpdate(true);assert.equal(state.snapshot.latestUpdate,null);assert.equal(redraw,1);assert.equal(sync,1);
 ctx.r_modalTicket=()=>()=>false;await ctx.r_checkAppUpdate(true);assert.equal(redraw,1);assert.equal(sync,2);
});
