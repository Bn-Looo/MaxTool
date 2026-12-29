using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct ViGEmDs4ReportEx
{
	public byte ThumbLX;

	public byte ThumbLY;

	public byte ThumbRX;

	public byte ThumbRY;

	public ushort Buttons;

	public byte Special;

	public byte TriggerL;

	public byte TriggerR;

	public ushort Timestamp;

	public byte Battery;

	public short GyroX;

	public short GyroY;

	public short GyroZ;

	public short AccelX;

	public short AccelY;

	public short AccelZ;

	[MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)]
	public byte[] Reserved1;

	public byte BatteryPower;

	[MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
	public byte[] Reserved2;

	public byte TouchPacketsN;

	[MarshalAs(UnmanagedType.ByValArray, SizeConst = 30)]
	public byte[] TouchAndPadding;
}
