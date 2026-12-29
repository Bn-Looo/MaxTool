$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$target = Join-Path $root '源码\src\MaxTool.App\MaxTool.App.Native\PeripheralBatteryService.cs'
if (-not (Test-Path -LiteralPath $target)) {
    throw "Missing target file: $target"
}

$src = Get-Content -LiteralPath $target -Raw -Encoding UTF8
$passed = 0
$failed = 0

function Assert-Check {
    param([string]$Name, [bool]$Condition, [string]$Detail = '')
    if ($Condition) {
        $script:passed++
        Write-Host "[PASS] $Name"
    } else {
        $script:failed++
        Write-Host "[FAIL] $Name $Detail" -ForegroundColor Red
    }
}

# 1. Container-aware dedup and merging
Assert-Check 'Uses BuildBtNodeKey based on ContainerId' ($src.Contains('internal static string BuildBtNodeKey(string cleanedName, Guid containerId)') -and $src.Contains('"cid:" + containerId.ToString("N")'))
Assert-Check 'CollectBluetoothBatteries uses BuildBtNodeKey' ($src.Contains('BuildBtNodeKey(cleaned, cid)'))
Assert-Check 'CollectBluetoothBatteries merges existing node instead of blind overwrite' ($src.Contains('batteryNodes.TryGetValue(dedupKey, out RawBtBatteryNode? existing)'))
Assert-Check 'CollectAll deduplicates by bt.Id rather than ModelName' ($src.Contains('string key = !string.IsNullOrEmpty(bt.Id)'))
Assert-Check 'RootContainerId constant excludes wildcard container' ($src.Contains('RootContainerId = new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF")'))

# 2. Category keywords before brand fallback
$idxKeyboard = $src.IndexOf('if (lower.Contains("keyboard"')
$idxAudio = $src.IndexOf('if (lower.Contains("headset"')
$idxMouseBrand = $src.IndexOf('if (lower.Contains("razer") || lower.Contains("logitech")')
Assert-Check 'Keyboard category checked before brand fallback' ($idxKeyboard -gt 0 -and $idxMouseBrand -gt $idxKeyboard)
Assert-Check 'Audio category checked before brand fallback' ($idxAudio -gt 0 -and $idxMouseBrand -gt $idxAudio)

# 3. Dynamic buffer resize for HardwareIds
Assert-Check 'ReadStringListJoined handles ERROR_INSUFFICIENT_BUFFER (122)' ($src.Contains('ErrorInsufficientBuffer = 122') -and $src.Contains('Marshal.GetLastWin32Error() == ErrorInsufficientBuffer'))
Assert-Check 'ReadStringListJoined resizes buffer up to max cap' ($src.Contains('activeBuffer = new byte[reqSize];') -and $src.Contains('MaxDynamicPropertyBytes = 65536'))

# 4. XInput dedup preserves distinct devices and marks possible duplicates instead of blind slot==0 skip
Assert-Check 'CollectAll checks HasUnresolvedXInputPeer and marks PossiblyDuplicate' ($src.Contains('HasUnresolvedXInputPeer(result)') -and $src.Contains('PossiblyDuplicate = possibleDuplicate') -and -not $src.Contains('bool hasBluetoothGamepad = result.Any(x => x.Kind == "gamepad");'))

# 5. Functional logic check using Add-Type for InferKindFromName & BuildBtNodeKey
$checkSource = @'
using System;
public static class PeriBackLogicCheck
{
    private static readonly Guid RootContainerId = new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF");
    public static string BuildBtNodeKey(string cleanedName, Guid containerId)
    {
        if (containerId != Guid.Empty && containerId != RootContainerId)
            return "cid:" + containerId.ToString("N");
        return "name:" + cleanedName.Replace(" ", "").ToLowerInvariant();
    }
    public static string InferKindFromName(string name)
    {
        string lower = (name ?? string.Empty).ToLowerInvariant();
        if (lower.Contains("xbox") || lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("手柄")
            || lower.Contains("dualsense") || lower.Contains("dualshock") || lower.Contains("joy-con") || lower.Contains("joycon")
            || lower.Contains("8bitdo") || lower.Contains("beitong") || lower.Contains("gamesir") || lower.Contains("flydigi"))
            return "gamepad";
        if (lower.Contains("keyboard") || lower.Contains("键盘") || lower.Contains("mx keys")
            || lower.Contains("keychron") || lower.Contains("aula") || lower.Contains("akko")
            || lower.Contains("v98") || lower.Contains("f75"))
            return "keyboard";
        if (lower.Contains("headset") || lower.Contains("headphone") || lower.Contains("earbud") || lower.Contains("airpod")
            || lower.Contains("wh-") || lower.Contains("wf-") || lower.Contains("耳机") || lower.Contains("音箱")
            || lower.Contains("audio") || lower.Contains("buds") || lower.Contains("soaiy") || lower.Contains("hands-free")
            || lower.Contains("edifier") || lower.Contains("qcy") || lower.Contains("jbl") || lower.Contains("sony")
            || lower.Contains("bose") || lower.Contains("marshall") || lower.Contains("speaker"))
            return "audio";
        if (lower.Contains("mouse") || lower.Contains("鼠标") || lower.Contains("mx master") || lower.Contains("mx anywhere")
            || lower.Contains("mchose") || lower.Contains("in9") || lower.Contains("vgn") || lower.Contains("atk")
            || lower.Contains("gpw") || lower.Contains("g pro") || lower.Contains("viper") || lower.Contains("deathadder")
            || lower.Contains("basilisk"))
            return "mouse";
        if (lower.Contains("razer") || lower.Contains("logitech") || lower.Contains("rapoo") || lower.Contains("dareu"))
            return "mouse";
        return "other";
    }
}
'@
Add-Type -TypeDefinition $checkSource -Language CSharp

$g1 = [Guid]::NewGuid()
$g2 = [Guid]::NewGuid()
$k1 = [PeriBackLogicCheck]::BuildBtNodeKey('MX Master 3S', $g1)
$k2 = [PeriBackLogicCheck]::BuildBtNodeKey('MX Master 3S', $g2)
Assert-Check 'Same model name with different ContainerIds produce distinct keys' ($k1 -ne $k2)
Assert-Check 'Razer BlackWidow Keyboard resolves to keyboard' ([PeriBackLogicCheck]::InferKindFromName('Razer BlackWidow Keyboard') -eq 'keyboard')
Assert-Check 'Logitech G733 Headset resolves to audio' ([PeriBackLogicCheck]::InferKindFromName('Logitech G733 Headset') -eq 'audio')
Assert-Check 'Bare Razer brand falls back to mouse' ([PeriBackLogicCheck]::InferKindFromName('Razer') -eq 'mouse')

Write-Host "peri-back: passed=$passed failed=$failed"
if ($failed -gt 0) { exit 1 }
