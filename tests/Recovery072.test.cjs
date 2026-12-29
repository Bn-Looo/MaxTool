const test=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs'),path=require('node:path');
const win={};
vm.runInNewContext(fs.readFileSync(path.join(__dirname,'../src/MaxTool.App/WebUI/cpu-power-tune-page.js'),'utf8'),{window:win});
const ui=win.MaxToolCpuPowerTune;
const topology={cpuName:'Intel Core Ultra X7 358H',totalPhysicalCores:16,totalLogicalProcessors:16,pCoreCount:16,eCoreCount:0,isHybrid:false,logicalParkedFlags:Array(16).fill(false)};
const status={topology,coreParking:{ac:{maxCores:8},activePowerSource:'dc'}};
test('358H 插电方案预览不虚构哪八个线程已休眠',()=>{
 const state=ui.buildDisplayGridState(status);
 assert.match(state.summaryText,/目标 8 核.*非实测/);assert.equal(state.gridHtml,'');
 const html=ui.render(status,{},()=> '');assert.ok(!html.includes('单 CCD'));assert.ok(html.includes('半核'));
});
test('358H 目标8、活跃16时明确区分，停泊8后更新，不沿用半包',()=>{
 const s=structuredClone(status);s.coreParking.activePowerSource='ac';
 assert.match(ui.buildDisplayGridState(s).summaryText,/目标 8 核.*活跃 16.*超过目标/);
 s.topology.logicalParkedFlags.fill(true,8);
 assert.match(ui.buildDisplayGridState(s).summaryText,/实测活跃 8.*休眠 8/);
 s.topology.logicalParkedFlags.pop();
 assert.equal(ui.buildDisplayGridState(s).gridHtml,'');
});

const readSrc = (rel) => fs.readFileSync(path.join(__dirname, '..', rel), 'utf8');

test('0.72 B30/D15/D28/E18 全部 P1 闭环守卫验证', () => {
  const rtss = readSrc('src/MaxTool.App/MaxTool.App.Native/RtssConfigSync.cs');
  assert.match(rtss, /PatchOwnedGlobalAppearanceOnly/);
  assert.match(rtss, /RestoreOwnedGlobalFields/);
  assert.ok(!rtss.includes('PatchProfileFile(path,'), 'B30: must not call legacy PatchProfileFile on third-party configs');
  const bridge = readSrc('src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs');
  assert.match(bridge, /if \(_configState\.OverlayLevel <= 0\)/);

  const trainer = readSrc('src/MaxTool.Core/MaxTool.Core.Trainers/FlingTrainerService.cs');
  assert.match(trainer, /HasReparsePointBetween/);
  assert.match(trainer, /缺少安装文件校验凭据/);
  assert.ok(!trainer.includes('添加排除目录'), 'D15: must not instruct user to exclude antivirus folder');

  const sd = readSrc('src/MaxTool.App/MaxTool.App.Native/SteamDeckBridgeClient.cs');
  assert.match(sd, /_writeGate\.Wait\(0\)/);
  assert.match(sd, /DisconnectGeneration\(gen\)/);
  assert.match(sd, /CleanupDetached/);

  const resolver = readSrc('src/MaxTool.Core/MaxTool.Core.Analysis/ExecutableResolver.cs');
  const inj = readSrc('src/MaxTool.Core/MaxTool.Core.Injection/InjectionEngine.cs');
  assert.match(resolver, /IsPathSafelyInsideRoot/);
  assert.match(inj, /ExecutableResolver\.IsPathSafelyInsideRoot/);
});

