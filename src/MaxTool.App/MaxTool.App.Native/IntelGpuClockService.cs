using System;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

public sealed class IntelGpuClockService : IDisposable
{
    // Layout follows the Level Zero 1.x device-property ABI. Only identity
    // flags/vendor/UUID are consumed; no new loader or runtime dependency.
    [StructLayout(LayoutKind.Sequential)]
    private struct ZeDeviceProperties
    {
        public ZeDeviceProperties()
        {
            SType = default;
            PNext = default;
            Type = default;
            VendorId = default;
            DeviceId = default;
            Flags = default;
            SubdeviceId = default;
            CoreClockRate = default;
            MaxMemAllocSize = default;
            MaxHardwareContexts = default;
            MaxCommandQueuePriority = default;
            NumThreadsPerEu = default;
            SimdWidth = default;
            NumEusPerSubslice = default;
            NumSubslicesPerSlice = default;
            NumSlices = default;
            TimerResolution = default;
            TimestampValidBits = default;
            KernelTimestampValidBits = default;
            Uuid = new byte[16];
            Name = new byte[256];
        }
        public int SType;
        public nint PNext;
        public uint Type,VendorId,DeviceId,Flags,SubdeviceId,CoreClockRate;
        public ulong MaxMemAllocSize;
        public uint MaxHardwareContexts,MaxCommandQueuePriority,NumThreadsPerEu,SimdWidth,
            NumEusPerSubslice,NumSubslicesPerSlice,NumSlices;
        public ulong TimerResolution;
        public uint TimestampValidBits,KernelTimestampValidBits;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=16)] public byte[] Uuid;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=256)] public byte[] Name;
    }
    private delegate uint ZeDeviceGetPropertiesDelegate(nint device,ref ZeDeviceProperties props);

	private struct ZesFreqRange
	{
		public double Min;

		public double Max;
	}

	private struct ZesFreqProperties
	{
		public ZesFreqProperties() { }

		public int SType;

		public nint PNext = default;

		public int Type = default;

		public byte OnSubdevice = default;

		public uint SubdeviceId = default;

		public byte CanControl = default;

		public byte IsThrottleEventSupported = default;

		public double Min = default;

		public double Max = default;
	}

	private delegate uint ZeInitDelegate(uint flags);

	private delegate uint ZeDriverGetDelegate(ref uint count, [Out] nint[]? drivers);

	private delegate uint ZeDeviceGetDelegate(nint hDriver, ref uint count, [Out] nint[]? devices);

	private delegate uint ZesDeviceEnumFrequencyDomainsDelegate(nint hDevice, ref uint count, [Out] nint[]? handles);

	private delegate uint ZesFrequencyGetPropertiesDelegate(nint hFreq, ref ZesFreqProperties props);

	private delegate uint ZesFrequencyGetRangeDelegate(nint hFreq, out ZesFreqRange range);

	private delegate uint ZesFrequencySetRangeDelegate(nint hFreq, ref ZesFreqRange range);

	private const uint ZeResultSuccess = 0u;

	private readonly object _gate = new object();

	private nint _lib;

	private bool _initAttempted;

	private bool _available;

	private nint _gpuFreqDomain;

	private double _hwMinMhz = 300.0;

	private double _hwMaxMhz = 2500.0;

	private bool _hasOriginalRange;

	private ZesFreqRange _originalRange;

	private string _lastError = string.Empty;

	private ZesFrequencySetRangeDelegate? _setRange;
    private ZesFrequencyGetRangeDelegate? _getRange;
    private ZeDeviceGetPropertiesDelegate? _getDeviceProperties;
    private ZesFrequencyGetPropertiesDelegate? _getFrequencyProperties;
    private nint _device;
    private string _deviceUuid="";
    private bool _hasOwnedRange;
    private ZesFreqRange _ownedRange;

	public bool IsAvailable
	{
		get
		{
			lock (_gate)
			{
				EnsureInitializedLocked();
				return _available;
			}
		}
	}

	public string LastError
	{
		get
		{
			lock (_gate)
			{
				return _lastError;
			}
		}
	}

	public (int MinMhz, int MaxMhz) GetHardwareRange()
	{
		lock (_gate)
		{
			EnsureInitializedLocked();
			return (MinMhz: (int)Math.Round(_hwMinMhz), MaxMhz: (int)Math.Round(_hwMaxMhz));
		}
	}

    private static ZeDeviceProperties DevicePropertyBuffer() => new ZeDeviceProperties
        {SType=3};
    internal static bool EligibleDevice(uint vendor,uint type,uint flags) =>
        vendor==0x8086 && type==1 && (flags&1)!=0 && (flags&2)==0;
    internal static bool EligibleDomain(int type,byte onSubdevice,byte canControl,double min,double max) =>
        type==0 && onSubdevice==0 && canControl==1 && double.IsFinite(min) && double.IsFinite(max) &&
        min>=100 && Math.Max(300,min)<=Math.Min(3200,max);
    private static bool SameRange(ZesFreqRange a,ZesFreqRange b)=>Math.Abs(a.Min-b.Min)<=1 && Math.Abs(a.Max-b.Max)<=1;
    private bool RevalidateTargetLocked()
    {
        if(_getDeviceProperties==null || _getFrequencyProperties==null || _device==0 || _gpuFreqDomain==0)return false;
        var device=DevicePropertyBuffer();
        var freq=new ZesFreqProperties{SType=9};
        return _getDeviceProperties(_device,ref device)==0 &&
            EligibleDevice(device.VendorId,device.Type,device.Flags) &&
            Convert.ToHexString(device.Uuid)==_deviceUuid &&
            _getFrequencyProperties(_gpuFreqDomain,ref freq)==0 &&
            EligibleDomain(freq.Type,freq.OnSubdevice,freq.CanControl,freq.Min,freq.Max);
    }

    public (bool Ok,string Error) SetClockMhz(int targetMhz)
    {
        lock(_gate)
        {
            EnsureInitializedLocked();
            if(!_available || _setRange==null || _getRange==null)
                return(FalseResult());
            try
            {
                if(!RevalidateTargetLocked()) return (false,"Intel 核显身份或频率域已变化，未写入");
                if(targetMhz<=0 && !_hasOwnedRange)return (true,string.Empty); // read-only session never restores someone else's setting
                if(_getRange(_gpuFreqDomain,out var current)!=0 || !double.IsFinite(current.Min) || !double.IsFinite(current.Max))
                    return(false,"Intel 核显原频率范围不可确认，未写入");
                if(_hasOwnedRange && !SameRange(current,_ownedRange))
                {
                    _hasOwnedRange=false; _hasOriginalRange=false;
                    return(false,"Intel 核显频率已由其他程序改变，本次未覆盖");
                }
                ZesFreqRange target;
                if(targetMhz<=0)
                {
                    if(!_hasOriginalRange)return(false,"未保存可信原范围，未盲目归零");
                    target=_originalRange;
                }
                else
                {
                    if(!_hasOwnedRange){_originalRange=current;_hasOriginalRange=true;}
                    double clock=Math.Clamp(targetMhz,Math.Max(300,_hwMinMhz),Math.Min(3200,_hwMaxMhz));
                    target=new ZesFreqRange{Min=clock,Max=clock};
                }
                if(SameRange(current,target))
                {
                    if(targetMhz<=0){_hasOwnedRange=false;_hasOriginalRange=false;}
                    return(true,string.Empty);
                }
                uint result=_setRange(_gpuFreqDomain,ref target);
                if(result!=0)return(false,$"Intel Sysman 命令被拒绝 (0x{result:X8})");
                _ownedRange=target;
                _hasOwnedRange=true;
                if(_getRange(_gpuFreqDomain,out var applied)!=0 || !SameRange(applied,target))
                {
                    return(false,"Intel 核显调频已受理但范围回读未确认，不盲目覆盖");
                }
                _hasOwnedRange=targetMhz>0;
                _ownedRange=applied;
                if(!_hasOwnedRange)_hasOriginalRange=false;
                _lastError="";
                return(true,"");
            }
            catch(Exception ex){return(false,"Intel Sysman 设频异常: "+ex.Message);}
        }
    }
    private (bool Ok,string Error) FalseResult()=> (false,string.IsNullOrWhiteSpace(_lastError) ? "未检测到可确认的 Intel 核显调频接口" : _lastError);

	private void EnsureInitializedLocked()
	{
		if (_initAttempted)
		{
			return;
		}
		_initAttempted = true;
		try
		{
			Environment.SetEnvironmentVariable("ZES_ENABLE_SYSMAN", "1");
			if (!NativeLibrary.TryLoad("ze_loader.dll", out _lib))
			{
				_lastError = "系统未安装 Intel Level Zero 运行库 (ze_loader.dll)";
				return;
			}
			ZeInitDelegate? export = GetExport<ZeInitDelegate>("zeInit");
			ZeDriverGetDelegate? export2 = GetExport<ZeDriverGetDelegate>("zeDriverGet");
			ZeDeviceGetDelegate? export3 = GetExport<ZeDeviceGetDelegate>("zeDeviceGet");
			ZesDeviceEnumFrequencyDomainsDelegate? export4 = GetExport<ZesDeviceEnumFrequencyDomainsDelegate>("zesDeviceEnumFrequencyDomains");
			ZesFrequencyGetPropertiesDelegate? export5 = GetExport<ZesFrequencyGetPropertiesDelegate>("zesFrequencyGetProperties");
			ZesFrequencyGetRangeDelegate? export6 = GetExport<ZesFrequencyGetRangeDelegate>("zesFrequencyGetRange");
			_setRange = GetExport<ZesFrequencySetRangeDelegate>("zesFrequencySetRange");
            _getRange=export6; _getFrequencyProperties=export5;
            _getDeviceProperties=GetExport<ZeDeviceGetPropertiesDelegate>("zeDeviceGetProperties");
			if (export == null || export2 == null || export3 == null || export4 == null || _setRange == null ||
                 _getDeviceProperties==null || _getRange==null || _getFrequencyProperties==null || export5==null)
			{
				_lastError = "ze_loader.dll 缺少 Sysman 调频导出函数";
				return;
			}
			if (export(0u) != 0)
			{
				_lastError = "zeInit 初始化失败";
				return;
			}
			uint count = 0u;
			if (export2(ref count, null) != 0 || count == 0)
			{
				_lastError = "未发现可用 Intel Level Zero 驱动";
				return;
			}
			nint[] array = new nint[count];
			if (export2(ref count, array) != 0)
			{
				return;
			}
            int integratedCount=0,domainCount=0;
            foreach(nint driver in array)
            {
                uint devicesCount=0;
                if(export3(driver,ref devicesCount,null)!=0) return;
                if(devicesCount==0)continue;
                if(devicesCount>128)return;
                nint[] devices=new nint[devicesCount];
                if(export3(driver,ref devicesCount,devices)!=0 || devicesCount!=devices.Length)return;
                foreach(var device in devices)
                {
                    var props=DevicePropertyBuffer();
                    if(_getDeviceProperties(device,ref props)!=0)return; // ambiguous enumeration
                    if(!EligibleDevice(props.VendorId,props.Type,props.Flags))continue;
                    integratedCount++;
                    uint freqCount=0;
                    if(export4(device,ref freqCount,null)!=0 || freqCount==0 || freqCount>64)return;
                    nint[] domains=new nint[freqCount];
                    if(export4(device,ref freqCount,domains)!=0 || freqCount!=domains.Length)return;
                    foreach(var domain in domains)
                    {
                        var spec=new ZesFreqProperties{SType=9};
                        if(export5(domain,ref spec)!=0)return;
                        if(!EligibleDomain(spec.Type,spec.OnSubdevice,spec.CanControl,spec.Min,spec.Max))continue;
                        ++domainCount;
                        if (props.Uuid==null || Array.TrueForAll(props.Uuid,b=>b==0)) return;
                        _device=device;_deviceUuid=Convert.ToHexString(props.Uuid);
                        _gpuFreqDomain=domain;_hwMinMhz=spec.Min;_hwMaxMhz=spec.Max;
                    }
                }
            }
            if(integratedCount==1 && domainCount==1 && RevalidateTargetLocked() && export6!(_gpuFreqDomain,out _)==0)
            {
                _available=true;_lastError="";return;
            }

			_lastError = "未找到可控的 Intel GPU 频率域";
		}
		catch (Exception ex)
		{
			_lastError = "Intel Level Zero 初始化异常: " + ex.Message;
		}
	}

	private T? GetExport<T>(string name) where T : Delegate
	{
		if (_lib == 0 || !NativeLibrary.TryGetExport(_lib, name, out var address))
		{
			return null;
		}
		return Marshal.GetDelegateForFunctionPointer<T>(address);
	}

	public void Dispose()
	{
		lock (_gate)
		{
            if(_hasOwnedRange)
            {
                try { _=SetClockMhz(0); } catch {}
            }
			_available = false;
			_gpuFreqDomain = 0;
			if (_lib != 0)
			{
				try
				{
					NativeLibrary.Free(_lib);
				}
				catch
				{
				}
				_lib = 0;
			}
		}
	}
}
