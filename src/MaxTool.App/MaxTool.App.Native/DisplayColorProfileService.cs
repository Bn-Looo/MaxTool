using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

public sealed record ColorProfileListResult(
	bool Ok,
	string DisplayName,
	string ActiveProfile,
	string ColorDirectory,
	IReadOnlyList<string> Profiles,
	string Message,
	string TargetId = "");

/// <summary>
/// 纯原生 Windows Color System (mscms.dll) 屏幕 ICC / ICM 校色文件枚举、导入与切换服务。
/// 零第三方依赖，仅操作当前主显示器的色彩配置文件关联。
/// </summary>
public static class DisplayColorProfileService
{
	private const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x00000001u;
	private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002u;
	private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004u;
	private const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001u;
	private const int CLASS_MONITOR = 0x6D6E7472; // 'mntr'

	private enum WcsProfileManagementScope
	{
		SystemWide = 0,
		CurrentUser = 1
	}

	private enum ColorProfileType
	{
		Icc = 0
	}

	private enum ColorProfileSubType
	{
		None = 4
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DisplayDeviceW
	{
		public int Cb;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DeviceName;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceString;
		public uint StateFlags;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceID;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceKey;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Luid
	{
		public uint LowPart;
		public int HighPart;
		public ulong ToUInt64() => ((ulong)(uint)HighPart << 32) | LowPart;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Rational
	{
		public uint Numerator;
		public uint Denominator;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct DisplayConfigPathSourceInfo
	{
		public Luid AdapterId;
		public uint Id;
		public uint ModeInfoIdx;
		public uint StatusFlags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct DisplayConfigPathTargetInfo
	{
		public Luid AdapterId;
		public uint Id;
		public uint ModeInfoIdx;
		public uint OutputTechnology;
		public uint Rotation;
		public uint Scaling;
		public Rational RefreshRate;
		public uint ScanLineOrdering;
		[MarshalAs(UnmanagedType.Bool)]
		public bool TargetAvailable;
		public uint StatusFlags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct DisplayConfigPathInfo
	{
		public DisplayConfigPathSourceInfo SourceInfo;
		public DisplayConfigPathTargetInfo TargetInfo;
		public uint Flags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct DisplayConfigModeInfo
	{
		public uint InfoType;
		public uint Id;
		public Luid AdapterId;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)]
		public byte[] Payload;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DisplayDeviceW lpDisplayDevice, uint dwFlags);

	[DllImport("user32.dll")]
	private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

	[DllImport("user32.dll")]
	private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DisplayConfigPathInfo[] pathArray, ref uint numModeInfoArrayElements, [Out] DisplayConfigModeInfo[] modeInfoArray, nint currentTopologyId);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool WcsGetUsePerUserProfiles(string pDeviceName, int dwDeviceClass, out bool pUsePerUserProfiles);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool WcsGetDefaultColorProfileSize(WcsProfileManagementScope scope, string pDeviceName, ColorProfileType cptColorProfileType, ColorProfileSubType cpstColorProfileSubType, int dwProfileID, out uint pcbProfileName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool WcsGetDefaultColorProfile(WcsProfileManagementScope scope, string pDeviceName, ColorProfileType cptColorProfileType, ColorProfileSubType cpstColorProfileSubType, int dwProfileID, uint cbProfileName, nint pProfileName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool WcsSetDefaultColorProfile(WcsProfileManagementScope scope, string pDeviceName, ColorProfileType cptColorProfileType, ColorProfileSubType cpstColorProfileSubType, int dwProfileID, string? pProfileName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AssociateColorProfileWithDeviceW(string? pMachineName, string pProfileName, string pDeviceName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DisassociateColorProfileFromDeviceW(string? pMachineName, string pProfileName, string pDeviceName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool InstallColorProfileW(string? pMachineName, string pProfileName);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode)]
	private static extern int ColorProfileAddDisplayAssociation(WcsProfileManagementScope scope, string profileName, Luid targetAdapterID, uint sourceID, [MarshalAs(UnmanagedType.Bool)] bool bSetAsDefault, [MarshalAs(UnmanagedType.Bool)] bool bAssociateAsAdvancedColor);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode)]
	private static extern int ColorProfileSetDisplayDefaultAssociation(WcsProfileManagementScope scope, string profileName, ColorProfileType profileType, ColorProfileSubType profileSubType, Luid targetAdapterID, uint sourceID);

	[DllImport("mscms.dll", CharSet = CharSet.Unicode)]
	private static extern int ColorProfileRemoveDisplayAssociation(WcsProfileManagementScope scope, string profileName, Luid targetAdapterID, uint sourceID, [MarshalAs(UnmanagedType.Bool)] bool bDissociateFromAdvancedColor);

	public static string GetColorDirectory()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool", "drivers", "color");
	}

	private readonly record struct PrimaryDisplayTarget(string DisplayName, string MonitorKey, string FriendlyName, Luid AdapterLuid, uint SourceId, bool HasDisplayConfig);

	private static string FormatTargetId(PrimaryDisplayTarget target)
	{
		return target.HasDisplayConfig
			? $"{target.AdapterLuid.ToUInt64():X16}:{target.SourceId}:{target.DisplayName}"
			: string.Empty;
	}

	internal static bool IsTargetIdentityMatched(string? expectedTargetId, string? currentTargetId)
	{
		if (string.IsNullOrWhiteSpace(expectedTargetId))
		{
			return true;
		}
		if (string.IsNullOrWhiteSpace(currentTargetId))
		{
			return false;
		}
		return string.Equals(expectedTargetId.Trim(), currentTargetId.Trim(), StringComparison.OrdinalIgnoreCase);
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SourceName
	{
		public uint Type, Size;
		public Luid Adapter;
		public uint Id;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
	}
	[DllImport("user32.dll")]
	private static extern int DisplayConfigGetDeviceInfo(ref SourceName name);
	[DllImport("mscms.dll", ExactSpelling = true)]
	private static extern int ColorProfileGetDisplayDefault(WcsProfileManagementScope scope, Luid adapter, uint source, ColorProfileType type, ColorProfileSubType subtype, out IntPtr name);

	private static string? ReadUserProfile(PrimaryDisplayTarget target)
	{
		if (!target.HasDisplayConfig) return null;
		try
		{
			if (ColorProfileGetDisplayDefault(WcsProfileManagementScope.CurrentUser, target.AdapterLuid, target.SourceId, ColorProfileType.Icc, ColorProfileSubType.None, out var ptr) == 0)
			{
				try { return Path.GetFileName(Marshal.PtrToStringUni(ptr) ?? ""); }
				finally { if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr); }
			}
		}
		catch (EntryPointNotFoundException) { }
		return TryWcsGetDefault(WcsProfileManagementScope.CurrentUser, target.MonitorKey);
	}

	private static PrimaryDisplayTarget GetPrimaryDisplayTarget()
	{
		string displayName = string.Empty;
		string monitorKey = string.Empty;
		string friendly = "主显示器";
		try
		{
			DisplayDeviceW dd = default;
			dd.Cb = Marshal.SizeOf<DisplayDeviceW>();
			for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++)
			{
				bool attached = (dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
				bool primary = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
				if (attached && primary)
				{
					displayName = dd.DeviceName;
					friendly = string.IsNullOrWhiteSpace(dd.DeviceString) ? dd.DeviceName : dd.DeviceString.Trim();
					DisplayDeviceW mon = default;
					mon.Cb = Marshal.SizeOf<DisplayDeviceW>();
					if (EnumDisplayDevicesW(dd.DeviceName, 0, ref mon, EDD_GET_DEVICE_INTERFACE_NAME) && !string.IsNullOrWhiteSpace(mon.DeviceID))
					{
						monitorKey = mon.DeviceID;
					}
					else if (EnumDisplayDevicesW(dd.DeviceName, 0, ref mon, 0) && !string.IsNullOrWhiteSpace(mon.DeviceID))
					{
						monitorKey = mon.DeviceID;
					}
					if (!string.IsNullOrWhiteSpace(mon.DeviceString))
					{
						friendly = mon.DeviceString.Trim();
					}
					if (primary) break;
				}
				dd.Cb = Marshal.SizeOf<DisplayDeviceW>();
			}
		}
		catch
		{
		}

		Luid luid = default;
		uint sourceId = 0;
		bool hasCfg = false;
		try
		{
			if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) == 0 && pathCount > 0)
			{
				var paths = new DisplayConfigPathInfo[pathCount];
				var modes = new DisplayConfigModeInfo[Math.Max(modeCount, 1u)];
				if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) == 0 && pathCount > 0)
				{
					int matches = 0;
					for (int k = 0; k < pathCount; k++)
					{
						var src = paths[k].SourceInfo;
						var name = new SourceName { Type = 1, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = src.AdapterId, Id = src.Id };
						if (DisplayConfigGetDeviceInfo(ref name) != 0 || string.IsNullOrEmpty(displayName) ||
							!string.Equals(name.Name, displayName, StringComparison.OrdinalIgnoreCase)) continue;
						luid = paths[k].TargetInfo.AdapterId;
						sourceId = src.Id;
						matches++;
					}
					hasCfg = matches == 1 && luid.ToUInt64() != 0;
				}
			}
		}
		catch
		{
		}

