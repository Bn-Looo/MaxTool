using System;

namespace MaxTool.Core.Models;

public sealed class JoyConParsedReport
{
	public byte ReportId { get; init; }

	public byte Timer { get; init; }

	public int BatteryLevel { get; init; }

	public int BatteryPercent { get; init; }

	public bool Charging { get; init; }

	public JoyConButtons Buttons { get; init; }

	public int RawLeftX { get; init; }

	public int RawLeftY { get; init; }

	public int RawRightX { get; init; }

	public int RawRightY { get; init; }

	public JoyConImuSample[] ImuSamples { get; init; } = Array.Empty<JoyConImuSample>();

}
