using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

public sealed class GpdControllerService
{
	private readonly record struct HidEndpoint(string Path, HidDeviceIdentity Identity, bool HasCapabilities, HidPreparsedCapabilities Capabilities);

	private struct DeviceInterfaceNode
	{
		public uint Size;

		public Guid ClassGuid;

		public uint Flags;

		public nint Reserved;
	}

	private struct HidDeviceIdentity
	{
		public uint Size;

		public ushort VendorID;

		public ushort ProductID;

		public ushort VersionNumber;
	}

	private struct HidPreparsedCapabilities
	{
		public ushort Usage;

		public ushort UsagePage;

		public ushort InputReportByteLength;

		public ushort OutputReportByteLength;

		public ushort FeatureReportByteLength;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
		public ushort[] Reserved;

		public ushort NumberLinkCollectionNodes;

		public ushort NumberInputButtonCaps;

		public ushort NumberInputValueCaps;

		public ushort NumberInputDataIndices;

		public ushort NumberOutputButtonCaps;

		public ushort NumberOutputValueCaps;

		public ushort NumberOutputDataIndices;

		public ushort NumberFeatureButtonCaps;

		public ushort NumberFeatureValueCaps;

		public ushort NumberFeatureDataIndices;
	}

	private readonly object _hidLock = new object();

	private static int _configTransferDepth;

	private GpdControllerConfig? _cachedConfig;

	private const ushort GpdVendorId = 12068;

	private const ushort GpdV2ProductId = 311;

	private const ushort GpdVendorUsagePage = 65280;

	private const uint DeviceInfoPresent = 2u;

	private const uint DeviceInfoAllClasses = 16u;

	private const uint GenericReadWrite = 3221225472u;

	private const uint ShareReadWrite = 3u;

	private const uint DispositionOpenExisting = 3u;

	private const byte CmdV2Read = 68;

	private const byte CmdV2Write = 67;

	private const byte CmdV2Version = 65;

	private const byte CmdV2Init2 = 43;

	private const byte CmdV2FlashUnlock = 42;

	private const byte CmdV2FlashLock = 41;

	private const byte CmdV2Checksum = 39;

	private const byte CmdV225 = 37;

	private const byte CmdV2EndSession = 34;

	private const byte CmdV2Init1 = 33;

	internal static bool IsConfigTransferActive => Volatile.Read(ref _configTransferDepth) > 0;

	public GpdControllerConfig? CachedConfig => _cachedConfig;

	public GpdControllerConfig ReadConfig(bool forceRefresh = false)
	{
		GpdControllerConfig? gpdControllerConfig;
		lock (_hidLock)
		{
			if (forceRefresh)
			{
				goto IL_002f;
			}
			gpdControllerConfig = _cachedConfig;
			if (gpdControllerConfig == null || !gpdControllerConfig.Connected)
			{
				goto IL_002f;
			}
			// The connected snapshot above was read under the same lock.
			goto end_IL_0009;
			IL_002f:
			Interlocked.Increment(ref _configTransferDepth);
			try
			{
				gpdControllerConfig = ReadConfigLocked();
			}
			finally
			{
				Interlocked.Decrement(ref _configTransferDepth);
			}
			end_IL_0009:;
		}
		return gpdControllerConfig;
	}