test('0.72 降压开机自动恢复免压测 + A19/C06/B10/C10/E02/E11/B25/B26/D19/D23/R08/R10 回归守卫', () => {
  const uv = readSrc('src/MaxTool.Core/MaxTool.Core.Services/UndervoltSafetyGuard.cs');
  assert.match(uv, /pending_restore/);
  assert.match(uv, /VerifyDurationSeconds\s*=\s*restore\s*\?\s*0\s*:\s*15/);

  const bridge = readSrc('src/MaxTool.App/MaxTool.App.Bridge/WebUiBridge.cs');
  assert.match(bridge, /拒绝使用空布局覆盖已有磁盘备份/);
  assert.match(bridge, /if \(!plan\.Validated\)/);
  assert.match(bridge, /ScoreTitleMatch\(game\.Title, best\.Title\) <= 0/);

  const tmJs = readSrc('src/MaxTool.App/WebUI/taskmgr/taskmgr.js');
  assert.match(tmJs, /p\.netSampleValid \?/);
  assert.match(tmJs, /p\.npuSampleValid \?/);

  const ime = readSrc('src/MaxTool.App/WebUI/ime/ime-engine.js');
  assert.match(ime, /addEventListener\('storage'/);

  const upd = readSrc('src/MaxTool.Core/MaxTool.Core.Services/WorkBuddyUpdateClient.cs');
  assert.match(upd, /display\\s\*:\\s\*none/);

  const comp = readSrc('src/MaxTool.Core/MaxTool.Core.Components/ComponentManager.cs');
  assert.match(comp, /组件下载长时间无进度/);

  const dav = readSrc('src/MaxTool.Core/MaxTool.Core.Saves/SaveWebDavClient.cs');
  assert.match(dav, /云存档下载长时间无进度/);

  const amd = readSrc('src/MaxTool.App/MaxTool.App.Native/AmdGpuTelemetryService.cs');
  assert.ok(!amd.includes('VramTotalMb = 16384'), 'B26: must not guess 16GB VRAM');
  assert.ok(!amd.includes('_phys_0'), 'B26: must not cross-read _phys_0 adapter');

  const haptics = readSrc('src/MaxTool.App/MaxTool.App.Native/AudioHapticsService.cs');
  assert.match(haptics, /_workerGeneration/);

  const frayxel = readSrc('src/MaxTool.App/MaxTool.App.Native/FrayxelFrameGenService.cs');
  assert.match(frayxel, /confirmedExited/);

  const hub = readSrc('src/MaxTool.App/MaxTool.App.Native/InputHubService.cs');
  assert.match(hub, /finally[\s\S]*ReleaseAllKeymapInputs/);

  const color = readSrc('src/MaxTool.App/MaxTool.App.Native/DisplayColorProfileService.cs');
  assert.match(color, /string\.IsNullOrWhiteSpace\(expectedTargetId\)/);

  const corner = readSrc('src/MaxTool.App/MaxTool.App.Native/RoundedCornerOverlay.cs');
  assert.match(corner, /DisplaySettingsChanged/);
  assert.match(corner, /ComputeTopologySignature/);
});

test('0.72 终版全量边角闭环与上游开源组件升级守卫', () => {
  const sdMgr = readSrc('src/MaxTool.App/MaxTool.App.Native/SteamDeckComponentManager.cs');
  assert.match(sdMgr, /v2\.4\.5/);
  assert.match(sdMgr, /2841509473687f247d3b85dfd4664975562ac0a6cb7463d01d7ce66ebdb12d12/i);
  assert.match(sdMgr, /uninstallerVerified/);
  assert.match(sdMgr, /Regex\.IsMatch\(text/);

  const manifest = fs.readFileSync(path.join(__dirname, '../../打包/installer-manifest.json'), 'utf8');
  assert.match(manifest, /nightly-20261229/);
  assert.match(manifest, /OptiScaler_v10\.0\.1-pre1_20261229_17fca3b9\.7z/);

  const hdr = readSrc('src/MaxTool.App/MaxTool.App.Services/HdrControlService.cs');
  assert.match(hdr, /s\.TargetId == hdrDisplayState\.TargetId/);

  const cloud = readSrc('src/MaxTool.Core/MaxTool.Core.Saves/SaveCloudService.cs');
  assert.match(cloud, /_localHashCache/);

  const toolbox = readSrc('src/MaxTool.App/MaxTool.App.Native/HandheldToolboxService.cs');
  assert.match(toolbox, /_sleepFrozenGeneration/);
  assert.match(toolbox, /skipped-stale-generation/);

  const osd = readSrc('src/MaxTool.Core/MaxTool.Core.Services/RtssOsdFormatter.cs');
  assert.match(osd, /" --C"/);
  assert.match(osd, /"----MHz"/);

  const peri = readSrc('src/MaxTool.App/MaxTool.App.Native/PeripheralBatteryService.cs');
  assert.match(peri, /collectDeadlineMs/);

  const govSvc = readSrc('src/MaxTool.App/MaxTool.App.Services/BackgroundGovernanceService.cs');
  assert.match(govSvc, /preCapturedPriority/);

  const govCand = readSrc('src/MaxTool.Core/MaxTool.Core.Services/BackgroundGovernanceCandidateService.cs');
  assert.match(govCand, /cancellationToken\.ThrowIfCancellationRequested\(\)/);

  const xinput = readSrc('src/MaxTool.Core/MaxTool.Core.Process/GameXInputIsolator.cs');
  assert.match(xinput, /xinput-unconfirmed\.json/);

  const vpad = readSrc('src/MaxTool.App/MaxTool.App/GlobalVirtualGamepadOverlay.cs');
  assert.match(vpad, /SetOverlayInputMuted/);

  const gpuPdh = readSrc('src/MaxTool.TaskMgr.Core/Services/GpuPdhSampler.cs');
  const diskPdh = readSrc('src/MaxTool.TaskMgr.Core/Services/DiskPdhSampler.cs');
  assert.match(gpuPdh, /_lastReadTickMs/);
  assert.match(diskPdh, /_lastReadTickMs/);

  const selfTest = readSrc('src/MaxTool.App/MaxTool.App.Native/EmbeddedSelfTest.cs');
  assert.match(selfTest, /exitCode = 3/);

  const touchIme = readSrc('src/MaxTool.App/WebUI/ime/maxtool-touch-ime.html');
  const padIme = readSrc('src/MaxTool.App/WebUI/ime/maxtool-gamepad-ime.html');
  assert.match(touchIme, /d\.type === 'sendFailed'/);
  assert.match(padIme, /d\.type === 'sendFailed'/);
});
