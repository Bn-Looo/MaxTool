# Audit functions. Loading this file defines functions only; no live calls.
function New-SafeGateSourceCopy([string]$Source,[string]$Sandbox) {
    $sourceRoot = Get-Item -LiteralPath $Source -ErrorAction Stop
    $sandboxRoot = Get-Item -LiteralPath $Sandbox -ErrorAction Stop
    if (!$sourceRoot.PSIsContainer -or !$sandboxRoot.PSIsContainer -or
        ($sourceRoot.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        ($sandboxRoot.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected source or isolation directory" }
    $expectedParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ($sandboxRoot.Parent.FullName.TrimEnd('\') -ne $expectedParent -or $sandboxRoot.Name -notmatch '^MaxTool-quality-[0-9a-f]{32}$') {
        throw 'Quality gate copy requires a fresh private temporary directory.'
    }
    $copy = Join-Path $sandboxRoot.FullName '源码'
    if (Test-Path -LiteralPath $copy) { throw 'Quality gate source copy already exists.' }
    $skip = @('bin','obj','.git','.vs','thirdparty')
    function Copy-GateTree([string]$From,[string]$To) {
        [void](New-Item -ItemType Directory -Path $To)
        foreach ($item in (Get-ChildItem -LiteralPath $From -Force)) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $item.Name -in $skip) { continue }
            $dest=Join-Path $To $item.Name
            if ($item.PSIsContainer) { Copy-GateTree $item.FullName $dest }
            else { Copy-Item -LiteralPath $item.FullName -Destination $dest -ErrorAction Stop }
        }
    }
    Copy-GateTree $sourceRoot.FullName $copy
    # G2's pinned download metadata reads this first-party manifest. Never copy Setup/third-party payloads.
    $manifest = Join-Path $sourceRoot.Parent.FullName '打包\installer-manifest.json'
    if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw 'Missing first-party installer manifest for pinned-URL tests.' }
    $pack = Join-Path $sandboxRoot.FullName '打包'
    [void](New-Item -ItemType Directory -Path $pack)
    Copy-Item -LiteralPath $manifest -Destination (Join-Path $pack 'installer-manifest.json') -ErrorAction Stop
    return $copy
}

function Invoke-SafeDotNetGate([string]$Source, [string]$LogDirectory) {
    $jobs=@('EgpuNativeSafetyFixture','MaxTool.CompatibilityTests','MaxTool.CpuContracts','MaxTool.DgpuTelemetry065','MaxTool.IgpuFloatTelemetryChecks','MaxTool.PowerGuardContracts','WindowsPreferences','MaxTool.AuditFix069G2','MaxTool.HardwareAudit069')
    $dotnet=(Get-Command dotnet -ErrorAction Stop).Source
    $sandbox=Join-Path ([IO.Path]::GetTempPath()) ('MaxTool-quality-'+[Guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $sandbox)
    # Build only an independent copy, even when the gate was launched from official development sources.
    $Source = New-SafeGateSourceCopy -Source $Source -Sandbox $sandbox
    if(!$LogDirectory) { $LogDirectory=Join-Path $sandbox 'logs' } else { $LogDirectory = Join-Path $LogDirectory ('gate-' + [Guid]::NewGuid().ToString('N')) }
    [void](New-Item -ItemType Directory -Path $LogDirectory -Force)
    $cache=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget\packages'}
    if(!(Test-Path -LiteralPath $cache -PathType Container)) { throw 'Local NuGet cache unavailable (offline, no download).' }
    $xmlCache=[Security.SecurityElement]::Escape($cache)
    $cfg=Join-Path $sandbox 'NuGet.Config'
    '<configuration><packageSources><clear/><add key="existing-local-cache" value="'+$xmlCache+'"/></packageSources></configuration>' | Set-Content -LiteralPath $cfg -Encoding UTF8
    $envValues=@{DOTNET_CLI_HOME=(Join-Path $sandbox 'cli'); DOTNET_CLI_TELEMETRY_OPTOUT='1';DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1';MSBUILDDISABLENODEREUSE='1';DOTNET_PROCESSOR_COUNT='2';NUGET_PACKAGES=$cache;DOTNET_NOLOGO='1';DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1';MAXTOOL_DATA_ROOT=(Join-Path $sandbox 'data');LOCALAPPDATA=(Join-Path $sandbox 'Local');APPDATA=(Join-Path $sandbox 'Roaming')}
    $old=@{}
    foreach($k in $envValues.Keys) {$old[$k]=[Environment]::GetEnvironmentVariable($k,'Process');[Environment]::SetEnvironmentVariable($k,$envValues[$k],'Process')}
    foreach($k in @('MAXTOOL_DATA_ROOT','LOCALAPPDATA','APPDATA')) {[void](New-Item -ItemType Directory -Path $envValues[$k] -Force)}
    $opts=@('--nologo','-m:1','-p:UseSharedCompilation=false','-p:BuildInParallel=false','-p:NuGetAudit=false','-nr:false')
    $result=[Collections.Generic.List[object]]::new()
    function Run-SafeStage([string]$Label,[string[]]$CommandLine,[string]$Command=$dotnet) {
        $log=Join-Path $LogDirectory "$Label.log"
        # A child process exit is a gate; no success-keyword heuristic. All args fixed by whitelist.
        $exit=1
        try {
            $start=[Diagnostics.ProcessStartInfo]::new()
            $start.FileName=$Command
            $start.WorkingDirectory=$sandbox
            $start.UseShellExecute=$false
            $start.CreateNoWindow=$true
            $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
            # Quote arguments for Windows ProcessStartInfo, preserving trailing separators.
            $start.Arguments=($CommandLine | % { if ($_ -match '[\s"]') { '"' + ($_ -replace '(\\*)"', '$1$1\"' -replace '(\\+)$','$1$1') + '"' } else { $_ } }) -join ' '
            $proc=[Diagnostics.Process]::Start($start)
            try {
                $stdout=$proc.StandardOutput.ReadToEndAsync()
                $stderr=$proc.StandardError.ReadToEndAsync()
                if(!$proc.WaitForExit(240000)) {
                    # Clean only the actual child object launched by this stage, never by name.
                    try { if(!$proc.HasExited){$proc.Kill($true)} } catch { try { if(!$proc.HasExited){$proc.Kill()} }catch{} }
                    throw "Timed out on owned $Label child; remaining suite aborted."
                }
                if(![Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($stdout,$stderr),5000)){ throw "Output timeout; remaining suite aborted." }
                ($stdout.Result + [Environment]::NewLine + $stderr.Result) | Set-Content -LiteralPath $log -Encoding UTF8
                $exit=$proc.ExitCode
            } finally { $proc.Dispose() }
        } catch {
            $_.Exception.Message | Set-Content -LiteralPath $log -Encoding UTF8
            $result.Add([pscustomobject]@{label=$Label;exit=1;log=$log})
            throw
        }
        $result.Add([pscustomobject]@{label=$Label;exit=$exit;log=$log})
        return $exit
    }
    try {
        # Deliberately fail if an unknown test suite is added, never auto-run a new or "real" mode.
        $found=@(Get-ChildItem -LiteralPath (Join-Path $Source 'tests') -Recurse -Filter *.csproj -File | % BaseName)
        $unknown=@($found|?{$_ -notin $jobs})
        if($unknown.Count) { throw "Unclassified test projects: $($unknown -join ', ')" }
        foreach($name in $jobs) {
            $project=Join-Path $Source "tests\$name\$name.csproj"
            if(!(Test-Path -LiteralPath $project -PathType Leaf)) {$result.Add([pscustomobject]@{label=$name;exit=1;log='missing project'});continue}
            if((Run-SafeStage "restore-$name" (@('restore',$project,'--configfile',$cfg,'--disable-parallel')+$opts)) -ne 0){continue}
            if((Run-SafeStage "build-$name" (@('build',$project,'-c','Release','--no-restore')+$opts)) -ne 0){continue}
            $artifacts=@(Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $project) 'bin\Release') -Recurse -Filter "$name.dll" -File | ? { $_.Directory.Name -like 'net8*' })
            if($artifacts.Count -ne 1){$result.Add([pscustomobject]@{label=$name;exit=1;log='missing or ambiguous test output'});continue}
            $artifact=$artifacts[0].FullName
            if($name -eq 'EgpuNativeSafetyFixture'){
                $exe=[IO.Path]::ChangeExtension($artifact,'.exe')
                if(!(Test-Path -LiteralPath $exe)){$result.Add([pscustomobject]@{label=$name;exit=1;log='fixture apphost absent'});continue}
                [void](Run-SafeStage "run-$name" @() $exe)
            }else{[void](Run-SafeStage "run-$name" @($artifact))}
            if($name -eq 'WindowsPreferences'){
                foreach($mode in @('--verify-power-contracts','--verify-power-pair','--verify-modern-energy','--verify-r24-parity',
                    '--probe-private-appearance-hive','--verify-b02-private','--verify-b03-private-appearance','--verify-b05-private','--verify-b06-private','--verify-b07-private','--verify-b08-private','--verify-b09-private','--verify-machine-profile-private','--verify-b10-private','--verify-b11-private','--verify-b12-private','--verify-c01-private','--verify-c3-private','--verify-c02-private')){
                    [void](Run-SafeStage "run-WindowsPreferences$mode" @($artifact,$mode))
                }
            }
        }
    }catch{
        $result.Add([pscustomobject]@{label='gate';exit=1;log=$_.Exception.Message})
    }finally{
        foreach($k in $old.Keys){[Environment]::SetEnvironmentVariable($k,$old[$k],'Process')}
        # Clean temporary sandbox copy after gate finishes without deleting external logs.
        $logsInsideSandbox = $LogDirectory.StartsWith($sandbox, [StringComparison]::OrdinalIgnoreCase)
        if (!$logsInsideSandbox) {
            Remove-Item -LiteralPath $sandbox -Recurse -Force -ErrorAction SilentlyContinue
        } else {
            foreach ($sub in @('源码','打包','cli','data','Local','Roaming')) {
                $p = Join-Path $sandbox $sub
                if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue }
            }
        }
    }
    $result.ToArray()
}