		return new PrimaryDisplayTarget(displayName, string.IsNullOrWhiteSpace(monitorKey) ? displayName : monitorKey, friendly, luid, sourceId, hasCfg);
	}

	private static string ReadActiveProfileName(PrimaryDisplayTarget target)
	{
		var direct = ReadUserProfile(target);
		if (!string.IsNullOrEmpty(direct)) return direct;
		string deviceKey = !string.IsNullOrWhiteSpace(target.MonitorKey) ? target.MonitorKey : target.DisplayName;
		WcsProfileManagementScope primaryScope = WcsProfileManagementScope.CurrentUser;
		try
		{
			if (WcsGetUsePerUserProfiles(deviceKey, CLASS_MONITOR, out bool perUser))
			{
				primaryScope = perUser ? WcsProfileManagementScope.CurrentUser : WcsProfileManagementScope.SystemWide;
			}
		}
		catch
		{
		}

		foreach (var scope in new[] { primaryScope, primaryScope == WcsProfileManagementScope.CurrentUser ? WcsProfileManagementScope.SystemWide : WcsProfileManagementScope.CurrentUser })
		{
			foreach (var dev in new[] { deviceKey, target.DisplayName })
			{
				if (string.IsNullOrWhiteSpace(dev)) continue;
				string? found = TryWcsGetDefault(scope, dev);
				if (!string.IsNullOrWhiteSpace(found))
				{
					return found;
				}
			}
		}
		return string.Empty;
	}

