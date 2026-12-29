using System.Linq;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch16Checks
{
    public static void Run(Action<bool, string> verify)
    {
        CatalogMatchChecks(verify);
        CatalogReportChecks(verify);
    }

    private static void CatalogMatchChecks(Action<bool, string> verify)
    {
        verify(GpdBoardHardwareCatalog.AllSpecs.Count == 12,
            "Board catalog still exposes all twelve GPD profiles.");
        verify(GpdBoardHardwareCatalog.AllSpecs.All(s => s.ControlLevel == GpdEcControlLevel.VerifiedReadWrite),
            "Every catalog profile stays in the verified read/write tier.");

        var max3 = GpdBoardHardwareCatalog.Match("GPD", "GPD WIN Max 3", "G1638-01");
        verify(max3 is { ModelId: "gpd-g1638", LpcIoSlot: 1, AddrPort: 0x4E, DataPort: 0x4F,
                ManualEnableReg: 0x047A, RpmReg: 0x0478, PwmWriteReg: 0x047A, PwmMax: 244,
                DualFan: true, HasWm2PwmCtrRegs: false, EcFamily: GpdEcFamily.Win5DualFan },
            "G1638-01 matches the Win Max 3 profile including its verified EC registers.");
        verify(GpdBoardHardwareCatalog.Match("gpd", "win max 3", "g1638-01")?.ModelId == "gpd-g1638",
            "Board matching ignores casing.");

        var max2 = GpdBoardHardwareCatalog.Match("GPD", "WIN MAX 2", "G1619-05");
        verify(max2 is { ModelId: "gpd-win-max-2", PwmMax: 184, ManualEnableReg: 0x0275, RpmReg: 0x0218,
                PwmWriteReg: 0x1809, HasWm2PwmCtrRegs: true, EcFamily: GpdEcFamily.WinMax2 },
            "Win Max 2 profile keeps its WM2 register layout and 184 PWM ceiling.");

        var win4Refreshed = GpdBoardHardwareCatalog.Match("GPD", "Win 4", "G1618-04", "Ver.1.0");
        verify(win4Refreshed is { ModelId: "gpd-win-4-7840u", LpcIoSlot: 1, AddrPort: 0x4E, PwmMax: 184 },
            "Win 4 with a Ver revision selects the 7840U profile.");
        var ambiguous = GpdBoardHardwareCatalog.Match("GPD", "Win 4", "G1618-04", "Default string");
        verify(ambiguous is null, "Ambiguous Win 4 revision must not grant EC writes.");
        var win4Legacy = GpdBoardHardwareCatalog.Match("GPD", "Win 4 6800U", "G1618-04", "Default string");
        verify(win4Legacy is { ModelId: "gpd-win-4-6800u", LpcIoSlot: 0, AddrPort: 0x2E, DataPort: 0x2F,
                ManualEnableReg: 0xC311, RpmReg: 0xC880, PwmWriteReg: 0xC311, PwmMax: 127,
                EcFamily: GpdEcFamily.Win4_6800U, DualFan: false },
            "Win 4 without a Ver revision keeps the 6800U profile and its 0x2E slot.");

        var mini = GpdBoardHardwareCatalog.Match("GPD", "Win Mini", "G1617-02");
        verify(mini is { ModelId: "gpd-win-mini", DualFan: false, EcFamily: GpdEcFamily.WinMiniSingleFan, PwmMax: 244 },
            "Win Mini matches through its second board revision token.");
        verify(GpdBoardHardwareCatalog.Match("Lenovo", "Legion Go", "B1801") is null,
            "A non-GPD board has no catalog match.");
        verify(GpdBoardHardwareCatalog.Match(" ", "", null) is null,
            "Blank board identity returns no profile.");

        verify(GpdBoardHardwareCatalog.ClassifyGpdControllerPid(0x0135).Contains("V1") &&
               GpdBoardHardwareCatalog.ClassifyGpdControllerPid(0x0137).Contains("V2") &&
               GpdBoardHardwareCatalog.ClassifyGpdControllerPid(0x2345) == "GPD HID (PID 0x2345)",
            "Controller generations map from PIDs, with an explicit fallback label.");
    }

    private static void CatalogReportChecks(Action<bool, string> verify)
    {
        var bare = new HardwareCompatProbeResult
        {
            AppVersion = "0.53.0",
            OsVersion = "Windows 11",
            DmiManufacturer = "GPD",
            DmiProductName = "GPD WIN Max 3",
            DmiBaseBoardProduct = "G1638-01"
        };
        string bareText = GpdBoardHardwareCatalog.FormatProbeReport(bare);
        verify(bareText.Contains("=== MaxTool 硬件只读适配探针报告 (Zero-Write Probe) ===") &&
               bareText.Contains("MaxTool 版本: v0.53.0 | OS: Windows 11") &&
               bareText.Contains("DMI 主板 / 版本 / BIOS: G1638-01 | Ver=-- | BIOS=--"),
            "Probe report keeps the version, OS and DMI headings.");
        verify(bareText.Contains("PawnIO & SMU: SvcStopped | PawnIO=Missing") &&
               bareText.Contains("EC 机型匹配: -- (--) | Level=Unsupported | Family=Unknown | ZeroWrite=True") &&
               bareText.Contains("GPD 手柄 HID (VID_2F24): 未检测到 (请确认手柄开关处于手柄模式)") &&
               bareText.Contains("陀螺仪 IMU: 未检测到") &&
               !bareText.Contains("EC 只读探测"),
            "A bare probe reports stopped service, empty EC snapshot and absent HID sensors.");

        var full = new HardwareCompatProbeResult
        {
            AppVersion = "0.53.0",
            OsVersion = "Windows 11",
            DmiManufacturer = "GPD",
            DmiBaseBoardVersion = "Ver.1.0",
            DmiBiosVersion = "BIOS-1",
            CpuName = "Ryzen AI Max+ 395",
            GpuName = "Radeon 8060S",
            HardwareServiceRunning = true,
            HardwareDaemonVersion = 7,
            SmuReady = true,
            HwStapmLimitWatts = 25.0,
            GyroSensorAvailable = true,
            GyroSensorDetail = "BMI160",
            GpdFirmwareX = "1.2",
            GpdFirmwareK = "3.4",
            EcProbe = new HardwareEcProbeSnapshot
            {
                Attempted = true,
                ReadSucceeded = true,
                ControlLevel = "VerifiedReadWrite",
                MatchedModelId = "gpd-g1638",
                MatchedModelName = "GPD WIN Max 3 (G1638-01)",
                EcFamily = "Win5DualFan",
                LpcIoSlot = 1,
                Ports = "0x2E/0x2F",
                SuperIoChipIdHex = "0x8586",
                ObservedRpm = 1234,
                RpmRawHex = "0x04D2",
                ManualEnableRegHex = "0x047A",
                ManualEnableValHex = "0x01",
                PwmWriteRegHex = "0x047A",
                PwmWriteValHex = "0x80",
                PwmWrite2ValHex = "0x80",
                Wm2PwmCtrHex = "0x00,0x01,0x02",
                PwmMax = 244,
                Note = "probe ok"
            },
            HidDevices = new List<GpdHidProbeEntry>
            {
                new()
                {
                    VidHex = "2F24",
                    PidHex = "0137",
                    ControllerGeneration = "GPD Controller V2",
                    UsagePageHex = "0x01",
                    UsageHex = "0x05",
                    InputReportLength = 64,
                    OutputReportLength = 64
                }
            }
        };
        string fullText = GpdBoardHardwareCatalog.FormatProbeReport(full);
        verify(fullText.Contains("PawnIO & SMU: SvcRunning (v7) | SMU=Ready | PM_SPL=25W"),
            "Running service reports daemon version, SMU readiness and SPL.");
        verify(fullText.Contains("EC 只读探测: ReadOk=True | Slot=1 (0x2E/0x2F) | ChipID=0x8586 | RPM=1234 (raw=0x04D2)"),
            "Attempted EC probe reports slot, chip, RPM and raw reading.");
        verify(fullText.Contains("Manual[0x047A]=0x01") && fullText.Contains(", PWM2=0x80") &&
               fullText.Contains("(Max=244) | WM2_CTR[1841..43]=0x00,0x01,0x02") &&
               fullText.Contains("EC 探针备注: probe ok"),
            "EC register snapshot keeps manual, PWM, second PWM and WM2 fields.");
        verify(fullText.Contains("  - 2F24:0137 [GPD Controller V2] UP=0x01 U=0x05 In=64B Out=64B") &&
               fullText.Contains("GPD V2 固件版本: X1.2 / K3.4"),
            "HID entries and GPD V2 firmware versions appear under the HID section.");
        verify(fullText.Contains("陀螺仪 IMU: 可用 (BMI160)") &&
               fullText.Contains("CPU / GPU: Ryzen AI Max+ 395 | Radeon 8060S"),
            "Full probe reports CPU/GPU and the available gyro sensor detail.");
    }
}