	private GpdControllerConfig ReadConfigLocked()
	{
		ushort? otherGpdPid;
		string? text = FindControllerV2Path(out otherGpdPid);
		if (string.IsNullOrWhiteSpace(text))
		{
			return Offline(otherGpdPid.HasValue ? $"检测到 GPD 手柄 (2F24:{otherGpdPid.Value:X4})，暂未适配该型号背键协议（其他功耗/OSD/超分功能正常）" : "未检测到 GPD Controller V2 (2F24:0137)；请确认掌机手柄开关处于手柄模式");
		}
		using SafeFileHandle safeFileHandle = OpenHidDevice(text);
		if (safeFileHandle.IsInvalid)
		{
			return Offline($"打开 GPD 手柄 HID 设备失败 (Win32={Marshal.GetLastWin32Error()})");
		}
		try
		{
			var (text2, text3, flag, message) = ReadFirmwareVersionV2(safeFileHandle);
			if (!flag)
			{
				return Offline(message);
			}
			var (array, message2) = ReadConfigBufferV2(safeFileHandle);
			if (array == null)
			{
				return Offline(message2, text2, text3);
			}
			GpdControllerConfig gpdControllerConfig = GpdV2PacketCodec.Decode(array, text2, text3);
			gpdControllerConfig.StatusMessage = (gpdControllerConfig.ChecksumValid ? ("已连接 Controller V2 · 固件 X" + text2 + " / K" + text3) : "已读取配置但校验和异常，请勿覆盖写入");
			_cachedConfig = gpdControllerConfig;
			return gpdControllerConfig;
		}
		finally
		{
			TrySendEndCommand(safeFileHandle);
		}
	}

	public GpdControllerConfig WriteConfig(GpdControllerUpdateRequest request)
	{
		lock (_hidLock)
		{
			Interlocked.Increment(ref _configTransferDepth);
			try
			{
				return WriteConfigLocked(request);
			}
			finally
			{
				Interlocked.Decrement(ref _configTransferDepth);
			}
		}
	}