function Test-InstallEvidence([string]$OpText,[string]$RtssText,$Manifest,[string]$PackageName,[string]$Sha) {
    $expected=@($Manifest.components | % slot)
    $identity='(?im)Audit installer identity: '+[regex]::Escape($PackageName)+' sha256='+[regex]::Escape($Sha)+'(?:\s|$)'
    $dl=@([regex]::Matches($OpText,'(?im)OP download OK: (\S+) via ')|%{$_.Groups[1].Value})
    $ins=@([regex]::Matches($OpText,'(?im)OP installed: (\S+) (\S+) -> ')|%{[pscustomobject]@{slot=$_.Groups[1].Value;version=$_.Groups[2].Value}})
    $detail=@()
    foreach($c in $Manifest.components){
        if(@($dl|?{$_ -ceq $c.slot}).Count -ne 1 -or @($ins|?{$_.slot -ceq $c.slot -and $_.version -ceq $c.version}).Count -ne 1){$detail+=$c.slot}
    }
    $opok=$expected.Count -eq 5 -and @($expected|sort -Unique).Count -eq 5 -and !$detail.Count -and $dl.Count -eq 5 -and $ins.Count -eq 5
    $rtssok=($RtssText -match ('RTSS '+[regex]::Escape([string]$Manifest.rtss.version)+' silent install returned 0\.')) -and
            ($RtssText -match ('RTSS verified package SHA256: '+[regex]::Escape([string]$Manifest.rtss.sha256)+'(?:\s|$)')) -and
            ($RtssText -match ('RTSS installed executable version: '+[regex]::Escape([string]$Manifest.rtss.installedFileVersion)+'(?:\s|$)')) -and
            ($RtssText -match 'RTSS original running state restored or did not require restart\.') -and
            ($RtssText -notmatch 'RTSS original running state recovery failed\.')
    $idok=($OpText -match $identity -and $RtssText -match $identity)
    return [pscustomobject]@{ok=($opok -and $rtssok -and $idok);OP=$opok;RTSS=$rtssok;Identity=$idok;Missing=($detail -join ',')}
}
function Test-OnlineReleaseHtml([string]$Content,[int]$StatusCode,[string]$PackageName,[string]$Sha) {
    try {
        if (-not ('MaxTool.Audit.ReleaseHtmlVerifier' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'ReleaseHtmlVerifier.cs') -ErrorAction Stop
        }
        return [MaxTool.Audit.ReleaseHtmlVerifier]::Verify($Content,$StatusCode,$PackageName,$Sha)
    } catch { return $false }
}
