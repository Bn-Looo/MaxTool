using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using MaxTool.Core.Config;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

public sealed class TouchscreenAndGestureService : IDisposable
{
	private struct SpDevInfoData
	{
		public uint CbSize;

		public Guid ClassGuid;

		public uint DevInst;

		public nint Reserved;
	}

	private struct SpDeviceInterfaceData
	{
		public uint CbSize;

		public Guid InterfaceClassGuid;

		public uint Flags;

		public nint Reserved;
	}

	private struct SpClassInstallHeader
	{
		public uint CbSize;

		public uint InstallFunction;
	}

	private struct SpPropChangeParams
	{
		public SpClassInstallHeader ClassInstallHeader;

		public uint StateChange;

		public uint Scope;

		public uint HwProfile;
	}

	private struct HidpCaps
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

	private const uint DigcfPresent = 2u;

	private const uint DigcfAllClasses = 4u;

	private const uint DigcfDeviceInterface = 16u;

	private const uint DifPropertyChange = 18u;

	private const uint DicsEnable = 1u;

	private const uint DicsDisable = 2u;

	private const uint DicsFlagGlobal = 1u;

	private const uint SpdrpDeviceDesc = 0u;

	private const uint SpdrpFriendlyName = 12u;

	private const uint FileShareRead = 1u;

	private const uint FileShareWrite = 2u;

	private const uint OpenExisting = 3u;

	private const ushort HidUsagePageDigitizer = 13;

	private const ushort HidUsageTouchScreen = 4;

	private const ushort HidUsageTouchPad = 5;

	private readonly object _lock = new object();

	private readonly string _stateFile;

	private readonly HashSet<string> _lockedInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private bool _touchLocked;

	private bool _disposed;

	public bool IsTouchscreenLocked
	{
		get
		{
			lock (_lock)
			{
				return _touchLocked;
			}
		}
	}

	[DllImport("hid.dll", SetLastError = true)]
	private static extern void HidD_GetHidGuid(out Guid hidGuid);