	private GpdControllerConfig WriteConfigLocked(GpdControllerUpdateRequest request)
	{
		ushort? otherGpdPid;
		string? text = FindControllerV2Path(out otherGpdPid);
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException(otherGpdPid.HasValue ? $"检测到 GPD 手柄 (2F24:{otherGpdPid.Value:X4})，暂未适配该型号背键写入协议。" : "未检测到 GPD Controller V2 (2F24:0137)，无法写入板载配置。");
		}
		using SafeFileHandle safeFileHandle = OpenHidDevice(text);
		if (safeFileHandle.IsInvalid)
		{
			throw new InvalidOperationException($"打开手柄 HID 通道失败 (Win32={Marshal.GetLastWin32Error()})。");
		}
		try
		{
			var (array, text2, text3) = LoadWriteBase(safeFileHandle);
			GpdV2PacketCodec.ApplyUpdateInPlace(array, request);
			WriteConfigMemV2(safeFileHandle, array);
			SendCmd25V2(safeFileHandle);
			FlashConfigV2(safeFileHandle);
			_cachedConfig = null;
			var (array2, text4, text5) = LoadWriteBase(safeFileHandle);
			if (text4 != text2 || text5 != text3 || !array2.AsSpan().SequenceEqual(array))
			{
				throw new InvalidOperationException("手柄写入后读回不一致，请重新读取核对。");
			}
			GpdControllerConfig gpdControllerConfig = GpdV2PacketCodec.Decode(array2, text2, text3);
			gpdControllerConfig.StatusMessage = "GPD 手柄配置已写入并读回核对（固件 X" + text2 + "）";
			_cachedConfig = gpdControllerConfig;
			return gpdControllerConfig;
		}
		finally
		{
			TrySendEndCommand(safeFileHandle);
		}
	}

	private (byte[] Payload, string FwX, string FwK) LoadWriteBase(SafeFileHandle device)
	{
		var (item, item2, flag, message) = ReadFirmwareVersionV2(device);
		if (!flag)
		{
			throw new InvalidOperationException(message);
		}
		var (array, message2) = ReadConfigBufferV2(device);
		if (array == null)
		{
			throw new InvalidOperationException(message2);
		}
		if (array.Length != 1024 || !GpdV2PacketCodec.VerifyChecksum(array))
		{
			throw new InvalidOperationException("手柄配置校验异常，已停止操作，请重新读取。");
		}
		return (Payload: array, FwX: item, FwK: item2);
	}

	private static GpdControllerConfig Offline(string message, string fwX = "", string fwK = "")
	{
		return new GpdControllerConfig
		{
			Connected = false,
			FirmwareX = fwX,
			FirmwareK = fwK,
			StatusMessage = message
		};
	}

	public List<GpdHidProbeEntry> ProbeAllGpdHidInterfaces()
	{
		List<GpdHidProbeEntry> list = new List<GpdHidProbeEntry>();
		HashSet<(ushort, ushort, ushort, ushort, int, int)> hashSet = new HashSet<(ushort, ushort, ushort, ushort, int, int)>();
		foreach (HidEndpoint item3 in EnumerateGpdEndpoints())
		{
			HidDeviceIdentity identity = item3.Identity;
			ushort item = 0;
			ushort item2 = 0;
			int num = 0;
			int num2 = 0;
			if (item3.HasCapabilities)
			{
				HidPreparsedCapabilities capabilities = item3.Capabilities;
				item = capabilities.UsagePage;
				item2 = capabilities.Usage;
				num = capabilities.InputReportByteLength;
				num2 = capabilities.OutputReportByteLength;
			}
			if (hashSet.Add((identity.VendorID, identity.ProductID, item, item2, num, num2)))
			{
				list.Add(new GpdHidProbeEntry
				{
					VidHex = "0x" + identity.VendorID.ToString("X4"),
					PidHex = "0x" + identity.ProductID.ToString("X4"),
					ControllerGeneration = GpdBoardHardwareCatalog.ClassifyGpdControllerPid(identity.ProductID),
					UsagePageHex = "0x" + item.ToString("X4"),
					UsageHex = "0x" + item2.ToString("X4"),
					InputReportLength = num,
					OutputReportLength = num2
				});
			}
		}
		return list;
	}

	private static IEnumerable<HidEndpoint> EnumerateGpdEndpoints()
	{
		QueryHidClassGuid(out var hidClass);
		nint deviceSet = AcquireDeviceInfoSet(ref hidClass, null, 0, 18u);
		if (deviceSet == 0 || deviceSet == -1)
		{
			yield break;
		}
		try
		{
			DeviceInterfaceNode slot = new DeviceInterfaceNode
			{
				Size = (uint)Marshal.SizeOf<DeviceInterfaceNode>()
			};
			for (uint ordinal = 0u; ReadInterfaceSlot(deviceSet, 0, ref hidClass, ordinal, ref slot); ordinal++)
			{
				string? text = TryReadInterfaceDetail(deviceSet, ref slot);
				if (!string.IsNullOrWhiteSpace(text) && text.Contains("vid_2f24", StringComparison.OrdinalIgnoreCase) && TryDescribeEndpoint(text, out var endpoint))
				{
					yield return endpoint;
				}
			}
		}
		finally
		{
			ReleaseDeviceInfoSet(deviceSet);
		}
	}

	private static string? TryReadInterfaceDetail(nint deviceSet, ref DeviceInterfaceNode slot)
	{
		ReadInterfaceDetail(deviceSet, ref slot, 0, 0u, out var requiredSize, 0);
		if (requiredSize == 0)
		{
			return null;
		}
		nint num = Marshal.AllocHGlobal((int)requiredSize);
		try
		{
			Marshal.WriteInt32(num, (IntPtr.Size == 8) ? 8 : 6);
			if (!ReadInterfaceDetail(deviceSet, ref slot, num, requiredSize, out var _, 0))
			{
				return null;
			}
			return Marshal.PtrToStringUni(num + 4);
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

	private static bool TryDescribeEndpoint(string path, out HidEndpoint endpoint)
	{
		endpoint = default(HidEndpoint);
		using SafeFileHandle safeFileHandle = OpenHidDevice(path);
		if (safeFileHandle.IsInvalid)
		{
			return false;
		}
		HidDeviceIdentity hidDeviceIdentity = default(HidDeviceIdentity);
		hidDeviceIdentity.Size = (uint)Marshal.SizeOf<HidDeviceIdentity>();
		HidDeviceIdentity identity = hidDeviceIdentity;
		if (!ReadHidAttributes(safeFileHandle, ref identity) || identity.VendorID != 12068)
		{
			return false;
		}
		bool hasCapabilities = false;
		HidPreparsedCapabilities capabilities = default(HidPreparsedCapabilities);
		if (ReadHidPreparsed(safeFileHandle, out var preparsed) && preparsed != 0)
		{
			try
			{
				hasCapabilities = ReadHidCapabilities(preparsed, out capabilities) >= 0;
			}
			finally
			{
				ReleaseHidPreparsed(preparsed);
			}
		}
		endpoint = new HidEndpoint(path, identity, hasCapabilities, capabilities);
		return true;
	}

	private static string? FindControllerV2Path(out ushort? otherGpdPid)
	{
		otherGpdPid = null;
		foreach (HidEndpoint item in EnumerateGpdEndpoints())
		{
			HidDeviceIdentity identity = item.Identity;
			if (identity.ProductID != 311)
			{
				ushort valueOrDefault = otherGpdPid.GetValueOrDefault();
				if (!otherGpdPid.HasValue)
				{
					valueOrDefault = identity.ProductID;
					otherGpdPid = valueOrDefault;
				}
			}
			else if (item.HasCapabilities && item.Capabilities.UsagePage == 65280 && item.Capabilities.InputReportByteLength == 64 && item.Capabilities.OutputReportByteLength == 64)
			{
				return item.Path;
			}
		}
		return null;
	}

	internal static string? FindVendorHidInputPath(out ushort vendorId, out ushort productId)
	{
		vendorId = 0;
		productId = 0;
		string? text = null;
		ushort num = 0;
		foreach (HidEndpoint item in EnumerateGpdEndpoints())
		{
			HidPreparsedCapabilities capabilities = item.Capabilities;
			if (item.HasCapabilities && capabilities.UsagePage == 65280 && capabilities.Usage == 1 && capabilities.InputReportByteLength == 64)
			{
				HidDeviceIdentity identity = item.Identity;
				if (identity.ProductID == 311)
				{
					vendorId = identity.VendorID;
					productId = identity.ProductID;
					return item.Path;
				}
				if (text == null)
				{
					text = item.Path;
					num = identity.ProductID;
				}
			}
		}
		if (text != null)
		{
			vendorId = 12068;
			productId = num;
		}
		return text;
	}

	private static SafeFileHandle OpenHidDevice(string path)
	{
		return OpenDeviceFile(path, 3221225472u, 3u, 0, 3u, 0u, 0);
	}

	[DllImport("hid.dll", EntryPoint = "HidD_GetHidGuid")]
	private static extern void QueryHidClassGuid(out Guid classGuid);

	[DllImport("hid.dll", EntryPoint = "HidD_GetAttributes", SetLastError = true)]
	private static extern bool ReadHidAttributes(SafeFileHandle device, ref HidDeviceIdentity identity);

	[DllImport("hid.dll", EntryPoint = "HidD_GetPreparsedData", SetLastError = true)]
	private static extern bool ReadHidPreparsed(SafeFileHandle device, out nint preparsed);

	[DllImport("hid.dll", EntryPoint = "HidD_FreePreparsedData", SetLastError = true)]
	private static extern bool ReleaseHidPreparsed(nint preparsed);

	[DllImport("hid.dll", EntryPoint = "HidP_GetCaps")]
	private static extern int ReadHidCapabilities(nint preparsed, out HidPreparsedCapabilities capabilities);

	[DllImport("hid.dll", EntryPoint = "HidD_SetOutputReport", SetLastError = true)]
	private static extern bool WriteHidOutputReport(SafeFileHandle device, byte[] reportBuffer, uint reportBufferLength);

	[DllImport("hid.dll", EntryPoint = "HidD_GetInputReport", SetLastError = true)]
	private static extern bool ReadHidInputReport(SafeFileHandle device, byte[] reportBuffer, uint reportBufferLength);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevs", SetLastError = true)]
	private static extern nint AcquireDeviceInfoSet(ref Guid classGuid, string? enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces", SetLastError = true)]
	private static extern bool ReadInterfaceSlot(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref DeviceInterfaceNode node);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetail", SetLastError = true)]
	private static extern bool ReadInterfaceDetail(nint deviceInfoSet, ref DeviceInterfaceNode node, nint detailData, uint detailDataSize, out uint requiredSize, nint deviceInfoData);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)]
	private static extern bool ReleaseDeviceInfoSet(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFile", SetLastError = true)]
	private static extern SafeFileHandle OpenDeviceFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

	private static bool SendInitV2(SafeFileHandle handle, bool withInit2)
	{
		byte[]? array = SendAndRecv(handle, GpdV2PacketCodec.BuildV2Init1Report(), 28);
		if (array == null || array[8] != 170)
		{
			return false;
		}
		if (!withInit2)
		{
			return true;
		}
		byte[]? array2 = SendAndRecv(handle, GpdV2PacketCodec.BuildV2Init2Report(), 28);
		if (array2 != null)
		{
			return array2[8] == 170;
		}
		return false;
	}

	private static (string FwX, string FwK, bool Ok, string Error) ReadFirmwareVersionV2(SafeFileHandle handle)
	{
		if (!SendInitV2(handle, withInit2: true))
		{
			return (FwX: "", FwK: "", Ok: false, Error: "GPD Controller V2 初始化握手未响应 (0x21/0x2B)");
		}
		byte[]? array = SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(65, 0), 32);
		if (array == null || !GpdV2PacketCodec.IsValidV2Response(array))
		{
			return (FwX: "", FwK: "", Ok: false, Error: "读取 GPD V2 固件版本响应无效");
		}
		string item = $"{array[10]}.{array[11]:D2}";
		string item2 = $"{array[12]}.{array[13]:D2}";
		return (FwX: item, FwK: item2, Ok: true, Error: string.Empty);
	}

	private static (byte[]? Buffer, string Error) ReadConfigBufferV2(SafeFileHandle handle)
	{
		if (!SendInitV2(handle, withInit2: true))
		{
			return (Buffer: null, Error: "GPD Controller V2 读取握手未响应 (0x21/0x2B)");
		}
		byte[] reportBuffer = GpdV2PacketCodec.BuildV2SimpleCommand(68, 2, withMagic4: true);
		if (!WriteHidOutputReport(handle, reportBuffer, 64u))
		{
			return (Buffer: null, Error: $"下发 V2 读取配置命令失败 (Win32={Marshal.GetLastWin32Error()})");
		}
		byte[] array = new byte[1024];
		int filled = 0;
		int num = 0;
		while (filled < 1024 && num < 32)
		{
			num++;
			Thread.Sleep(5);
			byte[] array2 = new byte[64];
			array2[0] = 1;
			if (!ReadHidInputReport(handle, array2, 64u))
			{
				return (Buffer: null, Error: $"读取手柄 V2 配置数据流超时 (已读 {filled}/1024B)");
			}
			string? text = CopyConfigChunk(array2, array, ref filled, num);
			if (text != null)
			{
				return (Buffer: null, Error: text);
			}
		}
		if (filled != 1024)
		{
			return (Buffer: null, Error: $"读取手柄 V2 配置不完整 ({filled}/1024B)");
		}
		byte[]? array3 = SendAndRecv(handle, GpdV2PacketCodec.BuildV2Init2Report(), 28);
		if (array3 != null && array3[8] == 170)
		{
			SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(39, 2, withMagic4: true), 32);
		}
		SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(34, 0), 20);
		return (Buffer: array, Error: string.Empty);
	}

	private static string? CopyConfigChunk(byte[] packet, byte[] buffer, ref int filled, int packetIndex)
	{
		if (!GpdV2PacketCodec.IsValidV2DataPacket(packet))
		{
			return $"手柄 V2 配置分片 #{packetIndex} 校验和错误或被拒绝";
		}
		int num = packet[2];
		if (num <= 0 || filled + num > 1024)
		{
			return $"手柄 V2 分片长度异常 ({num}B @ {filled})";
		}
		Buffer.BlockCopy(packet, 8, buffer, filled, num);
		filled += num;
		return null;
	}

	private static void WriteConfigMemV2(SafeFileHandle handle, byte[] configBuf)
	{
		if (!SendInitV2(handle, withInit2: false))
		{
			throw new InvalidOperationException("写入 V2 配置前 Init1 握手失败，未改动芯片内容。");
		}
		GpdV2PacketCodec.UpdateConfigHeaderChecksum(configBuf);
		for (int i = 0; i < 1024; i += 56)
		{
			int length = Math.Min(1024 - i, 56);
			byte[] reportBuffer = GpdV2PacketCodec.BuildV2WritePageReport((ushort)i, configBuf.AsSpan(i, length));
			if (!WriteHidOutputReport(handle, reportBuffer, 64u))
			{
				throw new InvalidOperationException($"写入 V2 分片 @{i} 失败 (Win32={Marshal.GetLastWin32Error()})。");
			}
			Thread.Sleep(4);
		}
		ushort num = GpdV2PacketCodec.ComputeBytesSum(configBuf);
		byte[]? array = SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(39, 2, withMagic4: true), 40);
		if (array == null || array[8] == 226)
		{
			throw new InvalidOperationException("手柄未响应 V2 整块校验请求 (0x27)。");
		}
		ushort num2 = BinaryPrimitives.ReadUInt16LittleEndian(array.AsSpan(10, 2));
		if (num2 != num)
		{
			throw new InvalidOperationException($"手柄 V2 写入整块校验不一致 (0x{num2:X4} != 0x{num:X4})。");
		}
		SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(34, 0), 22);
	}

	private static void EnsureInitV2(SafeFileHandle handle, bool withInit2, string failureMessage)
	{
		if (!SendInitV2(handle, withInit2))
		{
			throw new InvalidOperationException(failureMessage);
		}
	}

	private static void RequireAck(SafeFileHandle handle, byte[] command, int delayMs, string refusalMessage)
	{
		byte[]? array = SendAndRecv(handle, command, delayMs);
		if (array == null || array[8] == 226)
		{
			throw new InvalidOperationException(refusalMessage);
		}
	}

	private static void SendCmd25V2(SafeFileHandle handle)
	{
		EnsureInitV2(handle, withInit2: false, "V2 提交阶段 Init1 失败。");
		byte[] command = GpdV2PacketCodec.BuildV2SimpleCommand(37, 4, withMagic4: true);
		RequireAck(handle, command, 35, "手柄拒绝执行 V2 提交命令 (0x25)。");
		SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(34, 0), 22);
	}

	private static void FlashConfigV2(SafeFileHandle handle)
	{
		EnsureInitV2(handle, withInit2: true, "V2 烧录 Flash 初始化失败。");
		RequireAck(handle, GpdV2PacketCodec.BuildV2SimpleCommand(41, 0), 35, "手柄拒绝 Flash 锁定命令 (0x29)。");
		Thread.Sleep(500);
		RequireAck(handle, GpdV2PacketCodec.BuildV2SimpleCommand(42, 0), 35, "手柄拒绝 Flash 解锁提交命令 (0x2A)。");
		SendAndRecv(handle, GpdV2PacketCodec.BuildV2SimpleCommand(34, 0), 22);
	}

	private static void TrySendEndCommand(SafeFileHandle handle)
	{
		try
		{
			WriteHidOutputReport(handle, GpdV2PacketCodec.BuildV2SimpleCommand(34, 0), 64u);
		}
		catch
		{
		}
	}

	private static byte[]? SendAndRecv(SafeFileHandle handle, byte[] outReport, int delayMs = 35)
	{
		if (!WriteHidOutputReport(handle, outReport, 64u))
		{
			return null;
		}
		Thread.Sleep(delayMs);
		byte[] array = new byte[64];
		array[0] = 1;
		if (ReadHidInputReport(handle, array, 64u))
		{
			return array;
		}
		Thread.Sleep(35);
		Array.Clear(array, 0, array.Length);
		array[0] = 1;
		if (!ReadHidInputReport(handle, array, 64u))
		{
			return null;
		}
		return array;
	}
}
