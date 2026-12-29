using System;
using MaxTool.App.Native;

internal static class CoreRewriteBatch23Checks
{
    public static void Run(Action<bool, string> verify)
    {
        verify(ViGEmVirtualGamepad.IoctlPluginTarget == 0x2AA004u &&
               ViGEmVirtualGamepad.IoctlUnplugTarget == 0x2AA008u &&
               ViGEmVirtualGamepad.IoctlCheckVersion == 0x2AA00Cu &&
               ViGEmVirtualGamepad.IoctlWaitDeviceReady == 0x2AA010u &&
               ViGEmVirtualGamepad.IoctlXusbSubmitReport == 0x2AA808u &&
               ViGEmVirtualGamepad.IoctlXusbGetUserIndex == 0x2AE81Cu,
            "ViGEmBus IOCTL codes keep the documented values.");

        var neutral = ViGEmVirtualGamepad.BuildDs4ReportFromXInput(
            default, passthroughButtons: false, 0, 0, 0, 0, 0, 0, timestamp: 1234);
        verify(neutral.ThumbLX == 128 && neutral.ThumbLY == 128 &&
               neutral.ThumbRX == 128 && neutral.ThumbRY == 128 &&
               neutral.Buttons == 0x08 && neutral.TriggerL == 0 && neutral.TriggerR == 0 &&
               neutral.Timestamp == 1234 && neutral.Battery == 0x0B && neutral.BatteryPower == 0x1B &&
               neutral.Reserved1.Length == 5 && neutral.Reserved2.Length == 2 &&
               neutral.TouchPacketsN == 0 && neutral.TouchAndPadding.Length == 30,
            "A non-passthrough DS4 report stays centered with neutral buttons and fixed array sizes.");

        var active = ViGEmVirtualGamepad.BuildDs4ReportFromXInput(
            new XInputGamepad
            {
                sThumbLX = 0, sThumbLY = 0, sThumbRX = -32768, sThumbRY = 32767,
                bLeftTrigger = 40, bRightTrigger = 30,
                wButtons = 0x0001 | 0x0008 | 0x1000 | 0x0200
            },
            passthroughButtons: true, 0, 0, 0, 0, 0, 0, timestamp: 7);
        verify(active.ThumbLX == 128 && active.ThumbLY == 127 &&
               active.ThumbRX == 0 && active.ThumbRY == 0 &&
               active.TriggerL == 40 && active.TriggerR == 30 &&
               active.Buttons == (0x01 | 0x20 | 0x200 | 0x400),
            "Passthrough maps sticks, triggers and face buttons onto DS4 bits.");

        static ushort ButtonsFor(ushort xbox) =>
            ViGEmVirtualGamepad.BuildDs4ReportFromXInput(
                new XInputGamepad { wButtons = xbox }, true, 0, 0, 0, 0, 0, 0, 0).Buttons;

        verify(ButtonsFor(0x0001) == 0 && ButtonsFor(0x0008) == 2 &&
               ButtonsFor(0x0002) == 4 && ButtonsFor(0x0004) == 6 &&
               ButtonsFor(0x0001 | 0x0004) == 7 &&
               ButtonsFor(0x0001 | 0x0002) == 8 &&
               ButtonsFor(0x0002 | 0x0008) == 3,
            "The XInput D-pad bits translate to the DS4 hat values.");

        var imu = ViGEmVirtualGamepad.BuildDs4ReportFromXInput(
            default, passthroughButtons: false, 1.5, -2.0, 3000, 1.0, -1.0, 10.0, 0);
        verify(imu.GyroX == 24 && imu.GyroY == -32 && imu.GyroZ == short.MaxValue &&
               imu.AccelX == 8192 && imu.AccelY == -8192 && imu.AccelZ == short.MaxValue,
            "Gyro and accelerometer values scale and saturate at the DS4 sensor range.");

        using var pad = new ViGEmVirtualGamepad();
        verify(!pad.IsConnected && !pad.IsDualShock4Mode &&
               pad.AssignedUserIndex is null && pad.LastError.Length == 0,
            "A fresh virtual pad reports disconnected with no stale slot or error.");
        pad.Disconnect();
        pad.Dispose();
        pad.Dispose();
        verify(!pad.SubmitReport(default) && !pad.SubmitDs4ReportEx(default),
            "Submitting on a disconnected pad is rejected without throwing.");
        // ViGEmBus v1.22.0 sdk pin cb8c9f47870fcf661be22f38f354eb96e2123e88, BusShared.h:53,57,69. Independent expected ABI; see G6 proof.
        verify(ViGEmVirtualGamepad.IoctlDs4SubmitReportEx == 0x2AA80Cu,
            $"DS4 extended submit IOCTL v1.22.0 pinned SDK reference 0x2AA80C (actual=0x{ViGEmVirtualGamepad.IoctlDs4SubmitReportEx:X}).");
    }
}
