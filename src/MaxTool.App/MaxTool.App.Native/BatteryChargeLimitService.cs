using System;
using System.Diagnostics;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class BatteryChargeLimitService
{
	private const uint AsusWmiMethodDevs = 1179735u;

	private const int DefaultMinPercent = 50;

	private const int DefaultMaxPercent = 100;

	private readonly object _gate = new object();

	private AsusHardwareControlService? _asusControl;

	public BatteryChargeLimitService(AsusHardwareControlService? asusControl = null)
	{
		_asusControl = asusControl;
	}

	public void AttachAsusControl(AsusHardwareControlService? asusControl)
	{
		lock (_gate)
		{
			_asusControl = asusControl;
			if (_probed && string.Equals(_backend, "none", StringComparison.Ordinal))
			{
				_probed = false;
			}
		}
	}

	private volatile bool _probed;

	private int _startupCallbackStarted;

	private string _backend = "none";

	private string _lenovoMethodName = string.Empty;

	private string _deviceLabel = "当前设备";

	private int _minPercent = 50;

	private int _maxPercent = 100;

	private int _stepPercent = 5;

	private bool _fixedThresholdOnly;

	private int _fixedThresholdPercent = 80;

	private string? _unsupportedReason;

	private int? _cachedGpdReadbackPercent;

	private DateTime _cachedGpdReadbackAtUtc = DateTime.MinValue;

	private PawnIoHardwareDaemon? _readbackDaemon;

	private bool _gpdCurrent;

	private Task<(int? Value, DateTime Observed)>? _gpdRead;

	private DateTime _nextGpdReadUtc;

	private (int? Current, int? Last, DateTime? At) ReadGpdEvidence()
	{
		if (_backend != "gpd_ec")
		{
			return default((int?, int?, DateTime?));
		}
		lock (_gate)
		{
			PawnIoHardwareDaemon? daemon = PawnIoHardwareDaemon.Embedded;
			if (daemon != _readbackDaemon)
			{
				_readbackDaemon = daemon;
				_gpdRead = null;
				_gpdCurrent = false;
				_nextGpdReadUtc = DateTime.MinValue;
			}
			DateTime utcNow = DateTime.UtcNow;
			Task<(int?, DateTime)>? gpdRead = _gpdRead;
			if (gpdRead != null && gpdRead.IsCompletedSuccessfully)
			{
				(int?, DateTime) result = gpdRead.Result;
				_gpdRead = null;
				_gpdCurrent = result.Item1.HasValue;
				var (num, _) = result;
				if (num.HasValue)
				{
					int valueOrDefault = num.GetValueOrDefault();
					_cachedGpdReadbackPercent = valueOrDefault;
					_cachedGpdReadbackAtUtc = result.Item2;
				}
				_nextGpdReadUtc = result.Item2.AddSeconds(5.0);
			}
			TimeSpan timeSpan = utcNow - _cachedGpdReadbackAtUtc;
			if (timeSpan < TimeSpan.Zero || timeSpan >= TimeSpan.FromSeconds(5.0))
			{
				_gpdCurrent = false;
			}
			if (daemon != null && !_gpdCurrent && _gpdRead == null && utcNow >= _nextGpdReadUtc)
			{
				long start = Stopwatch.GetTimestamp();
				_gpdRead = Task.Run(delegate
				{
					try
					{
						var (flag, b) = daemon.ReadGpdChargeLimit();
						if (flag && b >= 50 && b <= 100 && Stopwatch.GetElapsedTime(start) <= TimeSpan.FromSeconds(1.0))
						{
							return ((int?, DateTime UtcNow))(b, UtcNow: DateTime.UtcNow);
						}
					}
					catch
					{
					}
					return ((int?, DateTime UtcNow))(null, UtcNow: DateTime.UtcNow);
				});
			}
			return (Current: (daemon != null && _gpdCurrent) ? _cachedGpdReadbackPercent : null, Last: _cachedGpdReadbackPercent, At: (_cachedGpdReadbackAtUtc == DateTime.MinValue) ? null : new DateTime?(_cachedGpdReadbackAtUtc));
		}
	}

	public void StartBackgroundProbe(Action? onCompleted = null)
	{
		Action? onCompleted2 = onCompleted;
		if (onCompleted != null && Interlocked.Exchange(ref _startupCallbackStarted, 1) != 0)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				EnsureProbed();
				onCompleted2?.Invoke();
			}
			catch
			{
			}
		});
	}

	public BatteryChargeLimitStatus GetStatus(bool savedEnabled, int savedPercent)
	{
		if (!_probed)
		{
			StartBackgroundProbe();
			int targetPercent = Math.Clamp(savedPercent, 50, 100);
			return new BatteryChargeLimitStatus(Supported: false, "probing", _deviceLabel, 50, 100, 5, FixedThresholdOnly: false, 80, savedEnabled, targetPercent, "正在检测电池充电上限硬件接口…");
		}
		int num = Math.Clamp(savedPercent, _minPercent, _maxPercent);
		bool flag = !string.Equals(_backend, "none", StringComparison.Ordinal);
		(int?, int?, DateTime?) tuple = ReadGpdEvidence();
		return new BatteryChargeLimitStatus(flag, _backend, _deviceLabel, _minPercent, _maxPercent, _stepPercent, _fixedThresholdOnly, _fixedThresholdPercent, savedEnabled, _fixedThresholdOnly ? _fixedThresholdPercent : num, flag ? null : _unsupportedReason, tuple.Item1, tuple.Item2, tuple.Item3);
	}

	// Wake recovery: distinguish an actual firmware readback from DEVS acceptance.
    public (bool Accepted,bool Verified,bool Sent) RecoverOnWake(BatteryChargeLimitStatus status, Func<bool> stillOwner)
    {
        if(!status.Enabled || !status.Supported || !stillOwner()) return (false,false,false);
        if(status.Backend == "asus_atkacpi")
        {
            int? prior=_asusControl?.ReadBatteryChargeLimit();
            if(!stillOwner()) return (false,false,false);
            if(prior==status.TargetPercent) return (true,true,false);
            var result=Apply(true,status.TargetPercent);
            if(!result.Applied || !stillOwner()) return (false,false,true);
            int? confirmed=_asusControl?.ReadBatteryChargeLimit();
            if(!stillOwner()) return (false,false,true);
            return (confirmed==null || confirmed==status.TargetPercent,confirmed==status.TargetPercent,true);
        }
        if(status.Backend is not ("asus_wmi" or "lenovo_wmi") || !stillOwner()) return (false,false,false);
        return (Apply(true,status.TargetPercent).Applied,false,true);
    }

    public (bool Applied, BatteryChargeLimitStatus Status) Apply(bool enabled, int percent)
	{
		if (!WindowsOptimizePower.ReadableSystemBattery())
		{
			return (Applied: false, Status: new BatteryChargeLimitStatus(Supported: false, "none", "当前设备", 50, 100, 5, FixedThresholdOnly: false, 80, Enabled: false, Math.Clamp(percent, 50, 100), "未确认电池存在，未下发。"));
		}
		EnsureProbed();
		int num = Math.Clamp(percent, _minPercent, _maxPercent);
		if (string.Equals(_backend, "gpd_ec", StringComparison.Ordinal))
		{
			int num2 = PawnIoHardwareDaemon.ClampGpdChargeLimitPercent(percent);
			PawnIoHardwareDaemon? embedded = PawnIoHardwareDaemon.Embedded;
			if (embedded == null)
			{
				BatteryChargeLimitStatus item = new BatteryChargeLimitStatus(Supported: true, _backend, _deviceLabel, _minPercent, _maxPercent, _stepPercent, FixedThresholdOnly: false, 80, enabled, num2, "需要管理员权限（启用硬件直控）才能写入 GPD 充电上限");
				return (Applied: false, Status: item);
			}
			(bool Ok, int AppliedPercent, byte Readback, string? Error) tuple = embedded.SetGpdChargeLimit(enabled, num2);
			bool flag = tuple.Ok;
			byte item2 = tuple.Readback;
			string? item3 = tuple.Error;
			int? num3 = ((item2 >= 50 && item2 <= 100) ? new int?(item2) : null);
			int? cachedGpdReadbackPercent;
			DateTime? lastKnownHardwareReadbackAtUtc;
			lock (_gate)
			{
				_gpdRead = null;
				_readbackDaemon = embedded;
				_gpdCurrent = flag && num3 == (enabled ? num2 : 100) && embedded == PawnIoHardwareDaemon.Embedded;
				flag = _gpdCurrent;
				if (flag)
				{
					_cachedGpdReadbackPercent = num3;
					_cachedGpdReadbackAtUtc = DateTime.UtcNow;
				}
				_nextGpdReadUtc = DateTime.MinValue;
				cachedGpdReadbackPercent = _cachedGpdReadbackPercent;
				lastKnownHardwareReadbackAtUtc = ((_cachedGpdReadbackAtUtc == DateTime.MinValue) ? null : new DateTime?(_cachedGpdReadbackAtUtc));
			}
			BatteryChargeLimitStatus item4 = new BatteryChargeLimitStatus(Supported: true, _backend, _deviceLabel, _minPercent, _maxPercent, _stepPercent, FixedThresholdOnly: false, 80, enabled, num2, flag ? null : (item3 ?? "写入 GPD EC 充电上限失败"), flag ? num3 : null, cachedGpdReadbackPercent, lastKnownHardwareReadbackAtUtc);
			return (Applied: flag, Status: item4);
		}
		if (string.Equals(_backend, "asus_atkacpi", StringComparison.Ordinal))
		{
			int targetLimit = (enabled ? num : 100);
			string? atkError = null;
			bool okAtk = _asusControl != null && _asusControl.TrySetBatteryChargeLimit(targetLimit, out atkError);
			BatteryChargeLimitStatus itemAtk = new BatteryChargeLimitStatus(Supported: true, _backend, _deviceLabel, _minPercent, _maxPercent, _stepPercent, FixedThresholdOnly: false, 80, enabled, num, okAtk ? null : (atkError ?? "写入华硕 ATKACPI 充电上限失败"));
			return (Applied: okAtk, Status: itemAtk);
		}
		if (string.Equals(_backend, "asus_wmi", StringComparison.Ordinal))
		{
			int controlStatus = (enabled ? num : 100);
			string? error;
			bool flag2 = TryInvokeAsusDevs(1179735u, (uint)controlStatus, out error);
			BatteryChargeLimitStatus item5 = new BatteryChargeLimitStatus(Supported: true, _backend, _deviceLabel, _minPercent, _maxPercent, _stepPercent, FixedThresholdOnly: false, 80, enabled, num, flag2 ? null : (error ?? "写入 ASUS WMI 充电上限失败"));
			return (Applied: flag2, Status: item5);
		}
		if (string.Equals(_backend, "lenovo_wmi", StringComparison.Ordinal))
		{
			string? error2;
			bool flag3 = TryInvokeLenovoConservation(_lenovoMethodName, enabled, out error2);
			BatteryChargeLimitStatus item6 = new BatteryChargeLimitStatus(Supported: true, _backend, _deviceLabel, 80, 80, 10, FixedThresholdOnly: true, 80, enabled, 80, flag3 ? null : (error2 ?? "写入联想充电保护开关失败"));
			return (Applied: flag3, Status: item6);
		}
		BatteryChargeLimitStatus status = GetStatus(enabled, num);
		return (Applied: false, Status: status);
	}

	private void EnsureProbed()
	{
		if (_probed)
		{
			return;
		}
		lock (_gate)
		{
			if (_probed)
			{
				return;
			}
			try
			{
				_deviceLabel = ReadDeviceLabel();
				string methodName;
				if (PawnIoHardwareDaemon.IsSupportedGpdChargeLimitBoard(ReadDmiBoardHint()) || PawnIoHardwareDaemon.IsSupportedGpdChargeLimitBoard(_deviceLabel))
				{
					_backend = "gpd_ec";
					_minPercent = 60;
					_maxPercent = 100;
					_stepPercent = 1;
					_fixedThresholdOnly = false;
					_unsupportedReason = null;
				}
				else if (_asusControl != null && _asusControl.SupportsBatteryChargeLimit)
				{
					_backend = "asus_atkacpi";
					_minPercent = 40;
					_maxPercent = 100;
					_stepPercent = 5;
					_fixedThresholdOnly = false;
					_unsupportedReason = null;
				}
				else if (HasWmiMethod("\\\\.\\root\\wmi", "SELECT * FROM AsusAtkWmi_WMNB", "DEVS"))
				{
					_backend = "asus_wmi";
					_minPercent = 40;
					_maxPercent = 100;
					_stepPercent = 5;
					_fixedThresholdOnly = false;
					_unsupportedReason = null;
				}
				else if (TryFindLenovoConservationMethod(out methodName))
				{
					_backend = "lenovo_wmi";
					_lenovoMethodName = methodName;
					_minPercent = 80;
					_maxPercent = 80;
					_stepPercent = 10;
					_fixedThresholdOnly = true;
					_fixedThresholdPercent = 80;
					_unsupportedReason = null;
				}
				else
				{
					_backend = "none";
					_minPercent = 50;
					_maxPercent = 100;
					_stepPercent = 5;
					_fixedThresholdOnly = false;
					_unsupportedReason = _deviceLabel + " 尚未公开电池充电上限 WMI/EC 寄存器，已保存偏好但不写入硬件（避免误写 EC 导致断电）";
				}
			}
			catch (Exception ex)
			{
				_backend = "none";
				_unsupportedReason = "检测充电上限硬件接口失败：" + ex.Message;
			}
			finally
			{
				_probed = true;
			}
		}
	}

	private static string ReadDmiBoardHint()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			string value = ((registryKey?.GetValue("SystemManufacturer") as string) ?? string.Empty).Trim();
			string value2 = ((registryKey?.GetValue("SystemProductName") as string) ?? string.Empty).Trim();
			string value3 = ((registryKey?.GetValue("BaseBoardProduct") as string) ?? string.Empty).Trim();
			return $"{value} {value2} {value3}".Trim();
		}
		catch
		{
			return string.Empty;
		}
	}

	private static string ReadDeviceLabel()
	{
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("\\\\.\\root\\cimv2", "SELECT Manufacturer, Model FROM Win32_ComputerSystem");
			foreach (ManagementBaseObject item in managementObjectSearcher.Get())
			{
				string text = (item["Manufacturer"]?.ToString() ?? string.Empty).Trim();
				string text2 = (item["Model"]?.ToString() ?? string.Empty).Trim();
				string text3 = (text + " " + text2).Trim();
				if (!string.IsNullOrWhiteSpace(text3))
				{
					return text3;
				}
			}
		}
		catch
		{
		}
		return "当前设备";
	}

	private static bool HasWmiMethod(string scopePath, string query, string methodName)
	{
		try
		{
			ManagementScope managementScope = new ManagementScope(scopePath);
			managementScope.Connect();
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher(managementScope, new ObjectQuery(query));
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			foreach (ManagementObject item in managementObjectCollection)
			{
				using (item)
				{
					using ManagementClass managementClass = new ManagementClass(managementScope, item.ClassPath, null);
					foreach (MethodData method in managementClass.Methods)
					{
						if (string.Equals(method.Name, methodName, StringComparison.OrdinalIgnoreCase))
						{
							return true;
						}
					}
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private static bool TryFindLenovoConservationMethod(out string methodName)
	{
		string[] array = new string[2] { "SetBatteryConservationMode", "SetBatteryChargeMode" };
		foreach (string text in array)
		{
			if (HasWmiMethod("\\\\.\\root\\wmi", "SELECT * FROM LENOVO_GAMEZONE_DATA", text))
			{
				methodName = text;
				return true;
			}
		}
		methodName = string.Empty;
		return false;
	}

	private static bool TryInvokeAsusDevs(uint deviceId, uint controlStatus, out string? error)
	{
		error = null;
		try
		{
			ManagementScope managementScope = new ManagementScope("\\\\.\\root\\wmi");
			managementScope.Connect();
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher(managementScope, new ObjectQuery("SELECT * FROM AsusAtkWmi_WMNB"));
			using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectSearcher.Get().GetEnumerator())
			{
				if (managementObjectEnumerator.MoveNext())
				{
					ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
					using (managementObject)
					{
						using ManagementBaseObject managementBaseObject = managementObject.GetMethodParameters("DEVS");
						managementBaseObject["Device_ID"] = deviceId;
						managementBaseObject["Control_status"] = controlStatus;
						using ManagementBaseObject managementBaseObject2 = managementObject.InvokeMethod("DEVS", managementBaseObject, null);
						object? obj = managementBaseObject2?["Data"];
						if (obj == null)
						{
							error = "ASUS WMI 回执未知（缺少 Data），未保存。";
							return false;
						}
						if (obj != null)
						{
							uint num = Convert.ToUInt32(obj);
							if (num != 1)
							{
								error = $"ASUS WMI 拒绝写入充电上限（返回码 0x{num:X}）";
								return false;
							}
						}
						return true;
					}
				}
			}
			error = "未找到 AsusAtkWmi_WMNB 实例";
			return false;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}

	private static bool TryInvokeLenovoConservation(string methodName, bool enabled, out string? error)
	{
		error = null;
		if (string.IsNullOrWhiteSpace(methodName))
		{
			error = "当前联想 WMI 类不包含电池保护方法";
			return false;
		}
		try
		{
			ManagementScope managementScope = new ManagementScope("\\\\.\\root\\wmi");
			managementScope.Connect();
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher(managementScope, new ObjectQuery("SELECT * FROM LENOVO_GAMEZONE_DATA"));
			using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectSearcher.Get().GetEnumerator())
			{
				if (managementObjectEnumerator.MoveNext())
				{
					ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
					using (managementObject)
					{
						using ManagementBaseObject managementBaseObject = managementObject.GetMethodParameters(methodName);
						managementBaseObject["Data"] = (enabled ? 1u : 0u);
						using ManagementBaseObject managementBaseObject2 = managementObject.InvokeMethod(methodName, managementBaseObject, null);
						if (managementBaseObject2 == null || managementBaseObject2["Data"] == null)
						{
							error = "联想 WMI 回执未知（缺少 Data），未保存。";
							return false;
						}
						if (managementBaseObject2["Data"] != null)
						{
							uint num = Convert.ToUInt32(managementBaseObject2["Data"]);
							if (num != 0 && num != 1)
							{
								error = $"联想 WMI 写入返回异常码（0x{num:X}）";
								return false;
							}
						}
						return true;
					}
				}
			}
			error = "未找到 LENOVO_GAMEZONE_DATA 实例";
			return false;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}
}