	[DllImport("hid.dll", SetLastError = true)]
	private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out nint preparsedData);

	[DllImport("hid.dll", SetLastError = true)]
	private static extern bool HidD_FreePreparsedData(nint preparsedData);

	[DllImport("hid.dll", SetLastError = true)]
	private static extern int HidP_GetCaps(nint preparsedData, out HidpCaps capabilities);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint SetupDiGetClassDevs(ref Guid classGuid, nint enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint SetupDiGetClassDevs(nint classGuid, string? enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceInterfaceDetail(nint deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData, nint detailData, uint detailDataSize, out uint requiredSize, ref SpDevInfoData deviceInfoData);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInfo(nint deviceInfoSet, uint memberIndex, ref SpDevInfoData deviceInfoData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceInstanceId(nint deviceInfoSet, ref SpDevInfoData deviceInfoData, StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceRegistryProperty(nint deviceInfoSet, ref SpDevInfoData deviceInfoData, uint property, out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiSetClassInstallParams(nint deviceInfoSet, ref SpDevInfoData deviceInfoData, ref SpPropChangeParams classInstallParams, int classInstallParamsSize);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiCallClassInstaller(uint installFunction, nint deviceInfoSet, ref SpDevInfoData deviceInfoData);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	public TouchscreenAndGestureService()
	{
		_stateFile = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "touchlock-state.json");
		RecoverStaleLockIfAny();
	}

	private void RecoverStaleLockIfAny()
	{
		try
		{
			if (File.Exists(_stateFile))
			{
				List<string>? list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_stateFile));
				if (list != null)
				{
					_lockedInstances.UnionWith(list);
					RestoreTrackedLocked();
				}
			}
		}
		catch
		{
		}
	}

	public (bool Ok, bool Locked, int AffectedCount, string Message) SetTouchscreenLocked(bool lockTouch)
	{
		lock (_lock)
		{
			if (lockTouch)
			{
				List<string> list = FindTouchscreenInstanceIds();
				if (list.Count == 0)
				{
					return (Ok: false, Locked: _touchLocked, AffectedCount: 0, Message: "未检测到可用的 HID 触摸屏设备（已自动保护触控板）");
				}
				if (_touchLocked)
				{
					return (Ok: false, Locked: true, AffectedCount: 0, Message: "请先解锁现有触屏再试。");
				}
				_lockedInstances.UnionWith(list);
				if (!PersistLockedIdsLocked())
				{
					_lockedInstances.Clear();
					return (Ok: false, Locked: false, AffectedCount: 0, Message: "无法保存恢复记录，未锁定触摸屏。");
				}
				_touchLocked = true;
				HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				int num = ChangeDevicesStateByInstanceIds(list, enable: false, hashSet);
				if (!hashSet.SetEquals(list))
				{
					RestoreTrackedLocked();
					return (Ok: false, Locked: _touchLocked, AffectedCount: num, Message: _touchLocked ? "锁定未完成，仍有触屏待恢复，请重试解锁。" : "锁定未完成，已还原。");
				}
				return (Ok: true, Locked: true, AffectedCount: num, Message: $"已锁定触摸屏（{num} 个触屏节点，触控板正常可用）");
			}
			if (_lockedInstances.Count == 0)
			{
				_lockedInstances.UnionWith(FindDisabledTouchscreenInstanceIdsByName());
			}
			int item = RestoreTrackedLocked();
			if (_touchLocked)
			{
				return (Ok: false, Locked: true, AffectedCount: item, Message: $"仍有 {_lockedInstances.Count} 个触屏节点未确认恢复，请重试解锁。");
			}
			return (Ok: true, Locked: false, AffectedCount: item, Message: "触摸屏锁已解除");
		}
	}

	private static List<string> FindTouchscreenInstanceIds()
	{
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HidD_GetHidGuid(out var hidGuid);
		nint num = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 18u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return list;
		}
		try
		{
			uint num2 = 0u;
			while (true)
			{
				SpDeviceInterfaceData spDeviceInterfaceData = default(SpDeviceInterfaceData);
				spDeviceInterfaceData.CbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>();
				SpDeviceInterfaceData deviceInterfaceData = spDeviceInterfaceData;
				if (!SetupDiEnumDeviceInterfaces(num, IntPtr.Zero, ref hidGuid, num2++, ref deviceInterfaceData))
				{
					break;
				}
				SpDevInfoData spDevInfoData = default(SpDevInfoData);
				spDevInfoData.CbSize = (uint)Marshal.SizeOf<SpDevInfoData>();
				SpDevInfoData deviceInfoData = spDevInfoData;
				SetupDiGetDeviceInterfaceDetail(num, ref deviceInterfaceData, IntPtr.Zero, 0u, out var requiredSize, ref deviceInfoData);
				if (requiredSize == 0 || requiredSize > 4096)
				{
					continue;
				}
				nint num3 = Marshal.AllocHGlobal((int)requiredSize);
				try
				{
					Marshal.WriteInt32(num3, (IntPtr.Size == 8) ? 8 : 6);
					if (!SetupDiGetDeviceInterfaceDetail(num, ref deviceInterfaceData, num3, requiredSize, out var _, ref deviceInfoData))
					{
						continue;
					}
					string? text = Marshal.PtrToStringUni(IntPtr.Add(num3, 4));
					if (!string.IsNullOrWhiteSpace(text) && IsHidTouchscreenNotTouchpad(text))
					{
						string? text2 = ReadInstanceId(num, ref deviceInfoData);
						if (!string.IsNullOrWhiteSpace(text2) && hashSet.Add(text2))
						{
							list.Add(text2);
						}
					}
				}
				finally
				{
					Marshal.FreeHGlobal(num3);
				}
			}
			return list;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
	}

	private static bool IsHidTouchscreenNotTouchpad(string devicePath)
	{
		using SafeFileHandle safeFileHandle = CreateFile(devicePath, 0u, 3u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
		if (safeFileHandle.IsInvalid)
		{
			return false;
		}
		if (!HidD_GetPreparsedData(safeFileHandle, out var preparsedData) || preparsedData == IntPtr.Zero)
		{
			return false;
		}
		try
		{
			if (HidP_GetCaps(preparsedData, out var capabilities) < 0)
			{
				return false;
			}
			if (capabilities.UsagePage != 13)
			{
				return false;
			}
			if (capabilities.Usage == 5)
			{
				return false;
			}
			return capabilities.Usage == 4;
		}
		finally
		{
			HidD_FreePreparsedData(preparsedData);
		}
	}

	private static List<string> FindDisabledTouchscreenInstanceIdsByName()
	{
		List<string> list = new List<string>();
		nint num = SetupDiGetClassDevs(IntPtr.Zero, "HID", IntPtr.Zero, 4u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return list;
		}
		try
		{
			uint num2 = 0u;
			while (true)
			{
				SpDevInfoData spDevInfoData = default(SpDevInfoData);
				spDevInfoData.CbSize = (uint)Marshal.SizeOf<SpDevInfoData>();
				SpDevInfoData deviceInfoData = spDevInfoData;
				if (!SetupDiEnumDeviceInfo(num, num2++, ref deviceInfoData))
				{
					break;
				}
				string text = ReadRegStringProperty(num, ref deviceInfoData, 0u);
				string text2 = ReadRegStringProperty(num, ref deviceInfoData, 12u);
				string text3 = text + " " + text2;
				bool num3 = text3.Contains("touch screen", StringComparison.OrdinalIgnoreCase) || text3.Contains("touchscreen", StringComparison.OrdinalIgnoreCase) || text3.Contains("触摸屏", StringComparison.OrdinalIgnoreCase) || text3.Contains("觸控螢幕", StringComparison.OrdinalIgnoreCase);
				bool flag = text3.Contains("touch pad", StringComparison.OrdinalIgnoreCase) || text3.Contains("touchpad", StringComparison.OrdinalIgnoreCase) || text3.Contains("触控板", StringComparison.OrdinalIgnoreCase);
				if (num3 && !flag && ConfirmDevice(deviceInfoData.DevInst, enabled: false))
				{
					string? text4 = ReadInstanceId(num, ref deviceInfoData);
					if (!string.IsNullOrWhiteSpace(text4))
					{
						list.Add(text4);
					}
				}
			}
			return list;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
	}

	private int RestoreTrackedLocked()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int result = ChangeDevicesStateByInstanceIds(_lockedInstances, enable: true, hashSet);
		_lockedInstances.ExceptWith(hashSet);
		_touchLocked = _lockedInstances.Count != 0;
		if (_touchLocked)
		{
			PersistLockedIdsLocked();
			return result;
		}
		ClearPersistedIdsLocked();
		return result;
	}

	[DllImport("cfgmgr32.dll")]
	private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

	private static bool ConfirmDevice(uint instance, bool enabled)
	{
		if (CM_Get_DevNode_Status(out var status, out var problem, instance, 0u) == 0)
		{
			if (!enabled)
			{
				return problem == 22;
			}
			if ((status & 8u) != 0)
			{
				return problem == 0;
			}
			return false;
		}
		return false;
	}

	private static int ChangeDevicesStateByInstanceIds(IEnumerable<string> instanceIds, bool enable, HashSet<string> confirmed)
	{
		HashSet<string> hashSet = new HashSet<string>(instanceIds, StringComparer.OrdinalIgnoreCase);
		if (hashSet.Count == 0)
		{
			return 0;
		}
		nint num = SetupDiGetClassDevs(IntPtr.Zero, "HID", IntPtr.Zero, 4u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return 0;
		}
		int num2 = 0;
		try
		{
			uint num3 = 0u;
			while (true)
			{
				SpDevInfoData spDevInfoData = default(SpDevInfoData);
				spDevInfoData.CbSize = (uint)Marshal.SizeOf<SpDevInfoData>();
				SpDevInfoData deviceInfoData = spDevInfoData;
				if (!SetupDiEnumDeviceInfo(num, num3++, ref deviceInfoData))
				{
					break;
				}
				string? text = ReadInstanceId(num, ref deviceInfoData);
				if (string.IsNullOrWhiteSpace(text) || !hashSet.Contains(text))
				{
					continue;
				}
				if (enable && ConfirmDevice(deviceInfoData.DevInst, enabled: true))
				{
					confirmed.Add(text);
					continue;
				}
				SpPropChangeParams spPropChangeParams = default(SpPropChangeParams);
				spPropChangeParams.ClassInstallHeader = new SpClassInstallHeader
				{
					CbSize = (uint)Marshal.SizeOf<SpClassInstallHeader>(),
					InstallFunction = 18u
				};
				spPropChangeParams.StateChange = (enable ? 1u : 2u);
				spPropChangeParams.Scope = 1u;
				spPropChangeParams.HwProfile = 0u;
				SpPropChangeParams classInstallParams = spPropChangeParams;
				if (!SetupDiSetClassInstallParams(num, ref deviceInfoData, ref classInstallParams, Marshal.SizeOf<SpPropChangeParams>()) || !SetupDiCallClassInstaller(18u, num, ref deviceInfoData))
				{
					continue;
				}
				for (int i = 0; i < 6; i++)
				{
					if (ConfirmDevice(deviceInfoData.DevInst, enable))
					{
						confirmed.Add(text);
						num2++;
						break;
					}
					Thread.Sleep(40);
				}
			}
			return num2;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
	}

	private static string? ReadInstanceId(nint devInfo, ref SpDevInfoData devData)
	{
		StringBuilder stringBuilder = new StringBuilder(512);
		if (!SetupDiGetDeviceInstanceId(devInfo, ref devData, stringBuilder, (uint)stringBuilder.Capacity, out var _))
		{
			return null;
		}
		return stringBuilder.ToString();
	}

	private static string ReadRegStringProperty(nint devInfo, ref SpDevInfoData devData, uint prop)
	{
		byte[] array = new byte[512];
		if (!SetupDiGetDeviceRegistryProperty(devInfo, ref devData, prop, out var _, array, (uint)array.Length, out var requiredSize) || requiredSize < 2)
		{
			return string.Empty;
		}
		return Encoding.Unicode.GetString(array, 0, (int)Math.Min(requiredSize, (uint)array.Length)).TrimEnd('\0');
	}

	private bool PersistLockedIdsLocked()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_stateFile) ?? ".");
			string text = _stateFile + ".new";
			File.WriteAllText(text, JsonSerializer.Serialize(_lockedInstances.ToList()));
			File.Move(text, _stateFile, overwrite: true);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private void ClearPersistedIdsLocked()
	{
		try
		{
			if (File.Exists(_stateFile))
			{
				File.Delete(_stateFile);
            }
        }
        catch
        {
            // Replace stale IDs by an empty record if deleting the record failed.
            if (_lockedInstances.Count == 0 && !PersistLockedIdsLocked())
                throw new IOException("触屏恢复记录清除失败，请重试");
        }
	}

	public static bool GetEdgeSwipeDisabled()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Policies\\Microsoft\\Windows\\EdgeUI");
			object? obj = registryKey?.GetValue("AllowEdgeSwipe");
			if (obj is int && (int)obj == 0)
			{
				return true;
			}
			using RegistryKey? registryKey2 = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\ImmersiveShell\\EdgeUI");
			if (registryKey2?.GetValue("DisableTLCorner") is int num && num == 1)
			{
				return true;
			}
		}
		catch
		{
		}
		return false;
	}

	public static (bool Ok, bool Disabled, string Message) SetEdgeSwipeDisabled(bool disable)
	{
		bool flag = false;
		bool flag2 = false;
		try
		{
			using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\ImmersiveShell\\EdgeUI");
			registryKey?.SetValue("DisableTLCorner", disable ? 1 : 0, RegistryValueKind.DWord);
			flag = registryKey?.GetValue("DisableTLCorner") is int corner && corner==(disable?1:0);
		}
		catch
		{
		}
		try
		{
			using RegistryKey registryKey2 = Registry.LocalMachine.CreateSubKey("SOFTWARE\\Policies\\Microsoft\\Windows\\EdgeUI");
			registryKey2?.SetValue("AllowEdgeSwipe", (!disable) ? 1 : 0, RegistryValueKind.DWord);
			flag2 = registryKey2?.GetValue("AllowEdgeSwipe") is int swipe && swipe==(disable?0:1);
		}
		catch
		{
		}
		if (!flag || !flag2)
		{
			return (Ok: false, Disabled: GetEdgeSwipeDisabled(), Message: "写入系统边缘手势注册表失败，请以管理员权限重试");
		}
		string item = (flag2 ? (disable ? "已禁用 Windows 屏幕边缘滑动手势（防游戏误触）" : "已恢复 Windows 屏幕边缘滑动手势") : (disable ? "已写入当前用户边缘手势禁用（全局策略需管理员权限）" : "已恢复当前用户边缘手势"));
		return (Ok: true, Disabled: disable, Message: item);
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		try
		{
			if (IsTouchscreenLocked)
			{
				SetTouchscreenLocked(lockTouch: false);
			}
		}
		catch
		{
		}
	}
}
