using System;

namespace MaxTool.App.Native;

public sealed record BatteryChargeLimitStatus(bool Supported, string Backend, string DeviceLabel, int MinPercent, int MaxPercent, int StepPercent, bool FixedThresholdOnly, int FixedThresholdPercent, bool Enabled, int TargetPercent, string? Message, int? HardwareReadbackPercent = null, int? LastKnownHardwareReadbackPercent = null, DateTime? LastKnownHardwareReadbackAtUtc = null);
