const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.join(__dirname,'..','src');
function read(project,dir,name){return fs.readFileSync(path.join(root,project,dir,name),'utf8');}
const daemon=read('MaxTool.App','MaxTool.App.Native','PawnIoHardwareDaemon.cs');
const bridge=read('MaxTool.App','MaxTool.App.Bridge','WebUiBridge.cs');
const nv=read('MaxTool.App','MaxTool.App.Native','NvidiaGpuService.cs');
const fan=read('MaxTool.App','MaxTool.App.Native','AsusFanThermalSampler.cs');
const intel=read('MaxTool.App','MaxTool.App.Native','IntelGpuClockService.cs');
const asus=read('MaxTool.App','MaxTool.App.Native','AsusHardwareControlService.cs');
const brand=read('MaxTool.App','MaxTool.App.Native','MultiBrandHandheldBackend.cs');
function section(s,a,b){const x=s.indexOf(a);assert(x>=0,a);const y=s.indexOf(b,x+1);assert(y>x,b);return s.slice(x,y)}
test('C01 unknown guard occurs before TDP write and ioctl fallback',()=>{
 const x=section(daemon,'private bool ApplyStrixHaloTdpLocked','private bool');
 const guard=x.indexOf('_amdSmuProfile.CodeName == AmdCpuCodeName.Unknown');
 assert(guard>=0 && guard<x.indexOf('WithNamedMutex'));
 assert.match(daemon,/ProbeAmdSmuCodeNameLocked\(\)\s*\{\s*_amdSmuProfile = AmdSmuFamilyRouter.ResolveProfile\(AmdCpuCodeName.Unknown\)/);
});
test('C02 both hardware write and autonomous watchdog consume the validated thermal source',()=>{
 const x=section(daemon,'private ControlStep ApplyFanWatchdogLocked','private ControlStep');
 assert.match(x,/ResolveFanTemperatureLocked\(_fanController.DesiredMode\)/);
 assert.match(x,/EvaluateWatchdogTick\(nowUtc, liveSmuCpuTempC, requireCurrentThermal\)/);
 const y=section(daemon,'private object HandleSetFanCommand','private object');
 assert.match(y,/ResolveFanTemperatureLocked\(mode\)/);
 assert.match(y,/EvaluateWatchdogTick\(_lastFanHeartbeatUtc, 0, requireCurrentThermal\)/);
 assert.match(nv,/TryReadInternalFanTemperature[\s\S]*?FanIntegratedGpuProof\.CaptureOtherTopology/);
 assert.match(nv,/internalTargets[\s\S]*?TryReadVerifiedPciIdentity[\s\S]*?CanProveAllNvidiaAdapters[\s\S]*?foreach \(var t in internalTargets\)/);
 assert.match(fan,/generation==_generation/);
});
test('C03-C04 catalog controls write permission without ASUS daemon override',()=>{
 const x=section(daemon,'private void ResolveDeviceIdentityLocked','private void TryInitializeVendorFanBackendLocked');
 assert.match(x,/HandheldBrandCatalog\.Match/);
 assert.doesNotMatch(x,/asus-atkacpi-auto/);
});
test('C05 dual SuperIO hardware receipt uses both-channel proof',()=>{
 const x=section(daemon,'private bool IsFanPwmMatchingLocked','private bool WriteFanPwmAndVerifyLocked');
 assert.match(x,/VerifyFanChannels\(handheldSpec\.EnableReg,handheldSpec\.EnableReg2,[\s\S]*?handheldSpec\.SpeedReg,handheldSpec\.SpeedReg2/);
 assert.match(daemon,/num4 && flag4 && flag5 && flag6 && IsFanPwmMatchingLocked/);
});
test('C06 missing Lenovo WMI instance throws; actual write results validated',()=>{
 for(const [a,b] of [['private static void InvokeLenovoGameZone','private static int InvokeLenovoOtherMethod'],['private static void InvokeLenovoOtherMethodSet','private static void ValidateLenovoAck']]){
 const x=section(brand,a,b);assert.match(x,/!managementObjectEnumerator.MoveNext\(\)[\s\S]*?throw new InvalidOperationException/);
 assert.match(x,/ValidateLenovoAck\(reply,/);
 }
});
test('C07 real ATK reply size, acceptance and GPU mode readback used',()=>{
 assert.match(asus,/out int returned, 0\)\)[\s\S]*?returned<4/);
 assert.match(asus,/reply=InvokeControlLocked\(METHOD_DEVS,args\)[\s\S]*?return IsDevsAccepted\(reply\)/);
 assert.match(asus,/HasModeReadbackLocked\(DEVID_DGPU_DISABLE,1\)/);
 assert.match(brand,/AsusHardwareControlService.IsDevsAccepted\(AsusControl/);
});
test('C08-C09 unique integrated GPU/domain selection and owner-only restoration',()=>{
 assert.match(intel,/integratedCount==1 && domainCount==1/);assert.match(intel,/EligibleDomain\(spec.Type,spec.OnSubdevice,spec.CanControl/);
 const x=intel.slice(intel.indexOf('public void Dispose()'));assert.match(x,/if\(_hasOwnedRange\)/);
 assert.doesNotMatch(x,/_setRange\(/);
});
test('C10 ATK failed probe uses bounded retry and transport reopening',()=>{
 assert.match(asus,/ShouldReprobeAsus\(_disposed,_atkAvailable,_probed,now,_lastProbeTick\)/);
 assert.match(asus,/_handle=-1; _atkAvailable=false;/);
});
test('C11 OEM readback never emitted as actual duty',()=>{
 assert.match(daemon,/OemHardwareSafety.ActualDuty\(ResolveFanPwmChannel\(\)==FanPwmChannelKind.BrandApi,_readDuty\)/);
});
test('C12 temporary GPD pause reads terminal state and never rewrites startup mode',()=>{
 const x=section(daemon,'public static int SetGpdServicePaused','public static (bool Exists, bool Running) ProbeWindowsServiceState');
 assert.match(x,/ReachTemporaryServiceState/);assert.match(x,/WaitForStatus/);assert.match(x,/_svcStateCache\.TryRemove/);
 assert.doesNotMatch(x,/start=|RunScCommand|\.StartType\s*=/);
});
test('C13 unverified reset preserves ledger and reports accepted separately',()=>{
 const x=section(bridge,'private object HandleResetUndervoltLocked','private object HandleSetUndervoltBootPolicy');
 assert.match(x,/var \(flag, text, verified, _\)/);
 assert.match(x,/ResetVerified\(flag,verified\)/);
 assert.match(x,/MarkResetUnverified/);assert.match(x,/accepted=flag/);
});
test('C14 changed-domain transaction and fresh startup/resume verification',()=>{
 assert.match(daemon,/VerifiedUndervoltTransaction.Apply\(domains,Read,Write\)/);
 assert.match(bridge,/HandleApplyUndervoltLocked[\s\S]*?TryApplyConfiguredUndervolt\(markPending:\s*true,\s*automatic:\s*false\)/);
 assert.match(bridge,/InitializeCpuPowerTuneAfterHardwareReady[\s\S]*?QueueConfiguredUndervolt\(requireBootPolicy:\s*true,\s*markPending:\s*false\)/);
 assert.match(bridge,/OnPowerResumeReapplyCpuPowerTune[\s\S]*?QueueConfiguredUndervolt\(\)/);
 assert.match(bridge,/QueueConfiguredUndervolt\(bool requireBootPolicy=false,\s*bool markPending=false\)[\s\S]*?TryApplyConfiguredUndervolt\(markPending:markPending\)/);
});

test('C15 Xiaomi TM2424 catalog, deferred undervolt boot order, custom curve eGPU auto-restore, and multi-drive HidHide',()=>{
 const catalog=read('MaxTool.Core','MaxTool.Core.Services','HandheldBrandCatalog.cs');
 const appCs=read('MaxTool.App','MaxTool.App','App.cs');
 const hidhide=read('MaxTool.App','MaxTool.App.Native','HidHideAutomationService.cs');
 assert.match(catalog,/"xiaomi-book-pro"[\s\S]*?HasVerifiedFanWrite:\s*false[\s\S]*?TM2424/);
 assert.match(appCs,/PawnIoHardwareDaemon\.StartEmbedded\(\);[\s\S]*?InitializeCpuPowerTuneAfterHardwareReady\(\);/);
 assert.match(bridge,/EgpuCurvePoints\s*=\s*SerializeEgpuCurvePoints/);
 assert.match(bridge,/RestoreState\([\s\S]*?savedCurve, savedAnchors\)/);
 assert.match(hidhide,/ResolveCliPath\(\)/);
 assert.match(hidhide,/DriveInfo\.GetDrives\(\)/);
 assert.match(hidhide,/File\.Exists\(/);
});

test('C02 hot temperature reaches protection even inside ordinary heartbeat debounce',()=>{
 assert.match(daemon,/if \(tempC < 98 && !forceWrite && fanMode == _fanMode && utcNow - _lastApplyCallUtc < FanApplyDebounce\)/);
});

test('C02 Suspend/epoch parked cannot restart a thermal capture or CPU read',()=>{
 const start=daemon.indexOf('private (int Temp,bool RequireLive) ResolveFanTemperatureLocked'); const end=daemon.indexOf('private ControlStep ApplyFanWatchdogLocked',start); const method=daemon.slice(start,end);
 assert.match(method,/if \(_fanController\.IsSuspended \|\| EpochParked\)[\s\S]*?_asusFanThermal\.Invalidate\(\);[\s\S]*?return \(0,true\);[\s\S]*?TrySampleSmuCpuTempLocked\(\)/);
});
