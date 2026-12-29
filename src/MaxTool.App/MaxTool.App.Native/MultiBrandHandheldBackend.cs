using System;
using System.Management;
using System.Runtime.InteropServices;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class MultiBrandHandheldBackend : IDisposable
{
	private const uint GENERIC_READ = 2147483648u;

	private const uint GENERIC_WRITE = 1073741824u;

	private const uint FILE_SHARE_READ = 1u;

	private const uint FILE_SHARE_WRITE = 2u;

	private const uint OPEN_EXISTING = 3u;

	private const uint FILE_ATTRIBUTE_NORMAL = 128u;

	private const uint AsusAtkIoctl = 2237452u;

	private const uint AsusDsts = 1398035268u;

	private const uint AsusDevs = 1398162756u;

	private const uint AsusCpuFanRpmId = 1114131u;

	private const uint AsusGpuFanRpmId = 1114132u;

	private const uint AsusCpuFanCurveId = 1114148u;

	private const uint AsusGpuFanCurveId = 1114149u;

	private const uint AsusMidFanCurveId = 0x00110032u;

	private const uint AsusThermalAutoId = 1179765u;

	private readonly object _gate = new object();

	private HandheldFanBackendKind _kind;

	private nint _asusHandle = -1;

	private bool _ready;

	private string _lastError = string.Empty;

	public HandheldFanBackendKind Kind => _kind;

	public bool IsReady => _ready;

	public string LastError => _lastError;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(nint hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize, byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, nint lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	public bool TryInitialize(HandheldDeviceSpec? spec)
	{
		lock (_gate)
		{
			CleanupLocked();
			if ((object?)spec == null)
			{
				return false;
			}
			_kind = spec.FanBackend;
			if (_kind == HandheldFanBackendKind.AsusAtkAcpi)
			{
				nint num = CreateFileW("\\\\.\\ATKACPI", 3221225472u, 3u, 0, 3u, 128u, 0);
				if (num != 0 && num != -1)
				{
					_asusHandle = num;
					_ready = true;
					_lastError = string.Empty;
					return true;
				}
				_lastError = "未检测到华硕 ATKACPI 驱动（请确认已安装 ASUS System Control Interface）";
				return false;
			}
			if (_kind == HandheldFanBackendKind.LenovoLegionWmi)
			{
				try
				{
					using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
					using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
					using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectCollection.GetEnumerator())
					{
						if (managementObjectEnumerator.MoveNext())
						{
							_ = managementObjectEnumerator.Current;
							_ready = true;
							_lastError = string.Empty;
							return true;
						}
					}
					_lastError = "未检测到 Lenovo GameZone WMI 接口";
				}
				catch (Exception ex)
				{
					_lastError = "初始化 Lenovo WMI 失败: " + ex.Message;
				}
				return false;
			}
			return false;
		}
	}

	public (int Fan1Rpm, int Fan2Rpm) ReadDualFanRpms()
	{
		lock (_gate)
		{
			if (!_ready)
			{
				return (Fan1Rpm: 0, Fan2Rpm: 0);
			}
			if (_kind == HandheldFanBackendKind.AsusAtkAcpi)
			{
				int num = AsusDeviceGet(1114131u);
				int num2 = AsusDeviceGet(1114132u);
				int num3 = ((num > 0 && num < 200) ? (num * 100) : 0);
				int num4 = ((num2 > 0 && num2 < 200) ? (num2 * 100) : 0);
				if (num3 > 0 && num4 > 0)
				{
					return (Fan1Rpm: num3, Fan2Rpm: num4);
				}
				return (Fan1Rpm: Math.Max(num3, num4), Fan2Rpm: 0);
			}
			return (Fan1Rpm: ReadFanRpm(), Fan2Rpm: 0);
		}
	}

	public int ReadFanRpm()
	{
		lock (_gate)
		{
			if (!_ready)
			{
				return 0;
			}
			if (_kind == HandheldFanBackendKind.AsusAtkAcpi)
			{
				int num = AsusDeviceGet(1114131u);
				int num2 = AsusDeviceGet(1114132u);
				int num3 = ((num > 0 && num < 200) ? (num * 100) : 0);
				int num4 = ((num2 > 0 && num2 < 200) ? (num2 * 100) : 0);
				if (num3 > 0 && num4 > 0)
				{
					return (num3 + num4) / 2;
				}
				return Math.Max(num3, num4);
			}
			if (_kind == HandheldFanBackendKind.LenovoLegionWmi)
			{
				try
				{
					int num5 = InvokeLenovoOtherMethod("GetFeatureValue", 67305473);
					return (num5 > 0 && num5 <= 12000) ? num5 : 0;
				}
				catch
				{
					return 0;
				}
			}
			return 0;
		}
	}

	public static byte[] BuildAsusFanCurvePayload(int targetPercent)
	{
		int p = Math.Clamp(targetPercent, 0, 100);
		byte[] payload = new byte[16]
		{
			30, 40, 50, 60, 70, 80, 90, 100,
			0, 0, 0, 0, 0, 0, 0, 0
		};
		for (int i = 0; i < 6; i++)
		{
			payload[8 + i] = (byte)p;
		}
		// 华硕 2025/2026 BIOS 防烧保护：90°C/100°C 安全端不能为 0，否则整包会被 EC 拒收
		payload[14] = (byte)((p == 0) ? 40 : Math.Max(p, 50));
		payload[15] = (byte)((p == 0) ? 80 : Math.Max(p, 80));
		return payload;
	}

	public bool SetFanPercent(int percent)
	{
		lock (_gate)
		{
			if (!_ready)
			{
				return false;
			}
			int num = Math.Clamp(percent, 0, 100);
			if (_kind == HandheldFanBackendKind.AsusAtkAcpi)
			{
				byte[] payload = BuildAsusFanCurvePayload(num);
				bool cpuOk = AsusDeviceSetBytesChecked(AsusCpuFanCurveId, payload, out int cpuRet);
				bool gpuOk = AsusDeviceSetBytesChecked(AsusGpuFanCurveId, payload, out int gpuRet);
				bool midOk = AsusDeviceSetBytesChecked(AsusMidFanCurveId, payload, out int midRet);
				if (!(cpuOk || gpuOk || midOk))
				{
					_lastError = $"ASUS 风扇曲线被拒收 pct={num} cpu={cpuRet} gpu={gpuRet} mid={midRet}";
					return false;
				}
				_lastError = string.Empty;
				return true;
			}
			if (_kind == HandheldFanBackendKind.LenovoLegionWmi)
			{
				try
				{
					InvokeLenovoGameZone("SetSmartFanMode", "Data", 255);
					InvokeLenovoOtherMethodSet(67239936, 0);
					int value = 1800 + (int)Math.Round((double)num / 100.0 * 5200.0);
					InvokeLenovoOtherMethodSet(67305473, value);
					return true;
				}
				catch (Exception ex)
				{
					_lastError = "Lenovo WMI 写风扇失败: " + ex.Message;
					return false;
				}
			}
			return false;
		}
	}

	public bool RestoreAutoFan()
	{
		lock (_gate)
		{
			if (!_ready)
			{
				return false;
			}
			if (_kind == HandheldFanBackendKind.AsusAtkAcpi)
			{
				return AsusDeviceSetInt(AsusThermalAutoId, 0);
			}
			if (_kind == HandheldFanBackendKind.LenovoLegionWmi)
			{
				try
				{
					InvokeLenovoOtherMethodSet(67239936, 0);
					InvokeLenovoGameZone("SetSmartFanMode", "Data", 2);
					return true;
				}
				catch (Exception ex)
				{
					_lastError = "Lenovo WMI 恢复自动失败: " + ex.Message;
					return false;
				}
			}
			return false;
		}
	}

	private int AsusDeviceGet(uint deviceId)
	{
		if (_asusHandle == 0 || _asusHandle == -1)
		{
			return -1;
		}
		byte[] bytes = BitConverter.GetBytes(deviceId);
		byte[]? array = AsusControl(1398035268u, bytes);
		if (array == null || array.Length < 4)
		{
			return -1;
		}
		return BitConverter.ToInt32(array, 0) & 0xFFFF;
	}

	private bool AsusDeviceSetInt(uint deviceId, int value)
	{
		byte[] array = new byte[8];
		BitConverter.GetBytes(deviceId).CopyTo(array, 0);
		BitConverter.GetBytes(value).CopyTo(array, 4);
		return AsusHardwareControlService.IsDevsAccepted(AsusControl(1398162756u, array));
	}

	private bool AsusDeviceSetBytes(uint deviceId, byte[] payload)
	{
		byte[] array = new byte[4 + payload.Length];
		BitConverter.GetBytes(deviceId).CopyTo(array, 0);
		payload.CopyTo(array, 4);
		return AsusHardwareControlService.IsDevsAccepted(AsusControl(1398162756u, array));
	}

	private bool AsusDeviceSetBytesChecked(uint deviceId, byte[] payload, out int ecRet)
	{
		ecRet = -1;
		byte[] array = new byte[4 + payload.Length];
		BitConverter.GetBytes(deviceId).CopyTo(array, 0);
		payload.CopyTo(array, 4);
		byte[]? ret = AsusControl(1398162756u, array);
		if (ret == null || ret.Length < 4)
		{
			return false;
		}
		ecRet = BitConverter.ToInt32(ret, 0);
		return ecRet == 1;
	}

	private byte[]? AsusControl(uint methodId, byte[] args)
	{
		if (_asusHandle == 0 || _asusHandle == -1)
		{
			return null;
		}
		byte[] array = new byte[8 + args.Length];
		BitConverter.GetBytes(methodId).CopyTo(array, 0);
		BitConverter.GetBytes(args.Length).CopyTo(array, 4);
		args.CopyTo(array, 8);
		byte[] array2 = new byte[16];
		if (!DeviceIoControl(_asusHandle, 2237452u, array, array.Length, array2, array2.Length, out var returned, 0) || returned < 4 || returned > array2.Length)
		{
			return null;
		}
		Array.Resize(ref array2, returned);
		return array2;
	}

	private static void InvokeLenovoGameZone(string methodName, string paramName, int value)
	{
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
		using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
		using ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectCollection.GetEnumerator();
		if (!managementObjectEnumerator.MoveNext())
		{
			throw new InvalidOperationException("Lenovo GameZone WMI 没有可调用实例");
		}
		ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
		using (managementObject)
		{
			using ManagementBaseObject managementBaseObject = managementObject.GetMethodParameters(methodName);
			managementBaseObject[paramName] = value;
			using (ManagementBaseObject? reply = managementObject.InvokeMethod(methodName, managementBaseObject, null))
			{
				ValidateLenovoAck(reply,methodName);
			}
		}
	}

	private static int InvokeLenovoOtherMethod(string methodName, int featureId)
	{
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD");
		using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
		using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectCollection.GetEnumerator())
		{
			if (managementObjectEnumerator.MoveNext())
			{
				ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
				using (managementObject)
				{
					using ManagementBaseObject managementBaseObject = managementObject.GetMethodParameters(methodName);
					managementBaseObject["IDs"] = featureId;
					using ManagementBaseObject managementBaseObject2 = managementObject.InvokeMethod(methodName, managementBaseObject, null);
					return (managementBaseObject2 != null && managementBaseObject2["Value"] != null) ? Convert.ToInt32(managementBaseObject2["Value"]) : 0;
				}
			}
		}
		return 0;
	}

	private static void InvokeLenovoOtherMethodSet(int featureId, int value)
	{
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD");
		using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
		using ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectCollection.GetEnumerator();
		if (!managementObjectEnumerator.MoveNext())
		{
			throw new InvalidOperationException("Lenovo OtherMethod WMI 没有可调用实例");
		}
		ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
		using (managementObject)
		{
			using ManagementBaseObject managementBaseObject = managementObject.GetMethodParameters("SetFeatureValue");
			managementBaseObject["IDs"] = featureId;
			managementBaseObject["value"] = value;
			using (ManagementBaseObject? reply = managementObject.InvokeMethod("SetFeatureValue", managementBaseObject, null))
			{
				ValidateLenovoAck(reply,"SetFeatureValue");
			}
		}
	}

    private static void ValidateLenovoAck(ManagementBaseObject? reply,string operation)
    {
        // A provider with a void method may legitimately return no out-parameters.
        // This is only an OEM acknowledgement, never a measured PWM.
        if (reply==null) return;
        foreach (PropertyData property in reply.Properties)
            if (string.Equals(property.Name,"ReturnValue",StringComparison.OrdinalIgnoreCase) &&
                !OemHardwareSafety.LenovoAcknowledged(true,true,property.Value))
                throw new InvalidOperationException($"Lenovo WMI {operation} 返回未成功状态");
    }

	private void CleanupLocked()
	{
		if (_asusHandle != 0 && _asusHandle != -1)
		{
			try
			{
				CloseHandle(_asusHandle);
			}
			catch
			{
			}
			_asusHandle = -1;
		}
		_ready = false;
		_kind = HandheldFanBackendKind.None;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			CleanupLocked();
		}
	}
}