	private static string? TryWcsGetDefault(WcsProfileManagementScope scope, string deviceName)
	{
		try
		{
			if (!WcsGetDefaultColorProfileSize(scope, deviceName, ColorProfileType.Icc, ColorProfileSubType.None, 0, out uint cb) || cb == 0 || cb > 4096)
			{
				return null;
			}
			nint buf = Marshal.AllocHGlobal((int)cb);
			try
			{
				if (WcsGetDefaultColorProfile(scope, deviceName, ColorProfileType.Icc, ColorProfileSubType.None, 0, cb, buf))
				{
					string? val = Marshal.PtrToStringUni(buf);
					return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
				}
			}
			finally
			{
				Marshal.FreeHGlobal(buf);
			}
		}
		catch
		{
		}
		return null;
	}

	public static ColorProfileListResult ListProfiles()
	{
		string dir = GetColorDirectory();
		var profiles = new List<string>();
		try
		{
			if (Directory.Exists(dir))
			{
				foreach (string file in Directory.EnumerateFiles(dir))
				{
					string ext = Path.GetExtension(file);
					if (ext.Equals(".icc", StringComparison.OrdinalIgnoreCase) || ext.Equals(".icm", StringComparison.OrdinalIgnoreCase))
					{
						profiles.Add(Path.GetFileName(file));
					}
				}
				profiles.Sort(StringComparer.OrdinalIgnoreCase);
			}
		}
		catch (Exception ex)
		{
			return new ColorProfileListResult(false, "主显示器", string.Empty, dir, profiles, "读取色彩目录失败: " + ex.Message);
		}
		PrimaryDisplayTarget target = GetPrimaryDisplayTarget();
		string active = ReadActiveProfileName(target);
		return new ColorProfileListResult(true, target.FriendlyName, active, dir, profiles, string.Empty, FormatTargetId(target));
	}

