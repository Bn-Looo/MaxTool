using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MaxTool.App.Services;

public sealed class HdrControlService
{
	public sealed record HdrDisplayState(string DisplayName, bool Supported, bool Enabled, bool IsPrimary, uint AdapterLowPart, int AdapterHighPart, uint TargetId, string? Error);

	public sealed record HdrToggleResult(bool Ok, bool Supported, bool Enabled, string DisplayName, string? Error, IReadOnlyList<HdrDisplayState> States);

	private struct LUID
	{
		public uint LowPart;

		public int HighPart;
	}

	private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
	{
		public int type;

		public uint size;

		public LUID adapterId;

		public uint id;
	}

	private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint value;

		public int colorEncoding;

		public uint bitsPerColorChannel;
	}

	private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint value;

		public int colorEncoding;

		public uint bitsPerColorChannel;

		public int activeColorMode;
	}

	private struct DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint value;
	}

	private struct DISPLAYCONFIG_SET_HDR_STATE
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint value;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint flags;

		public uint outputTechnology;

		public ushort edidManufactureId;

		public ushort edidProductCodeId;

		public uint connectorInstance;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
		public string monitorFriendlyDeviceName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string monitorDevicePath;
	}

	private struct DISPLAYCONFIG_2DREGION
	{
		public DISPLAYCONFIG_2DREGION() { }

		public uint cx = default;

		public uint cy = default;
	}

	private struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
	{
		public DISPLAYCONFIG_VIDEO_SIGNAL_INFO() { }

		public ulong pixelRate = default;

		public DISPLAYCONFIG_2DREGION activeSize = default;

		public DISPLAYCONFIG_2DREGION totalSize = default;

		public uint additionalSignalInfo = default;

		public uint videoStandard = default;
	}

	private struct DISPLAYCONFIG_TARGET_MODE
	{
		public DISPLAYCONFIG_TARGET_MODE() { }

		public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo = default;
	}

	private struct DISPLAYCONFIG_SOURCE_MODE
	{
		public DISPLAYCONFIG_SOURCE_MODE() { }

		public uint width = default;

		public uint height = default;

		public uint pixelFormat = default;

		public int positionX = default;

		public int positionY = default;
	}

	[StructLayout(LayoutKind.Explicit, Size = 64)]
	private struct DISPLAYCONFIG_MODE_INFO
	{
		[FieldOffset(0)]
		public uint infoType;

		[FieldOffset(4)]
		public uint id;

		[FieldOffset(8)]
		public LUID adapterId;

		[FieldOffset(16)]
		public DISPLAYCONFIG_TARGET_MODE targetMode;

		[FieldOffset(16)]
		public DISPLAYCONFIG_SOURCE_MODE sourceMode;
	}

	private struct DISPLAYCONFIG_RATIONAL
	{
		public DISPLAYCONFIG_RATIONAL() { }

		public uint Numerator = default;

		public uint Denominator = default;
	}

	private struct DISPLAYCONFIG_PATH_SOURCE_INFO
	{
		public DISPLAYCONFIG_PATH_SOURCE_INFO() { }

		public LUID adapterId = default;

		public uint id = default;

		public uint modeInfoIdx = default;

		public uint statusFlags = default;
	}

	private struct DISPLAYCONFIG_PATH_TARGET_INFO
	{
		public DISPLAYCONFIG_PATH_TARGET_INFO() { }

		public LUID adapterId = default;

		public uint id = default;

		public uint modeInfoIdx = default;

		public uint outputTechnology = default;

		public uint rotation = default;

		public uint scaling = default;

		public DISPLAYCONFIG_RATIONAL refreshRate = default;

		public uint scanLineOrdering = default;

		public int targetAvailable = default;

		public uint statusFlags = default;
	}

	private struct DISPLAYCONFIG_PATH_INFO
	{
		public DISPLAYCONFIG_PATH_INFO() { }

		public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo = default;

		public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo = default;

		public uint flags = default;
	}

	private const int DisplayConfigDeviceInfoGetTargetName = 2;

	private const int DisplayConfigDeviceInfoGetAdvancedColorInfo = 9;

	private const int DisplayConfigDeviceInfoSetAdvancedColorState = 10;

	private const int DisplayConfigDeviceInfoGetAdvancedColorInfo2 = 15;

	private const int DisplayConfigDeviceInfoSetHdrState = 16;

	private const uint QdcOnlyActivePaths = 2u;

	private const int ErrorInsufficientBuffer = 122;

	private const uint AdvancedColorSupportedBit = 1u;

	private const uint AdvancedColorEnabledBit = 2u;

	private const uint HighDynamicRangeSupportedBit = 16u;

	private const uint HighDynamicRangeUserEnabledBit = 32u;

	private const int AdvancedColorModeHdr = 2;

	public IReadOnlyList<HdrDisplayState> GetStates()
	{
		try
		{
			var (num, array) = QueryActivePaths();
			if (num != 0)
			{
				return new HdrDisplayState[1] { ErrorState($"枚举活动显示器失败（DisplayConfig 返回 {num}{DescribeRc(num)}）") };
			}
			if (array.Length == 0)
			{
				return new HdrDisplayState[1] { ErrorState("未检测到活动显示器") };
			}
			int num2 = FindPrimaryIndex(array);
			List<HdrDisplayState> list = new List<HdrDisplayState>(array.Length);
			for (int i = 0; i < array.Length; i++)
			{
				DISPLAYCONFIG_PATH_INFO dISPLAYCONFIG_PATH_INFO = array[i];
				LUID adapterId = dISPLAYCONFIG_PATH_INFO.targetInfo.adapterId;
				uint id = dISPLAYCONFIG_PATH_INFO.targetInfo.id;
				string text = TryGetFriendlyName(adapterId, id, i);
				string? error = null;
				DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_ = default(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2);
				dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_.header = BuildHeader(15, (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2>(), adapterId, id);
				dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_.value = 0u;
				dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_.colorEncoding = 0;
				dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_.bitsPerColorChannel = 0u;
				dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_.activeColorMode = 0;
				DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 requestPacket = dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_;
				bool supported;
				bool enabled;
				if (DisplayConfigGetDeviceInfo(ref requestPacket) == 0)
				{
					supported = (requestPacket.value & 0x10) != 0;
					enabled = requestPacket.activeColorMode == 2 || (requestPacket.value & 0x20) != 0;
				}
				else
				{
					DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO = default(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO);
					dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO.header = BuildHeader(9, (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(), adapterId, id);
					dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO.value = 0u;
					dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO.colorEncoding = 0;
					dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO.bitsPerColorChannel = 0u;
					DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket2 = dISPLAYCONFIG_GET_ADVANCED_COLOR_INFO;
					int num3 = DisplayConfigGetDeviceInfo(ref requestPacket2);
					supported = num3 == 0 && (requestPacket2.value & 1) != 0;
					enabled = num3 == 0 && (requestPacket2.value & 2) != 0;
					if (num3 != 0)
					{
						error = $"读取显示器「{text}」的 HDR 能力失败（DisplayConfig 返回 {num3}{DescribeRc(num3)}）";
					}
				}
				list.Add(new HdrDisplayState(text, supported, enabled, i == num2, adapterId.LowPart, adapterId.HighPart, id, error));
			}
			return list;
		}
		catch (Exception ex)
		{
			return new HdrDisplayState[1] { ErrorState("读取 HDR 状态失败：" + ex.Message) };
		}
	}

	public HdrToggleResult SetHdr(bool on)
	{
		try
		{
			IReadOnlyList<HdrDisplayState> states = GetStates();
			HdrDisplayState? hdrDisplayState = states.FirstOrDefault((HdrDisplayState s) => s.IsPrimary) ?? states.FirstOrDefault();
			if ((object?)hdrDisplayState == null)
			{
				return new HdrToggleResult(Ok: false, Supported: false, Enabled: false, string.Empty, "未检测到活动显示器", states);
			}
			if (hdrDisplayState.Error != null)
			{
				return new HdrToggleResult(Ok: false, hdrDisplayState.Supported, hdrDisplayState.Enabled, hdrDisplayState.DisplayName, hdrDisplayState.Error, states);
			}
			if (!hdrDisplayState.Supported)
			{
				return new HdrToggleResult(Ok: false, Supported: false, hdrDisplayState.Enabled, hdrDisplayState.DisplayName, "这台显示器不支持 HDR（Windows 报告 advanced color 不可用）", states);
			}
			LUID lUID = default(LUID);
			lUID.LowPart = hdrDisplayState.AdapterLowPart;
			lUID.HighPart = hdrDisplayState.AdapterHighPart;
			LUID adapterId = lUID;
			DISPLAYCONFIG_SET_HDR_STATE dISPLAYCONFIG_SET_HDR_STATE = default(DISPLAYCONFIG_SET_HDR_STATE);
			dISPLAYCONFIG_SET_HDR_STATE.header = BuildHeader(16, (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_HDR_STATE>(), adapterId, hdrDisplayState.TargetId);
			dISPLAYCONFIG_SET_HDR_STATE.value = (on ? 1u : 0u);
			DISPLAYCONFIG_SET_HDR_STATE packet = dISPLAYCONFIG_SET_HDR_STATE;
			int num = DisplayConfigSetDeviceInfo(ref packet);
			if (num != 0)
			{
				DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE dISPLAYCONFIG_SET_ADVANCED_COLOR_STATE = default(DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE);
				dISPLAYCONFIG_SET_ADVANCED_COLOR_STATE.header = BuildHeader(10, (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(), adapterId, hdrDisplayState.TargetId);
				dISPLAYCONFIG_SET_ADVANCED_COLOR_STATE.value = (on ? 1u : 0u);
				DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE packet2 = dISPLAYCONFIG_SET_ADVANCED_COLOR_STATE;
				num = DisplayConfigSetDeviceInfo(ref packet2);
			}
			if (num != 0)
			{
				return new HdrToggleResult(Ok: false, Supported: true, hdrDisplayState.Enabled, hdrDisplayState.DisplayName, $"切换 HDR 失败（DisplayConfig 返回 {num}{DescribeRc(num)}）", states);
			}
			bool enabled = hdrDisplayState.Enabled;
			bool targetLost = false;
			IReadOnlyList<HdrDisplayState> readOnlyList = states;
			for (int i = 0; i < 10; i++)
			{
				Thread.Sleep(60);
				readOnlyList = GetStates();
				HdrDisplayState? hdrDisplayState2 = readOnlyList.FirstOrDefault((HdrDisplayState s) =>
					s.AdapterLowPart == hdrDisplayState.AdapterLowPart
					&& s.AdapterHighPart == hdrDisplayState.AdapterHighPart
					&& s.TargetId == hdrDisplayState.TargetId);
				if ((object?)hdrDisplayState2 == null)
				{
					targetLost = true;
					continue;
				}
				targetLost = false;
				if (hdrDisplayState2.Error == null)
				{
					enabled = hdrDisplayState2.Enabled;
					if (enabled == on)
					{
						break;
					}
				}
			}
			if (targetLost)
			{
				return new HdrToggleResult(Ok: false, Supported: true, enabled, hdrDisplayState.DisplayName, "切换过程中目标显示器已断开或显示拓扑变化，请重新确认 HDR 状态", readOnlyList);
			}
			if (enabled != on)
			{
				return new HdrToggleResult(Ok: false, Supported: true, enabled, hdrDisplayState.DisplayName, on ? "已下发开启请求，但系统未确认 HDR 已生效" : "已下发关闭请求，但系统未确认 HDR 已关闭", readOnlyList);
			}
			return new HdrToggleResult(Ok: true, Supported: true, enabled, hdrDisplayState.DisplayName, null, readOnlyList);
		}
		catch (Exception ex)
		{
			return new HdrToggleResult(Ok: false, Supported: false, Enabled: false, string.Empty, "切换 HDR 失败：" + ex.Message, Array.Empty<HdrDisplayState>());
		}
	}

	private static HdrDisplayState ErrorState(string message)
	{
		return new HdrDisplayState(string.Empty, Supported: false, Enabled: false, IsPrimary: true, 0u, 0, 0u, message);
	}

	private static DISPLAYCONFIG_DEVICE_INFO_HEADER BuildHeader(int type, uint size, LUID adapterId, uint id)
	{
		DISPLAYCONFIG_DEVICE_INFO_HEADER result = default(DISPLAYCONFIG_DEVICE_INFO_HEADER);
		result.type = type;
		result.size = size;
		result.adapterId = adapterId;
		result.id = id;
		return result;
	}

	private static int FindPrimaryIndex(DISPLAYCONFIG_PATH_INFO[] paths)
	{
		for (int i = 0; i < paths.Length; i++)
		{
			if (paths[i].sourceInfo.id == 0)
			{
				return i;
			}
		}
		return 0;
	}

	private (int Rc, DISPLAYCONFIG_PATH_INFO[] Paths) QueryActivePaths()
	{
		for (int i = 0; i < 3; i++)
		{
			int displayConfigBufferSizes = GetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements);
			if (displayConfigBufferSizes != 0)
			{
				return (Rc: displayConfigBufferSizes, Paths: Array.Empty<DISPLAYCONFIG_PATH_INFO>());
			}
			if (numPathArrayElements == 0)
			{
				return (Rc: 0, Paths: Array.Empty<DISPLAYCONFIG_PATH_INFO>());
			}
			DISPLAYCONFIG_PATH_INFO[] array = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			DISPLAYCONFIG_MODE_INFO[] modeInfoArray = new DISPLAYCONFIG_MODE_INFO[(numModeInfoArrayElements == 0) ? 1 : numModeInfoArrayElements];
			uint numPathArrayElements2 = numPathArrayElements;
			uint numModeInfoArrayElements2 = numModeInfoArrayElements;
			displayConfigBufferSizes = QueryDisplayConfig(2u, ref numPathArrayElements2, array, ref numModeInfoArrayElements2, modeInfoArray, IntPtr.Zero);
			switch (displayConfigBufferSizes)
			{
			case 0:
				if (numPathArrayElements2 < array.Length)
				{
					Array.Resize(ref array, (int)numPathArrayElements2);
				}
				return (Rc: 0, Paths: array);
			default:
				return (Rc: displayConfigBufferSizes, Paths: Array.Empty<DISPLAYCONFIG_PATH_INFO>());
			case 122:
				break;
			}
		}
		return (Rc: 122, Paths: Array.Empty<DISPLAYCONFIG_PATH_INFO>());
	}

	private static string TryGetFriendlyName(LUID adapterId, uint targetId, int index)
	{
		try
		{
			DISPLAYCONFIG_TARGET_DEVICE_NAME dISPLAYCONFIG_TARGET_DEVICE_NAME = default(DISPLAYCONFIG_TARGET_DEVICE_NAME);
			dISPLAYCONFIG_TARGET_DEVICE_NAME.header = BuildHeader(2, (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(), adapterId, targetId);
			dISPLAYCONFIG_TARGET_DEVICE_NAME.flags = 0u;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.outputTechnology = 0u;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.edidManufactureId = 0;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.edidProductCodeId = 0;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.connectorInstance = 0u;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.monitorFriendlyDeviceName = string.Empty;
			dISPLAYCONFIG_TARGET_DEVICE_NAME.monitorDevicePath = string.Empty;
			DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket = dISPLAYCONFIG_TARGET_DEVICE_NAME;
			if (DisplayConfigGetDeviceInfo(ref requestPacket) != 0 || string.IsNullOrWhiteSpace(requestPacket.monitorFriendlyDeviceName))
			{
				return $"显示器 {index + 1}";
			}
			return requestPacket.monitorFriendlyDeviceName.Trim();
		}
		catch
		{
			return $"显示器 {index + 1}";
		}
	}

	private static string DescribeRc(int rc)
	{
		return rc switch
		{
			5 => "（拒绝访问）", 
			87 => "（参数错误）", 
			1168 => "（找不到显示元素）", 
			_ => string.Empty, 
		};
	}

	[DllImport("user32.dll")]
	private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

	[DllImport("user32.dll")]
	private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathInfoArray, ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, nint currentTopologyId);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 requestPacket);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE packet);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_HDR_STATE packet);
}
