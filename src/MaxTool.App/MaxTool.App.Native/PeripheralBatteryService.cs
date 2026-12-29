using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

public sealed class PeripheralBatteryItem
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string ModelName { get; set; } = string.Empty;
	public string Kind { get; set; } = "other";
	public int Percent { get; set; }
	public bool IsEstimated { get; set; }
	public bool PossiblyDuplicate { get; set; }
	public string LevelText { get; set; } = string.Empty;
	public string Source { get; set; } = "bluetooth";
	public bool IsCharging { get; set; }
}

/// <summary>
/// 低开销外设电量读取服务（25 秒节流 + 后台异步刷新，不阻塞主遥测）：
/// - 蓝牙键鼠 / 耳机 / 手柄（Windows PnP DEVPKEY_Bluetooth_Battery）
/// - Xbox 无线手柄（XInputGetBatteryInformation）
/// - Joy-Con 左右手柄（经 JoyConMergeService 回调）
/// 不支持 2.4G 私有接收器键鼠。
/// </summary>
public sealed class PeripheralBatteryService
{
	private const int RefreshIntervalMs = 25000;
	private const uint DIGCF_PRESENT = 0x00000002;
	private const uint DIGCF_ALLCLASSES = 0x00000004;
	private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
	private const uint GENERIC_READ = 0x80000000;
	private const uint GENERIC_WRITE = 0x40000000;
	private const uint FILE_SHARE_READ = 0x00000001;
	private const uint FILE_SHARE_WRITE = 0x00000002;
	private const uint OPEN_EXISTING = 3;
	private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
	private const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040;
	private const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044;
	private const uint IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;
	private const uint BATTERY_SYSTEM_BATTERY = 0x80000000;

	private const uint BATTERY_CHARGING = 0x00000004;
	private static readonly Guid GuidDevInterfaceBattery = new Guid("72631E54-78A4-11D0-BCF7-00AA00B7B32A");
	private static readonly Guid GuidDevInterfaceHid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
	private const uint DEVPROP_TYPE_BYTE = 0x00000003;
	private const uint DEVPROP_TYPE_UINT32 = 0x00000007;
	private const uint DEVPROP_TYPE_GUID = 0x0000000D;
	private const uint DEVPROP_TYPE_BOOLEAN = 0x00000011;
	private const uint DEVPROP_TYPE_STRING = 0x00000012;
	private const uint DEVPROP_TYPE_STRING_LIST = 0x00002012;
	private const uint DN_HAS_PROBLEM = 0x00000400;
	private const uint CM_PROB_DISABLED = 22;

	private const int ErrorInsufficientBuffer = 122;
	private const uint MaxDynamicPropertyBytes = 65536;
	private static readonly Guid RootContainerId = new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF");

	private static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery = new DEVPROPKEY
	{
		fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
		pid = 2
	};

