'use strict';
// Exact current production members, not copied decisions; all leaves are counters/queues.
// No reference to the native/WPF application, and no registry, hardware, process or service API.
const {test}=require('node:test'), assert=require('node:assert/strict');
const fs=require('node:fs'), os=require('node:os'), path=require('node:path');
const {spawnSync}=require('node:child_process');
const src=path.resolve(__dirname,'../src');
function read(project,area,name){return fs.readFileSync(path.join(src,project,area,name),'utf8');}
const native=name=>read('MaxTool.App','MaxTool.App.Native',name);
function member(s,needle){
 const start=s.indexOf(needle);assert.notEqual(start,-1,needle);assert.equal(s.indexOf(needle,start+needle.length),-1,'ambiguous '+needle);
 const open=s.indexOf('{',start);let d=1,i=open+1;
 for(;d && i<s.length;i++){if(s[i]==='{')d++;else if(s[i]==='}')d--;}
 assert.equal(d,0,needle);return s.slice(start,i);
}
test('G1Round2 actual G01/I04/H11/ST01/ST08 decisions under isolated fakes',{timeout:100000},t=>{
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'MaxTool-G1Round2-'));
 try{
  const rules=read('MaxTool.TaskMgr.Core','Services','TaskMgrEngine.cs');
  const inputs={p0:[native('NvidiaNvApi.cs'),'internal readonly record struct P0OffsetObservation('],
   rule:[rules,'public ActionResultDto ApplyRule('],mask:[rules,'private ulong? ResolveAffinityMask('],
   charge:[native('BatteryChargeLimitService.cs'),'public (bool Accepted,bool Verified,bool Sent) RecoverOnWake('],
   power:[native('AsusHardwareControlService.cs'),'public AsusGpuApplyResult? HandlePowerLineChanged('],
   dispatch:[native('PawnIoHardwareDaemon.cs'),'private object DispatchAdmitted(']};
  let cs=fs.readFileSync(path.join(__dirname,'G1Round2Fixture.cs.txt'),'utf8');
  for(const [k,v] of Object.entries(inputs))cs=cs.replace('@@'+k+'@@',()=>member(...v));
  assert.ok(!cs.includes('@@'));
  fs.writeFileSync(path.join(dir,'Program.cs'),cs);
  fs.writeFileSync(path.join(dir,'fixture.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><UseAppHost>false</UseAppHost><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>');
  fs.writeFileSync(path.join(dir,'NuGet.Config'),'<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear/></packageSources></configuration>');
  const run=args=>{const r=spawnSync('dotnet',args,{cwd:dir,encoding:'utf8',windowsHide:true,timeout:75000,env:{...process.env,DOTNET_CLI_TELEMETRY_OPTOUT:'1'}});assert.equal(r.status,0,(r.error||'')+'\n'+r.stdout+r.stderr);return r.stdout;};
  run(['restore','fixture.csproj','--configfile','NuGet.Config','-p:NuGetAudit=false']);
  const out=run(['run','--project','fixture.csproj','--no-restore','--configuration','Release']);
  for(const id of ['G01','I04','H11','ST01','ST08'])assert.ok(out.includes('PASS '+id),out);
  t.diagnostic(out.trim());
 }finally{fs.rmSync(dir,{recursive:true,force:true});}
});