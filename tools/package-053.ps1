#requires -Version 5.1
# Technical qualification only. No install, driver setup, download or existing-output cleanup.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$OfflineSource,
    [string]$Iscc
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$feed = (Get-Item -LiteralPath $OfflineSource).FullName
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if ($env:OS -ne 'Windows_NT' -or ![Environment]::Is64BitProcess) { throw 'Use Windows x64 PowerShell.' }
if (!(Test-Path -LiteralPath $feed -PathType Container) -or $feed.StartsWith('\\')) { throw 'Local NuGet feed required.' }
if ($out.StartsWith('\\') -or $out.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or
    $out.StartsWith($feed+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $out)) {
    throw 'Destination must be a new local directory outside the source and feed.'
}
$dotnet = (Get-Command dotnet.exe -CommandType Application).Source
if ($Iscc) {
    $Iscc = (Get-Item -LiteralPath $Iscc).FullName
    if ([IO.Path]::GetFileName($Iscc) -ne 'ISCC.exe') { throw 'Expected the Inno Setup compiler (ISCC.exe).' }
}
New-Item -ItemType Directory -Path $out | Out-Null
$utf8 = New-Object Text.UTF8Encoding($false)
$log = Join-Path $out 'build.log'
$payload = Join-Path $out 'payload'
$contracts = Join-Path $out 'contracts'
$tmp = Join-Path $out 'tmp'
[void][IO.Directory]::CreateDirectory($tmp)
function Log([string]$line) {
    $line = $line.Replace($root,'<repo>').Replace($out,'<output>').Replace($feed,'<feed>')
    if ($Iscc) { $line = $line.Replace($Iscc,'<ISCC.exe>') }
    $line = $line.Replace($env:USERPROFILE,'<profile>')
    [IO.File]::AppendAllText($log,$line + [Environment]::NewLine,$utf8)
    Write-Host $line
}
function Run([string]$tool, [string[]]$tokens) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $tool
    $start.WorkingDirectory = $root
    $start.Arguments = ($tokens | ForEach-Object {
        if ($_ -match '["\r\n]' -or $_.EndsWith('\')) { throw 'Invalid argument.' }
        '"' + $_ + '"'
    }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    $vars = @{
        TEMP=$tmp; TMP=$tmp; DOTNET_CLI_HOME="$out\cli"; NUGET_PACKAGES="$out\packages";
        NUGET_HTTP_CACHE_PATH="$out\http"; NUGET_SCRATCH="$out\nuget-temp";
        DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_NOLOGO='1'; DOTNET_CLI_UI_LANGUAGE='en-US';
        DOTNET_GENERATE_ASPNET_CERTIFICATE='false'; DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1';
        MSBUILDDISABLENODEREUSE='1'; DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
    }
    foreach ($item in $vars.GetEnumerator()) { $start.EnvironmentVariables[$item.Key] = $item.Value }
    Log ('RUN "' + $tool + '" ' + $start.Arguments)
    $p = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        $p.WaitForExit()
        Log ('STDOUT:' + [Environment]::NewLine + $stdout.GetAwaiter().GetResult())
        Log ('STDERR:' + [Environment]::NewLine + $stderr.GetAwaiter().GetResult())
        Log "EXIT $($p.ExitCode)"
        if ($p.ExitCode -ne 0) { throw "Step failed: $([IO.Path]::GetFileName($tool))" }
    } finally { $p.Dispose() }
}
function Hash([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function CheckPayload {
    $pins = @{
        'COPYING'      = 'DC626520DCD53A22F727AF3EE42C770E56C97A64FE3ADB063799D8AB032FE551'
        'IntelMSR.bin' = '344CB99053883E42876AC3194FB0336B0C00795E78C46DD651F8B75625F17E78'
        'LpcIO.bin'    = 'B3896A1CAB0D808FCA31FE2EBCAE045D59DAC690DA87B17C858BB8DA357EB45E'
        'RyzenSMU.bin' = '301D9CA397108E09F31BFBD5AC4C9BB4F352A5DE68532C32DB3BA7DDCDE93450'
    }
    $retired = @(
        'F10AAF91D234912B469393A64996C93AC13A4F29845317B36F0F4A86E4780457',
        '8BE647CEDE3A992DE2521EB631904499426B21C8A18DC40CBE8578030BEBC65D',
        'A6EAACFC55D055B0BDB39BCD0D47B88CDC3FA999692A9CC5E1607B7E32A45BAF'
    )
    foreach ($name in @('MaxTool.dll','MaxTool.Core.dll')) {
        $version = [Reflection.AssemblyName]::GetAssemblyName("$payload\$name").Version
        if ($version.ToString() -ne '0.5.3.0') { throw "$name version: $version" }
        Log "$name version $version SHA256 $(Hash "$payload\$name")"
    }
    foreach ($name in @('MaxTool.exe','coreclr.dll','hostfxr.dll','WebView2Loader.dll','WebUI\index.html',
                        'LICENSE','THIRD-PARTY-NOTICES.txt','COPYING')) {
        if (!(Test-Path -LiteralPath "$payload\$name" -PathType Leaf)) { throw "Missing $name" }
    }
    $files = Get-ChildItem -LiteralPath $payload -File -Recurse -Force
    $rows = foreach ($file in $files) {
        $rel = $file.FullName.Substring($payload.Length+1)
        if ($rel -match '(?i)\.(sys|pdb|m3bak|bak.*|log|dmp|tmp|user)$|(^|\\)(thirdparty|\.git|NuGet|WebView2|Migrations)\\') {
            throw "Unexpected payload file: $rel"
        }
        $hash = Hash $file.FullName
        if ($retired -contains $hash) { throw "Found retired data: $rel" }
        if ($rel.StartsWith('Assets\PawnIO\',[StringComparison]::OrdinalIgnoreCase)) {
            if ($pins[$file.Name] -ne $hash) { throw "Unexpected PawnIO file: $rel" }
            $pins.Remove($file.Name)
        }
        if ($rel.StartsWith('WebUI\',[StringComparison]::OrdinalIgnoreCase)) {
            if ((Hash "$root\src\MaxTool.App\$rel") -ne $hash) { throw "Stale WebUI file: $rel" }
        }
        [pscustomobject]@{path=$rel.Replace('\','/'); size=$file.Length; sha256=$hash}
    }
    if ($pins.Count) { throw 'Missing PawnIO files.' }
    $webFiles = @(Get-ChildItem -LiteralPath "$root\src\MaxTool.App\WebUI" -File -Recurse -Force)
    if (@($rows | Where-Object path -like 'WebUI/*').Count -ne $webFiles.Count) { throw 'WebUI file count mismatch.' }
    Log "Verified $($rows.Count) payload files, 4 PawnIO hashes and $($webFiles.Count) WebUI hashes."
    [IO.File]::WriteAllText("$out\payload-manifest.json",($rows | Sort-Object path | ConvertTo-Json),$utf8)
    return $rows
}
try {
    $escaped = [Security.SecurityElement]::Escape($feed)
    # A hierarchical NuGet cache can also be consumed as a read-only fallback, avoiding a
    # second extraction of the Windows runtime. New package material stays under $out.
    $config = "<configuration><packageSources><clear/><add key='local' value='$escaped'/></packageSources>" +
              "<fallbackPackageFolders><clear/><add key='local' value='$escaped'/></fallbackPackageFolders></configuration>"
    [IO.File]::WriteAllText("$out\NuGet.Config",$config,$utf8)
    $base = @('-c','Release','--nologo','--disable-build-servers','-p:UseSharedCompilation=false',
              '-p:NuGetAudit=false',"-p:RestoreConfigFile=$out\NuGet.Config",'-p:UseArtifactsOutput=true')
    $app = @('src\MaxTool.App\MaxTool.App.csproj','-r','win-x64','--self-contained','true',
             "-p:ArtifactsPath=$out\app-build",'-p:DebugType=none','-p:DebugSymbols=false') + $base
    Run $dotnet @('--version')
    Run $dotnet (@('build') + $app)
    Run $dotnet (@('publish') + $app + @('--no-build','--no-restore','-o',$payload))
    foreach ($notice in @('LICENSE','THIRD-PARTY-NOTICES.txt','src\MaxTool.App\Assets\PawnIO\COPYING')) {
        [IO.File]::Copy("$root\$notice",(Join-Path $payload ([IO.Path]::GetFileName($notice))),$false)
    }
    $manifest = CheckPayload
    Run "$payload\MaxTool.exe" @('--verify-fusion-logic')
    Run "$payload\MaxTool.exe" @('--startup-check')
    Run $dotnet (@('build','tests\MaxTool.CpuContracts\MaxTool.CpuContracts.csproj',"-p:MaxToolOutput=$payload",
                 "-p:ArtifactsPath=$out\test-build",'-o',$contracts) + $base)
    if ((Hash "$contracts\MaxTool.Core.dll") -ne (Hash "$payload\MaxTool.Core.dll")) { throw 'CPU test DLL mismatch.' }
    Run $dotnet @("$contracts\MaxTool.CpuContracts.dll")
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipPath = Join-Path $out 'MaxTool-0.53-win-x64.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,$zipPath,[IO.Compression.CompressionLevel]::Fastest,$false)
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        if ($manifest.Count -ne $zip.Entries.Count) { throw 'Portable file count mismatch.' }
        foreach ($row in $manifest) {
            $entry = $zip.GetEntry($row.path)
            if (!$entry -or $entry.Length -ne $row.size) { throw "Portable entry mismatch: $($row.path)" }
            $data = $entry.Open()
            try {
                if ((Get-FileHash -Algorithm SHA256 -InputStream $data).Hash -ne $row.sha256) {
                    throw "Portable hash mismatch: $($row.path)"
                }
            } finally { $data.Dispose() }
        }
    } finally { $zip.Dispose() }
    Log "Portable ZIP $((Get-Item -LiteralPath $zipPath).Length) bytes; SHA256 $(Hash $zipPath)"
    if ($Iscc) {
        Run $Iscc @('/Q',"/O$out","/DPayloadRoot=$payload","/DAppIcon=$root\src\MaxTool.App\Assets\app.ico",
                     "$PSScriptRoot\setup-053.iss")
        $setup = Join-Path $out 'MaxTool-0.53-Setup.exe'
        Log "Inno installer $((Get-Item -LiteralPath $setup).Length) bytes; SHA256 $(Hash $setup)"
    } else { Log 'Installer not compiled: no -Iscc option.' }
    Log 'PASS: isolated qualification only; no installation, driver operation or release approval.'
} catch {
    Log "FAIL: $($_.Exception.Message)"
    throw
}