	private static readonly DEVPROPKEY DEVPKEY_Bluetooth_ClassOfDevice = new DEVPROPKEY
	{
		fmtid = new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"),
		pid = 10
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new DEVPROPKEY
	{
		fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
		pid = 14
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new DEVPROPKEY
	{
		fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
		pid = 2
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_HardwareIds = new DEVPROPKEY
	{
		fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
		pid = 3
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_Class = new DEVPROPKEY
	{
		fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
		pid = 9
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_ContainerId = new DEVPROPKEY
	{
		fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
		pid = 2
	};

	private static readonly DEVPROPKEY DEVPKEY_Device_IsPresent = new DEVPROPKEY
	{
		fmtid = new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"),
		pid = 5
	};

	[StructLayout(LayoutKind.Sequential)]
	private struct DEVPROPKEY
	{
		public Guid fmtid;
		public uint pid;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct SP_DEVINFO_DATA
	{
		public uint cbSize;
		public Guid ClassGuid;
		public uint DevInst;
		public IntPtr Reserved;
	}

	private sealed class RawBtBatteryNode
	{
		public string Key { get; set; } = string.Empty;
		public string ModelName { get; set; } = string.Empty;
		public Guid ContainerId { get; set; }
		public uint ClassOfDevice { get; set; }
		public int Percent { get; set; }
		public bool IsCharging { get; set; }
        public bool IsBatteryInterface { get; set; }
    }

	[StructLayout(LayoutKind.Sequential)]
	private struct SP_DEVICE_INTERFACE_DATA
	{
		public uint cbSize;
		public Guid InterfaceClassGuid;
		public uint Flags;
		public IntPtr Reserved;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BATTERY_QUERY_INFORMATION
	{
		public uint BatteryTag;
		public int InformationLevel;
		public int AtRate;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BATTERY_INFORMATION
	{
		public uint Capabilities;
		public byte Technology;
		public byte Reserved0;
		public byte Reserved1;
		public byte Reserved2;
		public uint Chemistry;
		public uint DesignedCapacity;
		public uint FullChargedCapacity;
		public uint DefaultAlert1;
		public uint DefaultAlert2;
		public uint CriticalBias;
		public uint CycleCount;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BATTERY_WAIT_STATUS
	{
		public uint BatteryTag;
		public uint Timeout;
		public uint PowerState;
		public uint LowCapacity;
		public uint HighCapacity;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BATTERY_STATUS
	{
		public uint PowerState;
		public uint Capacity;
		public uint Voltage;
		public int Rate;
	}

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr SetupDiGetClassDevsW(ref Guid ClassGuid, string? Enumerator, IntPtr hwndParent, uint Flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, byte[]? DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, ref SP_DEVINFO_DATA DeviceInfoData);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, ref uint lpInBuffer, uint nInBufferSize, out uint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, ref BATTERY_QUERY_INFORMATION lpInBuffer, uint nInBufferSize, out BATTERY_INFORMATION lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, ref BATTERY_WAIT_STATUS lpInBuffer, uint nInBufferSize, out BATTERY_STATUS lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern unsafe bool ReadFile(SafeFileHandle hFile, byte* lpBuffer, uint nNumberOfBytesToRead, IntPtr lpNumberOfBytesRead, NativeOverlapped* lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern unsafe bool GetOverlappedResult(SafeFileHandle hFile, NativeOverlapped* lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr SetupDiGetClassDevsW(IntPtr ClassGuid, string? Enumerator, IntPtr hwndParent, uint Flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInfo(IntPtr DeviceInfoSet, uint MemberIndex, ref SP_DEVINFO_DATA DeviceInfoData);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDevicePropertyW(
		IntPtr DeviceInfoSet,
		ref SP_DEVINFO_DATA DeviceInfoData,
		ref DEVPROPKEY PropertyKey,
		out uint PropertyType,
		byte[]? PropertyBuffer,
		uint PropertyBufferSize,
		out uint RequiredSize,
		uint Flags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags);

	private readonly object _cacheLock = new object();
	private List<PeripheralBatteryItem> _cached = new List<PeripheralBatteryItem>();
	private long _lastRefreshTickMs = -RefreshIntervalMs;
	private int _refreshInFlight;
	private long _requestSequence;
	private long _publishedSequence;
	private long _lastSuccessfulRefreshMs = -3L * RefreshIntervalMs;
	private Func<List<PeripheralBatteryItem>>? _joyConProvider;

	public void RegisterJoyConProvider(Func<List<PeripheralBatteryItem>>? provider)
	{
		_joyConProvider = provider;
	}

	public List<PeripheralBatteryItem> GetSnapshotAndTriggerBackgroundRefresh() => GetSnapshotAndTriggerBackgroundRefresh(out _);

	public List<PeripheralBatteryItem> GetSnapshotAndTriggerBackgroundRefresh(out long generation, bool refresh = true)
	{
		long now = Environment.TickCount64;
		lock (_cacheLock)
		{
			if (now - _lastSuccessfulRefreshMs > 2L * RefreshIntervalMs && _cached.Count != 0)
			{
				_cached = new List<PeripheralBatteryItem>();
				_publishedSequence = Interlocked.Increment(ref _requestSequence);
			}
		}
		// Invalidate stale generations before the fresh background request obtains its sequence.
		if (refresh && now - Interlocked.Read(ref _lastRefreshTickMs) >= RefreshIntervalMs)
		{
			TriggerBackgroundRefresh();
		}
		lock (_cacheLock)
		{
			generation = _publishedSequence;
			return _cached.ToList();
		}
	}

	public List<PeripheralBatteryItem> RefreshNow() => RefreshNow(out _);

	public List<PeripheralBatteryItem> RefreshNow(out long generation)
	{
		long request = Interlocked.Increment(ref _requestSequence);
		List<PeripheralBatteryItem> fresh = CollectAll();
		lock (_cacheLock)
		{
			// A slow collection that started earlier cannot undo a newer report.
			if (request >= _publishedSequence)
			{
				_publishedSequence = request;
				_cached = fresh;
				_lastSuccessfulRefreshMs = Environment.TickCount64;
				Interlocked.Exchange(ref _lastRefreshTickMs, _lastSuccessfulRefreshMs);
			}
			generation = _publishedSequence;
			return _cached.ToList();
		}
	}

	private void TriggerBackgroundRefresh()
	{
		if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				RefreshNow();
			}
			catch
			{
				Interlocked.Exchange(ref _lastRefreshTickMs, Environment.TickCount64);
			}
			finally
			{
				Interlocked.Exchange(ref _refreshInFlight, 0);
			}
		});
	}

	private List<PeripheralBatteryItem> CollectAll()
	{
		List<PeripheralBatteryItem> result = new List<PeripheralBatteryItem>();
		HashSet<string> seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		long collectDeadlineMs = Environment.TickCount64 + 1800L;

		// 1. 蓝牙 PnP 外设电量（结合 ContainerId 兄弟类 + 蓝牙 CoD + 型号关键词识别）
		try
		{
			foreach (PeripheralBatteryItem bt in CollectBluetoothBatteries())
			{
				string key = !string.IsNullOrEmpty(bt.Id)
					? bt.Id
					: "bt:" + NormalizeDedupKey(bt.ModelName.Length > 0 ? bt.ModelName : bt.Name);
				if (seenKeys.Add(key))
				{
					result.Add(bt);
				}
				if (Environment.TickCount64 >= collectDeadlineMs)
				{
					break;
				}
			}
		}
		catch
		{
		}

		// 2. XInput 无线手柄（仅在有明确 Xbox/XInput 匹配证据时去重，不盲跳槽 0）
		if (Environment.TickCount64 < collectDeadlineMs)
		try
		{
			foreach (var (slot, batteryType, batteryLevel) in XInputInterop.TryReadWirelessBatteryStates())
			{
				bool possibleDuplicate = HasUnresolvedXInputPeer(result);
				var (pct, text) = MapXInputLevel(batteryLevel);
				string model = slot == 0 ? "Xbox 无线手柄" : $"Xbox 无线手柄 #{slot + 1}";
				result.Add(new PeripheralBatteryItem
				{
					Id = $"xinput:{slot}",
					Name = model,
					ModelName = model,
					Kind = "gamepad",
					Percent = pct,
					IsEstimated = true,
					PossiblyDuplicate = possibleDuplicate,
					LevelText = text,
					Source = "xinput",
					IsCharging = false
				});
			}
		}
		catch
		{
		}

		// 3. Joy-Con 左右手柄
		if (Environment.TickCount64 < collectDeadlineMs)
		try
		{
			var provider = _joyConProvider;
			if (provider != null)
			{
				List<PeripheralBatteryItem>? jc = provider();
				if (jc != null)
				{
					foreach (PeripheralBatteryItem item in jc)
					{
						if (item != null && item.Percent >= 0 && seenKeys.Add("jc:" + item.Id))
						{
							if (string.IsNullOrWhiteSpace(item.ModelName))
							{
								item.ModelName = item.Name;
							}
							item.PossiblyDuplicate = result.Any(b => b.Source == "bluetooth" && b.Kind == "gamepad" && (b.ModelName.Contains("Joy-Con", StringComparison.OrdinalIgnoreCase) || b.ModelName.Contains("JoyCon", StringComparison.OrdinalIgnoreCase)));
							result.Add(item);
						}
					}
				}
			}
		}
		catch
		{
		}

		AssignFriendlyChineseNames(result);
		return result;
	}

	private static void AssignFriendlyChineseNames(List<PeripheralBatteryItem> items)
	{
		if (items.Count == 0) return;

		static string BaseZhName(string kind) => kind switch
		{
			"gamepad" => "手柄",
			"mouse" => "鼠标",
			"keyboard" => "键盘",
			"audio" => "耳机",
			_ => "外设"
		};

		// 同类按数量决定是否加编号（1 台直接叫「手柄 / 鼠标 / 耳机」，≥2 台叫「鼠标1 / 鼠标2」）
		Dictionary<string, int> totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var it in items)
		{
			if (it.Source == "joycon") continue;
			string k = string.IsNullOrEmpty(it.Kind) ? "other" : it.Kind;
			totals[k] = totals.TryGetValue(k, out int c) ? c + 1 : 1;
		}

		Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var it in items)
		{
			if (string.IsNullOrWhiteSpace(it.ModelName))
			{
				it.ModelName = it.Name;
			}
			if (it.Source == "joycon")
			{
				it.DisplayName = it.Name.Contains("(L)", StringComparison.OrdinalIgnoreCase)
					? "左Joy-Con"
					: (it.Name.Contains("(R)", StringComparison.OrdinalIgnoreCase) ? "右Joy-Con" : "Joy-Con 手柄");
				continue;
			}
			string k = string.IsNullOrEmpty(it.Kind) ? "other" : it.Kind;
			int idx = seen.TryGetValue(k, out int s) ? s + 1 : 1;
			seen[k] = idx;
			string baseName = BaseZhName(k);
			it.DisplayName = totals.TryGetValue(k, out int tot) && tot > 1 ? $"{baseName}{idx}" : baseName;
		}

		// 排序：手柄 → 鼠标 → 键盘 → 耳机 → 其他，同类按编号顺序
		static int KindRank(string kind) => kind switch
		{
			"gamepad" => 0,
			"mouse" => 1,
			"keyboard" => 2,
			"audio" => 3,
			_ => 4
		};
		items.Sort((a, b) =>
		{
			int cmp = KindRank(a.Kind).CompareTo(KindRank(b.Kind));
			if (cmp != 0) return cmp;
			return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
		});
	}

	private static (int Percent, string Text) MapXInputLevel(byte level)
	{
		return level switch
		{
			0 => (10, "极低"),
			1 => (35, "偏低"),
			2 => (70, "中等"),
			3 => (100, "充足"),
			_ => (-1, "未知")
		};
	}

	private static List<PeripheralBatteryItem> CollectBluetoothBatteries()
	{
		Dictionary<string, RawBtBatteryNode> batteryNodes = new Dictionary<string, RawBtBatteryNode>(StringComparer.OrdinalIgnoreCase);
		Dictionary<Guid, string> containerKindHints = new Dictionary<Guid, string>();
		Dictionary<Guid, uint> containerCod = new Dictionary<Guid, uint>();
		Dictionary<Guid, string> containerBestNames = new Dictionary<Guid, string>();

		IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
		if (set == IntPtr.Zero || set == new IntPtr(-1))
		{
			return new List<PeripheralBatteryItem>();
		}
		try
		{
			SP_DEVINFO_DATA data = new SP_DEVINFO_DATA
			{
				cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>()
			};
			uint index = 0;
			byte[] byteBuf = new byte[32];
			byte[] strBuf = new byte[1024];

			while (SetupDiEnumDeviceInfo(set, index++, ref data))
			{
				if (CM_Get_DevNode_Status(out uint status, out uint problem, data.DevInst, 0) != 0)
				{
					continue;
				}
				if ((status & DN_HAS_PROBLEM) != 0 && problem == CM_PROB_DISABLED)
				{
					continue;
				}

				Guid cid = ReadGuidProperty(set, ref data, DEVPKEY_Device_ContainerId, byteBuf);
				string devClass = ReadStringProperty(set, ref data, DEVPKEY_Device_Class, strBuf);
				string devName = ReadStringProperty(set, ref data, DEVPKEY_Device_FriendlyName, strBuf);
				if (string.IsNullOrWhiteSpace(devName))
				{
					devName = ReadStringProperty(set, ref data, DEVPKEY_Device_DeviceDesc, strBuf);
				}
				string hwIds = ReadStringListJoined(set, ref data, DEVPKEY_Device_HardwareIds, strBuf);
				uint cod = ReadUInt32Property(set, ref data, DEVPKEY_Bluetooth_ClassOfDevice, byteBuf);

				if (cid != Guid.Empty && cid != RootContainerId)
				{
					if (cod != 0)
					{
						containerCod[cid] = cod;
					}
					string hint = InferKindFromClassAndHwIds(devClass, devName, hwIds);
					if (!string.IsNullOrEmpty(hint))
					{
						MergeKindHint(containerKindHints, cid, hint);
					}
					if (!string.IsNullOrWhiteSpace(devName))
					{
						string candidateName = CleanDeviceName(devName);
						if (!string.IsNullOrWhiteSpace(candidateName) && !IsGenericDriverPlaceholderName(candidateName))
						{
							if (!containerBestNames.TryGetValue(cid, out string? prevName) || PreferDeviceModelName(candidateName, prevName))
							{
								containerBestNames[cid] = candidateName;
							}
						}
					}
				}

				DEVPROPKEY keyBat = DEVPKEY_Bluetooth_Battery;
				if (!SetupDiGetDevicePropertyW(set, ref data, ref keyBat, out uint batType, byteBuf, (uint)byteBuf.Length, out uint batSize, 0))
				{
					continue;
				}
				if (batType != DEVPROP_TYPE_BYTE || batSize < 1)
				{
					continue;
				}
				int percent = byteBuf[0];
				if (percent < 0 || percent > 100)
				{
					continue;
				}

				DEVPROPKEY keyPresent = DEVPKEY_Device_IsPresent;
				if (SetupDiGetDevicePropertyW(set, ref data, ref keyPresent, out uint pType, byteBuf, (uint)byteBuf.Length, out uint pSize, 0)
					&& pType == DEVPROP_TYPE_BOOLEAN && pSize >= 1 && byteBuf[0] == 0)
				{
					continue;
				}

				if (string.IsNullOrWhiteSpace(devName))
				{
					if (cid == Guid.Empty || cid == RootContainerId || !containerBestNames.TryGetValue(cid, out string? fallbackName))
					{
						continue;
					}
					devName = fallbackName;
				}
				string cleaned = CleanDeviceName(devName);
				string dedupKey = cid == Guid.Empty || cid == RootContainerId ? $"dev:{data.DevInst}" : BuildBtNodeKey(cleaned, cid);
				uint effectiveCod = cod != 0 ? cod : (cid != Guid.Empty && containerCod.TryGetValue(cid, out uint cCod) ? cCod : 0u);

				if (batteryNodes.TryGetValue(dedupKey, out RawBtBatteryNode? existing))
				{
					if (existing.ContainerId == Guid.Empty && cid != Guid.Empty && cid != RootContainerId)
					{
						existing.ContainerId = cid;
					}
					if (existing.ClassOfDevice == 0 && effectiveCod != 0)
					{
						existing.ClassOfDevice = effectiveCod;
					}
					if ((string.IsNullOrWhiteSpace(existing.ModelName) || IsGenericDriverPlaceholderName(existing.ModelName)) && !string.IsNullOrWhiteSpace(cleaned))
					{
						existing.ModelName = cleaned;
					}
					existing.Percent = percent;
				}
				else
				{
					batteryNodes[dedupKey] = new RawBtBatteryNode
					{
						Key = dedupKey,
						ModelName = cleaned,
						ContainerId = cid != RootContainerId ? cid : Guid.Empty,
						ClassOfDevice = effectiveCod,
						Percent = percent
					};
				}
			}
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(set);
		}

		// 补充 Windows HidBatt 外设电池接口（如 BLE GATT 0x180F 电池服务映射出的外设电池节点，严格排除机身主电池）
		TryCollectExternalBatteryInterfaces(batteryNodes, containerBestNames);

		List<PeripheralBatteryItem> items = new List<PeripheralBatteryItem>();
		HashSet<Guid> coveredContainers = new HashSet<Guid>();
		foreach (RawBtBatteryNode node in batteryNodes.Values)
		{
			if (node.ContainerId != Guid.Empty)
			{
				coveredContainers.Add(node.ContainerId);
				if ((string.IsNullOrWhiteSpace(node.ModelName) || IsGenericDriverPlaceholderName(node.ModelName))
					&& containerBestNames.TryGetValue(node.ContainerId, out string? bestName)
					&& !string.IsNullOrWhiteSpace(bestName))
				{
					node.ModelName = bestName;
				}
			}
			string kind = string.Empty;
			if (node.ContainerId != Guid.Empty && containerKindHints.TryGetValue(node.ContainerId, out string? h) && !string.IsNullOrEmpty(h))
			{
				kind = h;
			}
			uint cod = node.ClassOfDevice;
			if (cod == 0 && node.ContainerId != Guid.Empty && containerCod.TryGetValue(node.ContainerId, out uint cCod))
			{
				cod = cCod;
			}
			if (string.IsNullOrEmpty(kind) && cod != 0)
			{
				kind = InferKindFromBluetoothCod(cod);
			}
			if (string.IsNullOrEmpty(kind))
			{
				kind = InferKindFromName(node.ModelName);
			}

			items.Add(new PeripheralBatteryItem
			{
				Id = "bt:" + node.Key,
				Name = node.ModelName,
				ModelName = node.ModelName,
				Kind = kind,
				Percent = node.Percent,
				LevelText = node.Percent + "%",
				Source = node.IsBatteryInterface ? "battery" : "bluetooth",
                IsCharging = node.IsCharging
			});
		}

		// 补充经典蓝牙 HID 直连手柄（Sony DualSense / DualShock 4、Nintendo Switch Pro 等不挂 DEVPKEY_Bluetooth_Battery 的设备）
		TryCollectBluetoothGamepadHidBatteries(items, coveredContainers, containerBestNames);

		return items;
	}

	private static void MergeKindHint(Dictionary<Guid, string> map, Guid cid, string nextHint)
	{
		if (!map.TryGetValue(cid, out string? cur) || string.IsNullOrEmpty(cur))
		{
			map[cid] = nextHint;
			return;
		}
		// 优先级：gamepad > mouse > keyboard > audio
		static int Priority(string k) => k switch
		{
			"gamepad" => 4,
			"mouse" => 3,
			"keyboard" => 2,
			"audio" => 1,
			_ => 0
		};
		if (Priority(nextHint) > Priority(cur))
		{
			map[cid] = nextHint;
		}
	}

	private static string InferKindFromClassAndHwIds(string devClass, string devName, string hwIds)
	{
		string cls = (devClass ?? string.Empty).ToLowerInvariant();
		string name = (devName ?? string.Empty).ToLowerInvariant();
		string hw = (hwIds ?? string.Empty).ToLowerInvariant();

		if (cls == "xboxcomposite" || cls == "xnacomposite" || name.Contains("xinput") || hw.Contains("hid_device_system_game"))
		{
			return "gamepad";
		}
		if (cls == "mouse" || hw.Contains("hid_device_system_mouse"))
		{
			return "mouse";
		}
		if (cls == "keyboard" || hw.Contains("hid_device_system_keyboard"))
		{
			return "keyboard";
		}
		if (cls == "media" || cls == "audioendpoint" || hw.Contains("bthhfenum") || hw.Contains("0000110b") || hw.Contains("0000111e"))
		{
			return "audio";
		}
		return string.Empty;
	}

	private static string InferKindFromBluetoothCod(uint cod)
	{
		uint major = (cod >> 8) & 0x1F;
		uint minor = (cod >> 2) & 0x3F;
		if (major == 0x04) // Audio/Video
		{
			return "audio";
		}
		if (major == 0x05) // Peripheral
		{
			if ((minor & 0x10) != 0 && (minor & 0x20) == 0) return "keyboard";
			if ((minor & 0x20) != 0 && (minor & 0x10) == 0) return "mouse";
			uint sub = minor & 0x0F;
			if (sub == 0x01 || sub == 0x02) return "gamepad"; // Joystick / Gamepad
		}
		return string.Empty;
	}

	private static Guid ReadGuidProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key, byte[] buffer)
	{
		DEVPROPKEY k = key;
		if (SetupDiGetDevicePropertyW(set, ref data, ref k, out uint propType, buffer, (uint)buffer.Length, out uint reqSize, 0)
			&& propType == DEVPROP_TYPE_GUID && reqSize >= 16)
		{
			byte[] g = new byte[16];
			Buffer.BlockCopy(buffer, 0, g, 0, 16);
			return new Guid(g);
		}
		return Guid.Empty;
	}

	private static uint ReadUInt32Property(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key, byte[] buffer)
	{
		DEVPROPKEY k = key;
		if (SetupDiGetDevicePropertyW(set, ref data, ref k, out uint propType, buffer, (uint)buffer.Length, out uint reqSize, 0)
			&& propType == DEVPROP_TYPE_UINT32 && reqSize >= 4)
		{
			return BitConverter.ToUInt32(buffer, 0);
		}
		return 0;
	}

	private static string ReadStringProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key, byte[] buffer)
	{
		DEVPROPKEY k = key;
		if (!SetupDiGetDevicePropertyW(set, ref data, ref k, out uint propType, buffer, (uint)buffer.Length, out uint reqSize, 0))
		{
			return string.Empty;
		}
		if (propType != DEVPROP_TYPE_STRING || reqSize < 2)
		{
			return string.Empty;
		}
		int len = (int)Math.Min(reqSize, (uint)buffer.Length);
		return Encoding.Unicode.GetString(buffer, 0, len).TrimEnd('\0', ' ');
	}

	internal static string BuildBtNodeKey(string cleanedName, Guid containerId)
	{
		if (containerId != Guid.Empty && containerId != RootContainerId)
		{
			return "cid:" + containerId.ToString("N");
		}
		return "name:" + NormalizeDedupKey(cleanedName);
	}

	internal static bool ShouldSkipXInputSlot(int slot, IReadOnlyList<PeripheralBatteryItem> existingItems)
	{
		// XInput exposes a slot number, not a PnP ContainerId. No identity proof, no hiding.
		return false;
	}

	private static bool HasUnresolvedXInputPeer(IReadOnlyList<PeripheralBatteryItem> items)
	{
		return items.Any(item => item.Source == "bluetooth" && item.Kind == "gamepad" &&
			(item.ModelName.Contains("Xbox", StringComparison.OrdinalIgnoreCase) ||
			 item.ModelName.Contains("XInput", StringComparison.OrdinalIgnoreCase) ||
			 item.ModelName.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)));
	}

	private static string ReadStringListJoined(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key, byte[] buffer)
	{
		DEVPROPKEY k = key;
		byte[] activeBuffer = buffer;
		bool ok = SetupDiGetDevicePropertyW(set, ref data, ref k, out uint propType, activeBuffer, (uint)activeBuffer.Length, out uint reqSize, 0);
		if (!ok && Marshal.GetLastWin32Error() == ErrorInsufficientBuffer && reqSize > activeBuffer.Length && reqSize <= MaxDynamicPropertyBytes)
		{
			activeBuffer = new byte[reqSize];
			ok = SetupDiGetDevicePropertyW(set, ref data, ref k, out propType, activeBuffer, (uint)activeBuffer.Length, out reqSize, 0);
		}
		if (!ok || propType != DEVPROP_TYPE_STRING_LIST || reqSize < 2)
		{
			return string.Empty;
		}
		int len = (int)Math.Min(reqSize, (uint)activeBuffer.Length);
		return Encoding.Unicode.GetString(activeBuffer, 0, len).Replace('\0', ' ');
	}

	private static string CleanDeviceName(string name)
	{
		string s = name.Trim();
		string[] suffixes =
		{
			" Hands-Free AG Audio",
			" Hands-Free AG",
			" Hands-Free",
			" Avrcp 传输",
			" Avrcp Transport",
			" Stereo",
			" Low Energy",
			" GATT"
		};
		foreach (string suffix in suffixes)
		{
			if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && s.Length > suffix.Length + 2)
			{
				s = s.Substring(0, s.Length - suffix.Length).Trim();
			}
		}
		return s;
	}

	private static string NormalizeDedupKey(string name)
	{
		return new string(name.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
	}

	internal static string InferKindFromName(string name)
	{
		string lower = (name ?? string.Empty).ToLowerInvariant();
		if (lower.Contains("xbox") || lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("手柄")
			|| lower.Contains("无线控制器") || lower.Contains("游戏控制器")
			|| lower.Contains("dualsense") || lower.Contains("dualshock") || lower.Contains("joy-con") || lower.Contains("joycon")
			|| lower.Contains("8bitdo") || lower.Contains("八位堂") || lower.Contains("beitong") || lower.Contains("北通")
			|| lower.Contains("gamesir") || lower.Contains("小鸡") || lower.Contains("flydigi") || lower.Contains("飞智")
			|| lower.Contains("machenike") || lower.Contains("机械师") || lower.Contains("thunderobot") || lower.Contains("bigbigwon")
			|| lower.Contains("墨将") || lower.Contains("gulikit") || lower.Contains("谷粒") || lower.Contains("easysmx")
			|| lower.Contains("pxn") || lower.Contains("莱仕达") || lower.Contains("mobapad") || lower.Contains("魔派"))
		{
			return "gamepad";
		}
		if (lower.Contains("keyboard") || lower.Contains("键盘") || lower.Contains("mx keys")
			|| lower.Contains("keychron") || lower.Contains("aula") || lower.Contains("akko")
			|| lower.Contains("v98") || lower.Contains("f75"))
		{
			return "keyboard";
		}
		if (lower.Contains("headset") || lower.Contains("headphone") || lower.Contains("earbud") || lower.Contains("airpod")
			|| lower.Contains("wh-") || lower.Contains("wf-") || lower.Contains("耳机") || lower.Contains("音箱")
			|| lower.Contains("audio") || lower.Contains("buds") || lower.Contains("soaiy") || lower.Contains("hands-free")
			|| lower.Contains("edifier") || lower.Contains("qcy") || lower.Contains("jbl") || lower.Contains("sony")
			|| lower.Contains("bose") || lower.Contains("marshall") || lower.Contains("speaker"))
		{
			return "audio";
		}
		if (lower.Contains("mouse") || lower.Contains("鼠标") || lower.Contains("mx master") || lower.Contains("mx anywhere")
			|| lower.Contains("mchose") || lower.Contains("in9") || lower.Contains("vgn") || lower.Contains("atk")
			|| lower.Contains("gpw") || lower.Contains("g pro") || lower.Contains("viper") || lower.Contains("deathadder")
			|| lower.Contains("basilisk"))
		{
			return "mouse";
		}
		if (lower.Contains("razer") || lower.Contains("logitech") || lower.Contains("rapoo") || lower.Contains("dareu"))
		{
			return "mouse";
		}
		return "other";
	}

	private static bool IsGenericDriverPlaceholderName(string name)
	{
		if (string.IsNullOrWhiteSpace(name)) return true;
		string lower = name.Trim().ToLowerInvariant();
		return lower.StartsWith("hid-compliant", StringComparison.Ordinal)
			|| lower.StartsWith("符合 hid 标准", StringComparison.Ordinal)
			|| lower.Contains("generic attribute")
			|| lower.Contains("蓝牙低功耗 gatt")
			|| lower.Contains("bluetooth le generic")
			|| lower == "usb input device"
			|| lower == "usb 输入设备"
			|| lower == "hid battery"
			|| lower == "hid 电池";
	}

	private static bool PreferDeviceModelName(string candidate, string existing)
	{
		if (IsGenericDriverPlaceholderName(existing) && !IsGenericDriverPlaceholderName(candidate))
			return true;
		bool candHasGamepadHint = InferKindFromName(candidate) != "other";
		bool existHasGamepadHint = InferKindFromName(existing) != "other";
		if (candHasGamepadHint && !existHasGamepadHint)
			return true;
		return false;
	}

	private static void TryCollectExternalBatteryInterfaces(
		Dictionary<string, RawBtBatteryNode> batteryNodes,
		Dictionary<Guid, string> containerBestNames)
	{
		Guid ifaceGuid = GuidDevInterfaceBattery;
		IntPtr set = SetupDiGetClassDevsW(ref ifaceGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
		if (set == IntPtr.Zero || set == new IntPtr(-1))
		{
			return;
		}
		try
		{
			SP_DEVICE_INTERFACE_DATA ifData = new SP_DEVICE_INTERFACE_DATA
			{
				cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
			};
			byte[] detailBuf = new byte[1024];
			byte[] propByteBuf = new byte[32];
			byte[] strBuf = new byte[512];
			uint idx = 0;
			while (SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref ifaceGuid, idx++, ref ifData))
			{
				SP_DEVINFO_DATA devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
				SetupDiGetDeviceInterfaceDetailW(set, ref ifData, null, 0, out uint reqSize, ref devData);
				if (reqSize == 0 || reqSize > detailBuf.Length)
				{
					continue;
				}
				uint cbDetail = IntPtr.Size == 8 ? 8u : 6u;
				BitConverter.GetBytes(cbDetail).CopyTo(detailBuf, 0);
				if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifData, detailBuf, reqSize, out _, ref devData))
				{
					continue;
				}
				string devPath = ExtractDeviceInterfacePath(detailBuf, reqSize);
				if (string.IsNullOrWhiteSpace(devPath))
				{
					continue;
				}
				Guid cid = ReadGuidProperty(set, ref devData, DEVPKEY_Device_ContainerId, propByteBuf);
				if (cid == Guid.Empty || cid == RootContainerId)
				{
					continue;
				}
				if (!TryQueryNonSystemBatteryPercent(devPath, out int pct, out bool isCharging))
				{
					continue;
				}
				string model = containerBestNames.TryGetValue(cid, out string? best) && !string.IsNullOrWhiteSpace(best)
					? best
					: CleanDeviceName(ReadStringProperty(set, ref devData, DEVPKEY_Device_FriendlyName, strBuf));
				if (string.IsNullOrWhiteSpace(model))
				{
					model = CleanDeviceName(ReadStringProperty(set, ref devData, DEVPKEY_Device_DeviceDesc, strBuf));
				}
				if (string.IsNullOrWhiteSpace(model))
				{
					continue;
				}
				string dedupKey = BuildBtNodeKey(model, cid);
				if (batteryNodes.TryGetValue(dedupKey, out var known))
                {
                    known.IsCharging = isCharging;
                    continue;
                }

				{
					batteryNodes[dedupKey] = new RawBtBatteryNode
					{
						Key = dedupKey,
						ModelName = model,
						ContainerId = cid,
						Percent = pct,
                        IsBatteryInterface = true,
                        IsCharging = isCharging
					};
				}
			}
		}
		catch
		{
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(set);
		}
	}

	private static bool TryQueryNonSystemBatteryPercent(string devicePath, out int percent, out bool isCharging)
	{
		percent = -1;
		isCharging = false;
		try
		{
			using SafeFileHandle hBat = CreateFileW(devicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
			if (hBat.IsInvalid)
			{
				return false;
			}
			uint wait = 0;
			if (!DeviceIoControl(hBat, IOCTL_BATTERY_QUERY_TAG, ref wait, sizeof(uint), out uint tag, sizeof(uint), out _, IntPtr.Zero) || tag == 0)
			{
				return false;
			}
			BATTERY_QUERY_INFORMATION bqi = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 0, AtRate = 0 };
			if (!DeviceIoControl(hBat, IOCTL_BATTERY_QUERY_INFORMATION, ref bqi, (uint)Marshal.SizeOf<BATTERY_QUERY_INFORMATION>(), out BATTERY_INFORMATION bi, (uint)Marshal.SizeOf<BATTERY_INFORMATION>(), out _, IntPtr.Zero))
			{
				return false;
			}
			// 严禁把机器主电池当作外设电池
			if ((bi.Capabilities & BATTERY_SYSTEM_BATTERY) != 0)
			{
				return false;
			}
			BATTERY_WAIT_STATUS bws = new BATTERY_WAIT_STATUS { BatteryTag = tag };
			if (!DeviceIoControl(hBat, IOCTL_BATTERY_QUERY_STATUS, ref bws, (uint)Marshal.SizeOf<BATTERY_WAIT_STATUS>(), out BATTERY_STATUS bs, (uint)Marshal.SizeOf<BATTERY_STATUS>(), out _, IntPtr.Zero))
			{
				return false;
			}
			if (bs.Capacity == uint.MaxValue)
			{
				return false;
			}
			// Relative units also require a full-scale value.
            if (bi.FullChargedCapacity is 0 or uint.MaxValue || bs.Capacity > bi.FullChargedCapacity)
                return false;
            percent = (int)Math.Round(bs.Capacity * 100.0 / bi.FullChargedCapacity);
            isCharging = (bs.PowerState & BATTERY_CHARGING) != 0;
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void TryCollectBluetoothGamepadHidBatteries(
		List<PeripheralBatteryItem> items,
		HashSet<Guid> coveredContainers,
		Dictionary<Guid, string> containerBestNames)
	{
		Guid hidGuid = GuidDevInterfaceHid;
		IntPtr set = SetupDiGetClassDevsW(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
		if (set == IntPtr.Zero || set == new IntPtr(-1))
		{
			return;
		}
		try
		{
			SP_DEVICE_INTERFACE_DATA ifData = new SP_DEVICE_INTERFACE_DATA
			{
				cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
			};
			byte[] detailBuf = new byte[1024];
			byte[] propByteBuf = new byte[32];
			uint idx = 0;
			while (SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, idx++, ref ifData))
			{
				SP_DEVINFO_DATA devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
				SetupDiGetDeviceInterfaceDetailW(set, ref ifData, null, 0, out uint reqSize, ref devData);
				if (reqSize == 0 || reqSize > detailBuf.Length) continue;
				uint cbDetail = IntPtr.Size == 8 ? 8u : 6u;
				BitConverter.GetBytes(cbDetail).CopyTo(detailBuf, 0);
				if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifData, detailBuf, reqSize, out _, ref devData)) continue;
				string path = ExtractDeviceInterfacePath(detailBuf, reqSize);
				if (string.IsNullOrWhiteSpace(path)) continue;
				string lowerPath = path.ToLowerInvariant();
				bool isBluetoothHid = lowerPath.Contains("bth") || lowerPath.Contains("00001124-") || lowerPath.Contains("00001812-");
				if (!isBluetoothHid) continue;

				bool isDualSense = lowerPath.Contains("vid_054c") && (lowerPath.Contains("pid_0ce6") || lowerPath.Contains("pid_0df2"));
				bool isDualShock4 = lowerPath.Contains("vid_054c") && (lowerPath.Contains("pid_05c4") || lowerPath.Contains("pid_09cc"));
				bool isSwitchPro = lowerPath.Contains("vid_057e") && lowerPath.Contains("pid_2009");
				if (!isDualSense && !isDualShock4 && !isSwitchPro) continue;

				Guid cid = ReadGuidProperty(set, ref devData, DEVPKEY_Device_ContainerId, propByteBuf);
				if (cid != Guid.Empty && coveredContainers.Contains(cid)) continue;

				if (TryReadGamepadHidReportBattery(path, isDualSense, isDualShock4, isSwitchPro, out int pct, out bool charging))
				{
					if (cid != Guid.Empty) coveredContainers.Add(cid);
					string defaultModel = isDualSense ? "PS5 DualSense 无线手柄" : (isDualShock4 ? "PS4 DualShock 4 无线手柄" : "Nintendo Switch Pro 手柄");
					string model = (cid != Guid.Empty && containerBestNames.TryGetValue(cid, out string? best) && !string.IsNullOrWhiteSpace(best) && !best.Equals("Wireless Controller", StringComparison.OrdinalIgnoreCase))
						? best : defaultModel;
					items.Add(new PeripheralBatteryItem
					{
						Id = "hid:" + (cid != Guid.Empty ? cid.ToString("N") : NormalizeDedupKey(defaultModel)),
						Name = model,
						ModelName = model,
						Kind = "gamepad",
						Percent = pct,
						IsEstimated = true,
						LevelText = pct + "%",
						Source = "bluetooth",
						IsCharging = charging
					});
				}
			}
		}
		catch
		{
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(set);
		}
	}

	private static unsafe bool TryReadGamepadHidReportBattery(string devicePath, bool isDualSense, bool isDualShock4, bool isSwitchPro, out int percent, out bool isCharging)
	{
		percent = -1;
		isCharging = false;
		try
		{
			using SafeFileHandle hHid = CreateFileW(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
			if (hHid.IsInvalid) return false;
			byte[] buf = new byte[128];
			using ManualResetEvent waitEvt = new ManualResetEvent(initialState: false);
			NativeOverlapped ov = new NativeOverlapped { EventHandle = waitEvt.SafeWaitHandle.DangerousGetHandle() };
			uint bytesRead = 0;
			fixed (byte* pBuf = buf)
			{
				bool syncOk = ReadFile(hHid, pBuf, (uint)buf.Length, IntPtr.Zero, &ov);
				if (!syncOk)
				{
					int err = Marshal.GetLastWin32Error();
					if (err != 997) return false; // ERROR_IO_PENDING
					if (!waitEvt.WaitOne(65))
					{
						CancelIoEx(hHid, IntPtr.Zero);
						GetOverlappedResult(hHid, &ov, out _, bWait: true);
						return false;
					}
				}
				if (!GetOverlappedResult(hHid, &ov, out bytesRead, bWait: false) || bytesRead < 10)
				{
					return false;
				}
			}
			if (isDualSense && buf[0] == 0x31 && bytesRead >= 56)
			{
				byte st = buf[54];
				int lvl = st & 0x0F;
				int chgState = (st >> 4) & 0x0F;
				isCharging = chgState == 1 || chgState == 2;
				percent = chgState == 2 ? 100 : Math.Clamp(lvl * 10 + 5, 5, 100);
				return true;
			}
			if (isDualShock4 && buf[0] == 0x11 && bytesRead >= 34)
			{
				byte st = buf[32];
				isCharging = (st & 0x10) != 0;
				int lvl = st & 0x0F;
				percent = Math.Clamp(lvl * 10, 0, 100);
				return true;
			}
			if (isSwitchPro && buf[0] == 0x30 && bytesRead >= 12)
			{
				int nibble = (buf[2] >> 4) & 0x0F;
				isCharging = (nibble & 0x01) != 0;
				int bars = nibble & 0x0E;
				percent = bars >= 8 ? 100 : (bars >= 6 ? 75 : (bars >= 4 ? 50 : (bars >= 2 ? 25 : 10)));
				return true;
			}
			return false;
		}
		catch
		{
			return false;
		}
	}

	private static string ExtractDeviceInterfacePath(byte[] detailBuf, uint reqSize)
	{
		const int pathOffset = 4;
		if (reqSize <= pathOffset + 2) return string.Empty;
		int maxBytes = (int)Math.Min(reqSize, (uint)detailBuf.Length) - pathOffset;
		string raw = Encoding.Unicode.GetString(detailBuf, pathOffset, maxBytes);
		int nul = raw.IndexOf('\0');
		return (nul >= 0 ? raw.Substring(0, nul) : raw).Trim();
	}

	public string BuildDiagnosticProbeSummary()
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("--- 外设电量与在线手柄/蓝牙节点探针 (脱敏只读) ---");
		List<PeripheralBatteryItem> snapshot;
		lock (_cacheLock)
		{
			snapshot = _cached.ToList();
		}
		if (snapshot.Count == 0)
		{
			try { snapshot = RefreshNow(); } catch { }
		}
		sb.AppendLine($"已识别外设电量条目数: {snapshot.Count}");
		foreach (PeripheralBatteryItem it in snapshot)
		{
			sb.AppendLine($"  - [{it.Source}/{it.Kind}] 设备 = {it.Percent}% (estimated={it.IsEstimated}, charging={it.IsCharging})");
		}
		try
		{
			var xinputSlots = XInputInterop.TryReadWirelessBatteryStates();
			sb.AppendLine($"XInput 无线电量槽位命中数: {xinputSlots.Count}");
		}
		catch
		{
		}
		try
		{
			IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
			if (set != IntPtr.Zero && set != new IntPtr(-1))
			{
				try
				{
					SP_DEVINFO_DATA data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
					byte[] byteBuf = new byte[32];
					byte[] strBuf = new byte[1024];
					uint idx = 0;
					int logged = 0;
					while (SetupDiEnumDeviceInfo(set, idx++, ref data) && logged < 24)
					{
						if (CM_Get_DevNode_Status(out uint st, out uint prob, data.DevInst, 0) != 0) continue;
						if ((st & DN_HAS_PROBLEM) != 0 && prob == CM_PROB_DISABLED) continue;
						string cls = ReadStringProperty(set, ref data, DEVPKEY_Device_Class, strBuf);
						string name = ReadStringProperty(set, ref data, DEVPKEY_Device_FriendlyName, strBuf);
						if (string.IsNullOrWhiteSpace(name)) name = ReadStringProperty(set, ref data, DEVPKEY_Device_DeviceDesc, strBuf);
						string hw = ReadStringListJoined(set, ref data, DEVPKEY_Device_HardwareIds, strBuf);
						string kindHint = InferKindFromClassAndHwIds(cls, name, hw);
						if (string.IsNullOrEmpty(kindHint)) kindHint = InferKindFromName(name);
						DEVPROPKEY keyBat = DEVPKEY_Bluetooth_Battery;
						bool hasBtBat = SetupDiGetDevicePropertyW(set, ref data, ref keyBat, out uint btType, byteBuf, (uint)byteBuf.Length, out uint btSz, 0)
							&& btType == DEVPROP_TYPE_BYTE && btSz >= 1;
						bool isBtOrPad = hasBtBat || kindHint == "gamepad" || cls.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);
						if (!isBtOrPad || IsGenericDriverPlaceholderName(name)) continue;
						string bus = hw.Contains("BTH", StringComparison.OrdinalIgnoreCase) ? "BT" : (hw.Contains("USB", StringComparison.OrdinalIgnoreCase) ? "USB" : "HID");
						string batNote = hasBtBat ? $"btBat={byteBuf[0]}%" : "btBat=none";
						sb.AppendLine($"  * PnP[{bus}/{cls}] {kindHint} ({batNote})");
						logged++;
					}
				}
				finally
				{
					SetupDiDestroyDeviceInfoList(set);
				}
			}
		}
		catch
		{
		}
		return sb.ToString().TrimEnd();
	}
}
