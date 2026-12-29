"use strict";
const fs = require("node:fs"), path = require("node:path"), os = require("node:os"), cp = require("node:child_process"), test = require("node:test"), assert = require("node:assert/strict");
const repo = path.resolve(__dirname, ".."), packaging = path.resolve(repo, "..", "打包", "OwnedLifecycleHelper");
test("G2aRound2 real production gates with fake installer, queue races, trusted file and compensating lifecycle", {timeout:120000}, () => {
 const dir = fs.mkdtempSync(path.join(os.tmpdir(), "MaxTool-G2aRound2-"));
 try {
  for (const src of [path.join(__dirname, "round2-g2a", "Fixtures.cs"), path.join(repo,"src","MaxTool.App","MaxTool.App.Services","AppDownloadService.cs"), path.join(repo,"src","MaxTool.Core","MaxTool.Core.Services","BoundedProcessOutput.cs"), ...["OwnedUninstallTransaction.cs","OwnedLifecyclePolicy.cs","Program.cs"].map(f=>path.join(packaging,f))]) fs.copyFileSync(src,path.join(dir,path.basename(src)));
  fs.writeFileSync(path.join(dir,"Fixture.csproj"),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><StartupObject>G2aFixtures</StartupObject><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>');
  fs.writeFileSync(path.join(dir,"NuGet.Config"),'<configuration><packageSources><clear/></packageSources></configuration>');
  const env={...process.env,DOTNET_CLI_HOME:dir,DOTNET_NOLOGO:"1",DOTNET_CLI_TELEMETRY_OPTOUT:"1",DOTNET_SKIP_FIRST_TIME_EXPERIENCE:"1",MSBUILDDISABLENODEREUSE:"1"};
  const ret=cp.spawnSync("dotnet",["run","--project",path.join(dir,"Fixture.csproj"),"-p:UseSharedCompilation=false","--",dir],{cwd:dir,env,encoding:"utf8",windowsHide:true,timeout:95000});
  if(ret.status!==0) assert.fail((ret.error || "")+"\n"+ret.stdout+"\n"+ret.stderr);
  const lines=ret.stdout.split(/\r?\n/).filter(x=>x.startsWith("PASS ")||x.startsWith("TOTAL "));
  assert.equal(lines.at(-1),"TOTAL 49 passed");console.log(lines.join("\n"));
 } finally {
  const dest=fs.realpathSync(dir), parent=fs.realpathSync(os.tmpdir());
  if(path.dirname(dest)===parent && path.basename(dest).startsWith("MaxTool-G2aRound2-"))fs.rmSync(dest,{recursive:true,force:true});
 }
});