	public static bool ApplyProfile(string? fileName, out string message, string? expectedTargetId = null)
	{
		PrimaryDisplayTarget target = GetPrimaryDisplayTarget();
		string deviceKey = !string.IsNullOrWhiteSpace(target.MonitorKey) ? target.MonitorKey : target.DisplayName;
		string dir = GetColorDirectory();

		if (!target.HasDisplayConfig) { message = "主屏匹配失败或存在镜像屏，未修改校色"; return false; }
		if (string.IsNullOrWhiteSpace(expectedTargetId) || !IsTargetIdentityMatched(expectedTargetId, FormatTargetId(target))) { message = "主显示器身份未确认或已变化，已取消本次校色修改，请重新读取主屏后重试"; return false; }
		if (string.IsNullOrWhiteSpace(fileName))
		{
			bool cleared = false;
			string prev = ReadUserProfile(target) ?? "";
			if (target.HasDisplayConfig && !string.IsNullOrWhiteSpace(prev))
			{
				try
				{
					int hr = ColorProfileRemoveDisplayAssociation(WcsProfileManagementScope.CurrentUser, prev, target.AdapterLuid, target.SourceId, false);
					if (hr == 0) cleared = true;
				}
				catch { }
			}
			if (!cleared)
			{
				try { cleared = WcsSetDefaultColorProfile(WcsProfileManagementScope.CurrentUser, deviceKey, ColorProfileType.Icc, ColorProfileSubType.None, 0, null); }
				catch { }
			}
			var after = ReadUserProfile(target);
			bool confirmed = cleared && after != null && (after.Length == 0 || !string.Equals(after, prev, StringComparison.OrdinalIgnoreCase));
			message = confirmed ? "已移除当前用户校色关联" : "未能确认校色已恢复，请在系统颜色管理中核对";
			return confirmed;
		}

		string cleanName = Path.GetFileName(fileName.Trim());
		string fullPath = Path.Combine(dir, cleanName);
		if (!File.Exists(fullPath))
		{
			message = $"未找到校色文件：{cleanName}";
			return false;
		}

		bool ok = false;
		string lastErr = string.Empty;
		if (target.HasDisplayConfig)
		{
			try
			{
				int hrAdd = ColorProfileAddDisplayAssociation(WcsProfileManagementScope.CurrentUser, cleanName, target.AdapterLuid, target.SourceId, true, false);
				int hrDef = ColorProfileSetDisplayDefaultAssociation(WcsProfileManagementScope.CurrentUser, cleanName, ColorProfileType.Icc, ColorProfileSubType.None, target.AdapterLuid, target.SourceId);
				if (hrAdd == 0 || hrDef == 0)
				{
					ok = true;
				}
				else
				{
					lastErr = $"hrAdd=0x{hrAdd:X8} hrDef=0x{hrDef:X8}";
				}
			}
			catch (EntryPointNotFoundException)
			{
			}
			catch (Exception ex)
			{
				lastErr = ex.Message;
			}
		}

		if (!ok)
		{
			try
			{
				if (WcsSetDefaultColorProfile(WcsProfileManagementScope.CurrentUser, deviceKey, ColorProfileType.Icc, ColorProfileSubType.None, 0, cleanName))
				{
					ok = true;
				}
				else
				{
					lastErr = $"win32Err={Marshal.GetLastWin32Error()}";
				}
			}
			catch (Exception ex)
			{
				lastErr = ex.Message;
			}
		}

		if (ok && !string.Equals(ReadUserProfile(target), cleanName, StringComparison.OrdinalIgnoreCase))
		{
			ok = false;
			lastErr = "当前用户校色文件回读不一致";
		}
		message = ok ? $"已应用校色文件：{cleanName}" : $"应用校色文件失败（{lastErr}）";
		return ok;
	}

	public static bool ImportProfile(string sourcePath, out string installedFileName, out string message, string? expectedTargetId = null)
	{
		installedFileName = string.Empty;
		PrimaryDisplayTarget target = GetPrimaryDisplayTarget();
		if (!target.HasDisplayConfig)
		{
			message = "主屏匹配失败或存在镜像屏，未导入校色";
			return false;
		}
		if (!IsTargetIdentityMatched(expectedTargetId, FormatTargetId(target)))
		{
			message = "主显示器已变化，已取消本次校色修改，请确认当前主屏后重试";
			return false;
		}
		if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
		{
			message = "校色文件不存在";
			return false;
		}
		string ext = Path.GetExtension(sourcePath);
		if (!ext.Equals(".icc", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".icm", StringComparison.OrdinalIgnoreCase))
		{
			message = "仅支持 .icc 或 .icm 校色文件";
			return false;
		}
		string fileName = Path.GetFileName(sourcePath);
		string dstPath = Path.Combine(GetColorDirectory(), fileName);
		try
		{
			static bool SameFile(string a, string b)
			{
				using var x = File.OpenRead(a);
				using var y = File.OpenRead(b);
				return x.Length == y.Length && System.Security.Cryptography.SHA256.HashData(x).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(y));
			}
			if (File.Exists(dstPath) && !SameFile(sourcePath, dstPath))
			{ message = "已有内容不同的同名校色文件，请改名重试"; return false; }
			if (!File.Exists(dstPath) && !InstallColorProfileW(null, sourcePath))
			{ message = "系统拒绝安装校色文件"; return false; }
			if (!File.Exists(dstPath) || !SameFile(sourcePath, dstPath))
			{ message = "安装文件核对失败"; return false; }
			installedFileName = fileName;
			return ApplyProfile(fileName, out message, expectedTargetId);
		}
		catch (Exception ex)
		{
			message = "导入校色文件失败: " + ex.Message;
			return false;
		}
	}
}
