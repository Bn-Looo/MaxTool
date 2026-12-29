$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'tools\AuditQualityGate.ps1')
$checks=0
function Check($ok,[string]$name){if(!$ok){throw "FAIL $name"};$script:checks++;Write-Host "PASS $name"}
function Code([string]$name){$files=@(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Recurse -File -Filter $name | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|thirdparty)[\\/]' });if($files.Count -ne 1){throw "source identity $name=$($files.Count)"};Get-Content -LiteralPath $files[0].FullName -Raw -Encoding UTF8}
function Part($s,$a,$b){$i=$s.IndexOf($a);$j=$s.IndexOf($b,$i+1);if($i -lt 0 -or $j -lt 0){throw "source anchors $a / $b"};$s.Substring($i,$j-$i)}
$hw=Code 'HardwareServiceClient.cs'
$qam=Code 'QamWindow.cs'
$daemon=Code 'PawnIoHardwareDaemon.cs'
$sys=Code 'SystemControlService.cs'
$pipe=Code 'BoundedPipeLine.cs'
$bpo=Code 'BoundedProcessOutput.cs'
$policyPath=Join-Path (Split-Path -Parent $root) '打包\OwnedLifecycleHelper\OwnedLifecyclePolicy.cs'
$procPath=(Get-Process -Id $PID).Path
$cacheCs = @"
#nullable enable
using System; using System.Threading; using System.Threading.Tasks;
public class HardwareDaemonStatus { public int src; public bool ServiceRunning,ServiceInstalled; public string Transport = ""; }
public class PawnIoHardwareDaemon { public static object Embedded = new object(); public static (bool,bool) ProbeWindowsServiceState(string n)=>(true,true); }
public class CacheRegression {
 static ManualResetEventSlim enter=new(false), release=new(false);
 static HardwareDaemonStatus EmbeddedStatus(int p){if(p==22){enter.Set();release.Wait(2000);}return new HardwareDaemonStatus{src=p,ServiceRunning=true};}
 static (bool,string,HardwareDaemonStatus?) Talk(object o)=>(false,"",null);
 static HardwareDaemonStatus ComposeStatus(bool a,bool b,bool c,bool d,string s)=>new HardwareDaemonStatus();
 public static bool Run(){var h=new CacheRegression();h.GetStatus(true,11);
 var first=Task.Run(()=>h.GetStatus(true,22));if(!enter.Wait(1000))return false;
 var newTarget=h.GetStatus(false,33);release.Set();
 if(!first.Wait(1000))return false;
 var after=h.GetStatus(false,33);
 return newTarget.src==33 && after.src==33 && first.Result.src==22;}
"@ + (Part $hw 'private volatile HardwareDaemonStatus _latest' 'public HardwareDaemonStatus? ReadFreshTdp()') + (Part $hw 'private HardwareDaemonStatus Remember(' 'private static HardwareDaemonStatus ComposeStatus(') + '}'
$captureCs = @"
#nullable enable
using System; using System.IO;using System.Threading;using System.Threading.Tasks;
public enum CoreWebView2CapturePreviewImageFormat {Png}
public class CoreWebView2 { public bool Hold; public int Calls; public TaskCompletionSource<bool> Finish=new(); public Task CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat f, MemoryStream dest){Calls++;dest.Write(new byte[256]);return Hold?Finish.Task:Task.CompletedTask;} }
public class CaptureRegression {
 static bool AnalyzeSolidBlankPng(byte[] x)=>true;
 public static bool Run(){var x=new CoreWebView2(){Hold=true};var y=new CoreWebView2();var first=IsLikelySolidBlankSurfaceAsync(x).GetAwaiter().GetResult();var busy=IsLikelySolidBlankSurfaceAsync(x).GetAwaiter().GetResult();var next=IsLikelySolidBlankSurfaceAsync(y).GetAwaiter().GetResult();x.Finish.SetResult(true);return first==null&&busy==null&&next==true&&x.Calls==1&&y.Calls==1;}
"@ + (Part $qam 'private sealed class CaptureGate' 'private static bool AnalyzeSolidBlankPng') + '}'
$deadlineCs = @"
using System; using System.IO; using System.Text; using System.Threading;
namespace MaxTool.Core.Services {
public static class DeadlineFixture {
 public static bool Before() { var cts=new CancellationTokenSource();cts.Cancel();var stream=new MemoryStream(Encoding.UTF8.GetBytes("query\n"));int writes=0;
 try { BoundedPipeLine.Respond(stream,(line,ct)=>{writes++;return "ok";},100,cts.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){}return writes==0;}
 public static bool Begun() { var stream=new MemoryStream();stream.Write(Encoding.UTF8.GetBytes("query\n"));stream.Position=0;int writes=0;
 try { BoundedPipeLine.Respond(stream,(line,ct)=>{writes++; Thread.Sleep(180); writes++;return "ok";},40,default).GetAwaiter().GetResult();}catch(OperationCanceledException){}return writes==2;}
}
}
"@
$wmiCs = @"
#nullable enable
using System;using System.Threading;using System.Threading.Tasks;
public class SystemControlState {
 public bool HasBattery=true,IsAcOnline=true,BrightnessSupported,IsBatteryDischarging,IsCharging;
 public int BrightnessPercent;public double? BatteryPowerWatts;public double BatteryRemainingWh,BatteryFullWh,VoltageVolts;public DateTime BatteryObservationUtc;
}
public class WmiRegression {
 object _wmiCacheLock=new();int _batteryWmiInFlight,_slowWmiInFlight;
 long _wmiBatteryGeneration,_wmiBrightnessGeneration;
 DateTime _batteryCachedAtUtc=DateTime.MinValue,_wmiCachedAtUtc=DateTime.MinValue;
 bool _cachedBrightnessSupported,_cachedHasBatteryWmi,_cachedIsDischarging,_cachedIsCharging;
 int _cachedBrightnessPercent;double? _cachedBatteryWatts;double _cachedRemainingWh,_cachedFullWh,_cachedVoltageVolts;
 ManualResetEventSlim release=new(false), entered=new(false);int calls,slowCalls;
 void RefreshBatteryWmiFastLocked(long generation){Interlocked.Increment(ref calls);entered.Set();release.Wait(2000);lock(_wmiCacheLock){if(generation!=_wmiBatteryGeneration)return;_cachedHasBatteryWmi=true;_cachedBatteryWatts=17;_batteryCachedAtUtc=DateTime.UtcNow;}}
 void RefreshWmiCacheLocked(long generation){Interlocked.Increment(ref slowCalls);release.Wait(2000);}
 public static bool Run(){var model=new WmiRegression();var snapshot=new SystemControlState();model.PopulateWmiCachedInfo(snapshot,true,false);if(!model.entered.Wait(1000))return false;
 var sw=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<10;i++)model.PopulateWmiCachedInfo(snapshot,true,false);
 bool ok=sw.ElapsedMilliseconds<300 && model.calls==1 && !snapshot.BatteryPowerWatts.HasValue;
 model.release.Set();SpinWait.SpinUntil(()=>Volatile.Read(ref model._batteryWmiInFlight)==0,1000);model.PopulateWmiCachedInfo(snapshot,true,false);return ok&&snapshot.BatteryPowerWatts==17;}
"@ + (Part $sys 'private void PopulateWmiCachedInfo(' 'private void PopulatePowerFlowEstimates(') + '}'

if ($PSVersionTable.PSEdition -eq 'Core') {
 Add-Type -Path $policyPath
 Check ([MaxTool.SetupLifecycle.OwnedLifecyclePolicy]::ExactExe('C:\audit\A\MaxTool.exe',@('C:\audit\A\MaxTool.exe'))) A05_path_match
 Check (!([MaxTool.SetupLifecycle.OwnedLifecyclePolicy]::ExactExe('C:\audit\AB\MaxTool.exe',@('C:\audit\A\MaxTool.exe')))) A05_other_install
 Check (!([MaxTool.SetupLifecycle.OwnedLifecyclePolicy]::ExactExe('',@('C:\audit\A\MaxTool.exe')))) A04_unknown_unowned
 Check ([MaxTool.SetupLifecycle.OwnedLifecyclePolicy]::OwnedService('"C:\audit\A\MaxTool.exe" --hw-service','C:\audit\A\MaxTool.exe')) A04_service_identity
 Check (!([MaxTool.SetupLifecycle.OwnedLifecyclePolicy]::OwnedService('"C:\audit\A\MaxTool.exe" --some-other-flag','C:\audit\A\MaxTool.exe'))) A04_service_args
 Add-Type -TypeDefinition $cacheCs -IgnoreWarnings
 Check ([CacheRegression]::Run()) B02_atomic_generation
 Add-Type -TypeDefinition $captureCs -IgnoreWarnings
 Check ([CaptureRegression]::Run()) B01_timeout_unknown_does_not_block_new_view
 Add-Type -TypeDefinition $bpo -IgnoreWarnings
 $si=[Diagnostics.ProcessStartInfo]::new()
 $si.FileName=$procPath;$si.Arguments='-NoProfile -NonInteractive -Command "Start-Sleep -Seconds 3"';$si.UseShellExecute=$false;$si.CreateNoWindow=$true;$si.RedirectStandardOutput=$true;$si.RedirectStandardError=$true
 $proc=[Diagnostics.Process]::Start($si)
 try{$sw=[Diagnostics.Stopwatch]::StartNew();$r=[MaxTool.Core.Services.BoundedProcessOutput]::Read($proc,300);Check (!$r.Item1 -and $sw.ElapsedMilliseconds -lt 2500) B03_actual_timeout;[void]$proc.WaitForExit(3000)}finally{$proc.Dispose()}
 $si.Arguments='-NoProfile -NonInteractive -Command "[Console]::Error.Write((''x'' * 1048576)); [Console]::Write(''ok'')"'
 $proc=[Diagnostics.Process]::Start($si)
 try{$r=[MaxTool.Core.Services.BoundedProcessOutput]::Read($proc,10000);Check ($r.Item1 -and $r.Item2 -eq 'ok' -and $r.Item3.Length -eq 1048576) B03_parallel_drain}finally{$proc.Dispose()}
 $pipeTmp=Join-Path ([IO.Path]::GetTempPath()) ('MaxTool-g5-pipe-' + [Guid]::NewGuid().ToString('N'))
 [void](New-Item -ItemType Directory -Path $pipeTmp)
 try {
  $utf8NoBom=[Text.UTF8Encoding]::new($false)
  $p1=Join-Path $pipeTmp 'BoundedPipeLine.cs'; $p2=Join-Path $pipeTmp 'DeadlineFixture.cs'
  [IO.File]::WriteAllText($p1, $pipe, $utf8NoBom); [IO.File]::WriteAllText($p2, $deadlineCs, $utf8NoBom)
  Add-Type -Path @($p1, $p2) -IgnoreWarnings
 } finally { Remove-Item -LiteralPath $pipeTmp -Recurse -Force -ErrorAction SilentlyContinue }
 Check ([MaxTool.Core.Services.DeadlineFixture]::Before()) B04_expired_before_dispatch_no_write
 Check ([MaxTool.Core.Services.DeadlineFixture]::Begun()) B04_started_transaction_not_aborted
 Add-Type -TypeDefinition $wmiCs -IgnoreWarnings
 Check ([WmiRegression]::Run()) B07_blocked_provider_does_not_block_poll_or_queue
} else {
 # Windows PowerShell 5.1 Add-Type only supports C# 5; run the exact same .NET 8 C# fixtures via local dotnet SDK.
 $tmp=Join-Path ([IO.Path]::GetTempPath()) ('MaxTool-g5-cs-' + [Guid]::NewGuid().ToString('N'))
 [void](New-Item -ItemType Directory -Path $tmp)
 try {
  $utf8=[Text.UTF8Encoding]::new($false)
  $csproj=@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <NoWarn>CS8600;CS8601;CS8602;CS8603;CS8604;CS8618;CS8625;CS0168;CS0414;CS0649</NoWarn>
  </PropertyGroup>
</Project>
'@
  $program=@'
using System;
using System.Diagnostics;
using MaxTool.Core.Services;
using MaxTool.SetupLifecycle;
static class G5Net8Runner {
  static void Check(bool ok, string name) {
    if (!ok) throw new Exception("FAIL " + name);
    Console.WriteLine("CS_PASS " + name);
  }
  static int Main(string[] args) {
    string procPath = args[0];
    Check(OwnedLifecyclePolicy.ExactExe(@"C:\audit\A\MaxTool.exe", @"C:\audit\A\MaxTool.exe"), "A05_path_match");
    Check(!OwnedLifecyclePolicy.ExactExe(@"C:\audit\AB\MaxTool.exe", @"C:\audit\A\MaxTool.exe"), "A05_other_install");
    Check(!OwnedLifecyclePolicy.ExactExe("", @"C:\audit\A\MaxTool.exe"), "A04_unknown_unowned");
    Check(OwnedLifecyclePolicy.OwnedService("\"C:\\audit\\A\\MaxTool.exe\" --hw-service", @"C:\audit\A\MaxTool.exe"), "A04_service_identity");
    Check(!OwnedLifecyclePolicy.OwnedService("\"C:\\audit\\A\\MaxTool.exe\" --some-other-flag", @"C:\audit\A\MaxTool.exe"), "A04_service_args");
    Check(CacheRegression.Run(), "B02_atomic_generation");
    Check(CaptureRegression.Run(), "B01_timeout_unknown_does_not_block_new_view");
    var si = new ProcessStartInfo {
      FileName = procPath,
      Arguments = "-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 3\"",
      UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
    };
    using (var p = Process.Start(si)!) {
      var sw = Stopwatch.StartNew();
      var r = BoundedProcessOutput.Read(p, 300);
      Check(!r.Completed && sw.ElapsedMilliseconds < 2500, "B03_actual_timeout");
      p.WaitForExit(3000);
    }
    si.Arguments = "-NoProfile -NonInteractive -Command \"[Console]::Error.Write(('x' * 1048576)); [Console]::Write('ok')\"";
    using (var p = Process.Start(si)!) {
      var r = BoundedProcessOutput.Read(p, 10000);
      Check(r.Completed && r.StdOut == "ok" && r.StdErr.Length == 1048576, "B03_parallel_drain");
    }
    Check(DeadlineFixture.Before(), "B04_expired_before_dispatch_no_write");
    Check(DeadlineFixture.Begun(), "B04_started_transaction_not_aborted");
    Check(WmiRegression.Run(), "B07_blocked_provider_does_not_block_poll_or_queue");
    return 0;
  }
}
'@
  [IO.File]::WriteAllText((Join-Path $tmp 'G5Runner.csproj'), $csproj, $utf8)
  Copy-Item -LiteralPath $policyPath -Destination (Join-Path $tmp 'OwnedLifecyclePolicy.cs')
  [IO.File]::WriteAllText((Join-Path $tmp 'BoundedProcessOutput.cs'), $bpo, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'BoundedPipeLine.cs'), $pipe, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'DeadlineFixture.cs'), $deadlineCs, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'CacheRegression.cs'), $cacheCs, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'CaptureRegression.cs'), $captureCs, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'WmiRegression.cs'), $wmiCs, $utf8)
  [IO.File]::WriteAllText((Join-Path $tmp 'Program.cs'), $program, $utf8)
  $cache=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget\packages'}
  $cfg=Join-Path $tmp 'NuGet.Config'
  $escaped=[Security.SecurityElement]::Escape($cache)
  [IO.File]::WriteAllText($cfg, "<configuration><packageSources><clear/><add key=`"local`" value=`"$escaped`"/></packageSources></configuration>", $utf8)
  $buildOut=(& dotnet build (Join-Path $tmp 'G5Runner.csproj') -c Release --nologo -p:NuGetAudit=false -p:UseSharedCompilation=false 2>&1 | Out-String)
  if ($LASTEXITCODE -ne 0) { throw "G5 .NET 8 runner build failed ($LASTEXITCODE): $buildOut" }
  $runnerExe=Join-Path $tmp 'bin\Release\net8.0\G5Runner.exe'
  $out=(& $runnerExe $procPath 2>&1 | Out-String)
  if ($LASTEXITCODE -ne 0) { throw "G5 .NET 8 runner failed ($LASTEXITCODE): $out" }
  $passed=@([regex]::Matches($out,'(?m)^CS_PASS (\S+)\r?$') | ForEach-Object { $_.Groups[1].Value })
  if ($passed.Count -ne 12) { throw "G5 .NET 8 runner expected 12 passes, got $($passed.Count): $out" }
  foreach ($n in $passed) { Check $true $n }
 } finally {
  Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
 }
}

$iss=Get-Content -LiteralPath (Join-Path (Split-Path -Parent $root) '打包\MaxTool-0.72.iss') -Raw -Encoding UTF8
Check ($iss -notmatch 'taskkill.exe|logman stop|function InitializeSetup|powershell\.exe') A05_no_early_global_kill
Check ($iss -match 'function PrepareToInstall' -and $iss -match 'CurUninstallStep = usUninstall') A05_confirm_stage
Check ($iss -match '(?s)procedure InstallRtssSelected;.*?finally\s+if RunLifecycle\(''RtssRestore''') A06_failure_restores
Check ($daemon -match 'Enumerable.Range\(0, 4\)' -and $daemon -match 'Monitor.TryEnter\(_pipeMutationGate\)' -and $daemon -match 'Monitor.TryEnter\(_pipeStatusGate\)' -and $daemon -match 'Monitor.TryEnter\(_hwLock\)') B04_bounded_slots
Check ($sys -match '(?s)Task.Run\(\(\) =>\s*\{\s*try \{ RefreshBatteryWmiFastLocked\(generation\)' -and $sys -match 'generation != _wmiBatteryGeneration' -and $sys -match 'generation != _wmiBrightnessGeneration' -and $sys -match 'batteryFresh') B07_async_publish_age_and_epoch
$per=Code 'PeripheralBatteryService.cs'
$app=Code 'app.js'
$b05Cache = ($per -match 'if \(refresh && now -' -and $sys -match 'GetSnapshotAndTriggerBackgroundRefresh\(out long peripheralGeneration, refresh: false\)' -and $sys -match 'PeripheralBatteryGeneration = peripheralGeneration;' -and $per -match 'if \(request >= _publishedSequence\)' -and $per -match '_publishedSequence = Interlocked.Increment\(ref _requestSequence\)' -and $per -match 'now - _lastSuccessfulRefreshMs > 2L \* RefreshIntervalMs')
$bridge=Code 'WebUiBridge.cs'
$b05Chain = ($bridge -match 'RefreshPeripheralBatteriesNow\(out long generation, background\)' -and $bridge -match 'peripheralBatteryGeneration = generation' -and $app -match 'generation >= r_peripheralGeneration')
$poll=Part $app 'let r_periPulseBusy = false;' 'r_startupRetry.addEventListener'
$b05Visible = ($poll -match '!r_mayPaintTelemetry\(\)' -and $poll -match 'performance\.now\(\) - r_periPulseLast < 25000' -and $poll -match 'data-peri-badge' -and $poll -match 'rect\.width > 0 && rect\.height > 0' -and $poll -match 'if \(!badge\) return;' -and $poll -match 'refreshPeripheralBatteries", \{background: true\}')
$node=(Get-Command node -ErrorAction Stop).Source
$jsPath=Join-Path $root 'src\MaxTool.App\WebUI\app.js'
$probe = 'const fs=require("node:fs"),vm=require("node:vm"),assert=require("node:assert/strict");const s=fs.readFileSync(process.argv[process.argv.length-1],"utf8"),a=s.indexOf("  let r_peripheralGeneration ="),b=s.indexOf("  function r_renderPeripheralCardBody",a);assert(a>=0&&b>a);const read=vm.runInNewContext(s.slice(a,b)+"\nr_peripheralItems",{}),row=(g,t)=>({peripheralBatteryGeneration:g,peripheralBatteries:[{tag:t}]});assert.equal(read(row(3,"fresh"))[0].tag,"fresh");assert.equal(read(row(2,"stale"))[0].tag,"fresh");assert.equal(read({peripheralBatteryGeneration:4,peripheralBatteries:[]}).length,0);assert.equal(read(row(3,"old resurrect")).length,0);assert.equal(read({peripheralBatteries:[{tag:"unversioned"}]}).length,0);'
$probe | & $node - $jsPath
$b05Generation=($LASTEXITCODE -eq 0)
Write-Host "B05 details cacheOnly=$b05Cache chain=$b05Chain visible=$b05Visible generation=$b05Generation"
Check ($b05Cache -and $b05Chain -and $b05Visible -and $b05Generation) B05_consumer_required
$cr=Code 'StartupGuard.cs'
Check ($cr -match 'RecentCrashes.TryGetValue' -and $cr -match 'if \(duplicate\) return' -and $cr -match 'count & \(count - 1\)') B06_fingerprint_and_bounded_log
$manifest=Get-Content -LiteralPath (Join-Path (Split-Path -Parent $root) '打包\installer-manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$name='MaxTool-0.69-Setup-1230-0000.exe';$sha='a'*64;$nl=[Environment]::NewLine
$identity="Audit installer identity: $name sha256=$sha"
$op=$identity+$nl+(($manifest.components | % {"OP download OK: $($_.slot) via fake"+$nl+"OP installed: $($_.slot) $($_.version) -> fake"}) -join $nl)
$rtss=@($identity,"RTSS $($manifest.rtss.version) silent install returned 0.","RTSS verified package SHA256: $($manifest.rtss.sha256)","RTSS installed executable version: $($manifest.rtss.installedFileVersion)",'RTSS original running state restored or did not require restart.') -join $nl
Check ((Test-InstallEvidence $op $rtss $manifest $name $sha).ok) F03_complete_identity
$one=$manifest.components[0]
$dup=$identity+$nl+(("OP download OK: $($one.slot) via fake"+$nl+"OP installed: $($one.slot) $($one.version) -> fake"+$nl)*5)
Check (!(Test-InstallEvidence $dup $rtss $manifest $name $sha).ok) F03_duplicate_component
Check (!(Test-InstallEvidence $op 'Installation process succeeded' $manifest $name $sha).ok) F03_generic_success_rejected
Check (!(Test-InstallEvidence ($op.Replace($sha,'b'*64)) $rtss $manifest $name $sha).ok) F03_wrong_package
Check (Test-OnlineReleaseHtml "<a class='btn download' href='$name'>Download</a><b>$sha</b>" 200 $name $sha) F04_valid_download
Check (!(Test-OnlineReleaseHtml "<a class='btn' href='old.exe'>Download</a><!-- $name $sha -->" 200 $name $sha)) F04_hidden_comment_wrong_href
Check (!(Test-OnlineReleaseHtml "<a class='btn' href='$name'>Download</a><b>$sha</b>" 503 $name $sha)) F04_http_error
Check (!(Test-OnlineReleaseHtml "<a class='btn' href='$name'>Download</a>" 200 $name $sha)) F04_missing_hash
Check ($daemon -match 'requestDeadlineTick' -and $daemon -match 'if \(!Fresh\(\)\)' -and $daemon -match 'direct && !Monitor.TryEnter\(_hwLock\)') B04_admission_before_write

Write-Host "G5 fixture total=$checks"

