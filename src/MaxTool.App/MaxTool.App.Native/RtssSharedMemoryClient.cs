using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class RtssSharedMemoryClient : IDisposable
{
	private static class Header
	{
		public const int Magic = 0;

		public const int Version = 4;

		public const int EntryBytes = 20;

		public const int ArrayStart = 24;

		public const int ArraySlots = 28;

		public const int FrameSerial = 32;

		public const int MinimumBytes = 40;
	}

	private static class Row
	{
		public const int TextStart = 0;

		public const int TextBytes = 256;

		public const int OwnerStart = 256;

		public const int OwnerBytes = 256;

		public const int LongTextStart = 512;

		public const int LongTextBytes = 4096;

		public const int ObjectStart = 4608;

		public const int ObjectBytes = 262144;

		public const int TailTextStart = 266752;

		public const int TailTextBytes = 32768;
	}

	private static class WingetInstaller
	{
		public static async Task<(bool Ok, string Error)> RunAsync(CancellationToken ct)
		{
			string? text = LocateWinget();
			if (string.IsNullOrWhiteSpace(text))
			{
				return (Ok: false, Error: "系统未安装 winget，无法静默拉取 RTSS");
			}
			try
			{
				using Process? process = Process.Start(new ProcessStartInfo
				{
					FileName = text,
					Arguments = "install --id Guru3D.RTSS --exact --silent --accept-source-agreements --accept-package-agreements",
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = false,
					RedirectStandardError = false
				});
				if (process == null)
				{
					return (Ok: false, Error: "无法拉起 winget 安装 RTSS");
				}
				using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
				timeout.CancelAfter(TimeSpan.FromMinutes(3.0));
				await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
				return (process.ExitCode == 0) ? (Ok: true, Error: string.Empty) : (Ok: false, Error: $"winget 安装 RTSS 失败 (退出码 {process.ExitCode})");
			}
			catch (OperationCanceledException)
			{
				return (Ok: false, Error: "安装 RTSS 超时或已取消");
			}
			catch (Exception ex2)
			{
				return (Ok: false, Error: "自动安装 RTSS 异常：" + ex2.Message);
			}
		}

		private static string? LocateWinget()
		{
			string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
			if (File.Exists(text))
			{
				return text;
			}
			string? environmentVariable = Environment.GetEnvironmentVariable("PATH");
			if (string.IsNullOrWhiteSpace(environmentVariable))
			{
				return null;
			}
			string[] array = environmentVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
			foreach (string text2 in array)
			{
				try
				{
					string text3 = Path.Combine(text2.Trim(), "winget.exe");
					if (File.Exists(text3))
					{
						return text3;
					}
				}
				catch
				{
				}
			}
			return null;
		}
	}

	private readonly record struct SegmentLayout(uint Version, uint EntryBytes, uint ArrayStart, uint SlotCount);

	private sealed class HooksBridge
	{
		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void ProfileNameFn([MarshalAs(UnmanagedType.LPStr)] string profile);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private delegate bool ReadPropertyFn([MarshalAs(UnmanagedType.LPStr)] string propertyName, nint value, uint size);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private delegate bool WritePropertyFn([MarshalAs(UnmanagedType.LPStr)] string propertyName, nint value, uint size);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void RefreshFn();

		private nint _library;

		private ProfileNameFn? _loadProfile;

		private ProfileNameFn? _saveProfile;

		private ReadPropertyFn? _readProperty;

		private WritePropertyFn? _writeProperty;

		private RefreshFn? _refresh;

		public bool EnsureLoaded(out string error)
		{
			error = string.Empty;
			if (_library != 0 && _loadProfile != null && _saveProfile != null && _readProperty != null && _writeProperty != null && _refresh != null)
			{
				return true;
			}
			string? text = ScanRtssInstall();
			if (string.IsNullOrWhiteSpace(text))
			{
				error = "未检测到已安装的 RTSS (RivaTuner Statistics Server)。";
				return false;
			}
			string? directoryName = Path.GetDirectoryName(text);
			if (string.IsNullOrWhiteSpace(directoryName))
			{
				error = "无法定位 RTSS 安装目录。";
				return false;
			}
			string text2 = Path.Combine(directoryName, Environment.Is64BitProcess ? "RTSSHooks64.dll" : "RTSSHooks.dll");
			if (!File.Exists(text2))
			{
				error = "未找到 RTSS 接口库：" + Path.GetFileName(text2) + "。";
				return false;
			}
			if (!NativeLibrary.TryLoad(text2, out var handle))
			{
				error = "加载 " + Path.GetFileName(text2) + " 失败。";
				return false;
			}
			if (!NativeLibrary.TryGetExport(handle, "LoadProfile", out var address) || !NativeLibrary.TryGetExport(handle, "SaveProfile", out var address2) || !NativeLibrary.TryGetExport(handle, "GetProfileProperty", out var address3) || !NativeLibrary.TryGetExport(handle, "SetProfileProperty", out var address4) || !NativeLibrary.TryGetExport(handle, "UpdateProfiles", out var address5))
			{
				NativeLibrary.Free(handle);
				error = "RTSS 接口库缺少 FramerateLimit 导出函数。";
				return false;
			}
			_library = handle;
			_loadProfile = Marshal.GetDelegateForFunctionPointer<ProfileNameFn>(address);
			_saveProfile = Marshal.GetDelegateForFunctionPointer<ProfileNameFn>(address2);
			_readProperty = Marshal.GetDelegateForFunctionPointer<ReadPropertyFn>(address3);
			_writeProperty = Marshal.GetDelegateForFunctionPointer<WritePropertyFn>(address4);
			_refresh = Marshal.GetDelegateForFunctionPointer<RefreshFn>(address5);
			return true;
		}

		public bool TryGetInt(string profile, string propertyName, out int value)
		{
			value = 0;
			if (_library == 0 || _loadProfile == null || _readProperty == null)
			{
				return false;
			}
			nint num = Marshal.AllocHGlobal(4);
			try
			{
				Marshal.WriteInt32(num, 0);
				_loadProfile(profile);
				if (!_readProperty(propertyName, num, 4u))
				{
					return false;
				}
				value = Marshal.ReadInt32(num);
				return true;
			}
			catch
			{
				return false;
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}

		public bool TrySetInt(string profile, string propertyName, int value, bool persist, out string error)
		{
			error = string.Empty;
			if (_loadProfile == null || _writeProperty == null || _refresh == null || (persist && _saveProfile == null)) { error = "RTSS API unavailable"; return false; }
			nint num = Marshal.AllocHGlobal(4);
			try
			{
				Marshal.WriteInt32(num, value);
				_loadProfile(profile);
				if (!_writeProperty(propertyName, num, 4u))
				{
					error = "RTSS 拒绝写入 " + propertyName + " 属性，请确认 RTSS 已运行。";
					return false;
				}
				if (persist && _saveProfile != null)
				{
					_saveProfile(string.Empty);
				}
				_refresh();
				return true;
			}
			catch (Exception ex)
			{
				error = "设置 RTSS 属性 " + propertyName + " 失败：" + ex.Message;
				return false;
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}

		public void Release()
		{
			if (_library != 0)
			{
				try
				{
					NativeLibrary.Free(_library);
				}
				catch
				{
				}
				_library = 0;
				_loadProfile = null;
				_saveProfile = null;
				_readProperty = null;
				_writeProperty = null;
				_refresh = null;
			}
		}
	}

	private const string SegmentName = "RTSSSharedMemoryV2";

	private const string RtssImageName = "RTSS";

	private const string DownloadPage = "https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/";

	private const uint Magic = 1381258067u;

	private const uint FirstReadableVersion = 131072u;

	private const uint ExtendedTextVersion = 131079u;

	private const uint ObjectBufferVersion = 131084u;

	private const uint TailTextVersion = 131092u;

	private static readonly object PublishGate = new object();

	private readonly object _sync = new object();

	private readonly SemaphoreSlim _startGate = new SemaphoreSlim(1, 1);

	private readonly HooksBridge _hooks = new HooksBridge();

	private readonly string _ownerTag = $"MaxTool-{Environment.ProcessId}-{Guid.NewGuid():N}";

	private DateTime _lastStatusProbe = DateTime.MinValue;

	private DateTime _lastInstallProbe = DateTime.MinValue;

	private DateTime _lastLimitProbe = DateTime.MinValue;

	private bool _statusCache;

	private string? _exePathCache;

	private int? _limitCache;

	private bool _ownsSlot;

	internal const int MaximumAppSampleWindowMs = 5000;

	private static int _removed;

	private static int _claims;

	private static volatile string _display = "当前进程尚未发布";

	private long _nextSweep;

	public static string DisplayReport => $"RTSS: {_display}，认领次数={_claims}，清除重复/过期槽位={_removed}";

	public bool IsRtssInstalled(bool forceProbe = false)
	{
		return !string.IsNullOrWhiteSpace(FindRtssExecutablePath(forceProbe));
	}

	public string? FindRtssExecutablePath(bool forceProbe = false)
	{
		lock (_sync)
		{
			if (!forceProbe && DateTime.UtcNow - _lastInstallProbe < TimeSpan.FromSeconds(5.0) && (_exePathCache == null || File.Exists(_exePathCache)))
			{
				return _exePathCache;
			}
			_lastInstallProbe = DateTime.UtcNow;
			_exePathCache = ScanRtssInstall();
			return _exePathCache;
		}
	}

	public async Task<RtssEnsureResult> EnsureRtssRunningAsync(bool allowInstall, CancellationToken ct = default(CancellationToken))
	{
		await _startGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (IsRtssRunning(forceProbe: true) && IsRtssProcessRunning())
			{
				return new RtssEnsureResult(Running: true, Installed: true, Launched: false, InstalledNow: false, "RTSS 已在运行并就绪");
			}
			string? text = FindRtssExecutablePath(forceProbe: true);
			bool installedNow = false;
			if (string.IsNullOrWhiteSpace(text))
			{
				if (!allowInstall)
				{
					return new RtssEnsureResult(Running: false, Installed: false, Launched: false, InstalledNow: false, "未检测到已安装的 RTSS");
				}
				(bool, string) obj = await WingetInstaller.RunAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				bool item = obj.Item1;
				string item2 = obj.Item2;
				text = FindRtssExecutablePath(forceProbe: true);
				if (!item || string.IsNullOrWhiteSpace(text))
				{
					OpenDownloadPage();
					string message = (string.IsNullOrWhiteSpace(item2) ? "自动安装 RTSS 未完成，已为你打开官方下载页，安装后点「立即启动 RTSS」即可" : (item2 + "；已打开官方下载页供手动安装"));
					return new RtssEnsureResult(Running: false, Installed: false, Launched: false, InstalledNow: false, message);
				}
				installedNow = true;
			}
			bool launched;
			try
			{
				launched = RtssWindowHider.StartQuiet(text);
			}
			catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
			{
				return new RtssEnsureResult(Running: false, Installed: true, Launched: false, installedNow, "已取消启动 RTSS 的管理员授权，暂保持原生悬浮窗显示");
			}
			catch (Exception ex2)
			{
				return new RtssEnsureResult(Running: false, Installed: true, Launched: false, installedNow, "启动 RTSS 失败：" + ex2.Message);
			}
			for (int attempt = 0; attempt < 22; attempt++)
			{
				await Task.Delay(250, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (IsRtssRunning(forceProbe: true))
				{
					return new RtssEnsureResult(Running: true, Installed: true, launched, installedNow, installedNow ? "已自动安装并启动 RTSS，OSD 穿透通道已就绪" : "已自动启动本机 RTSS，OSD 穿透通道已就绪");
				}
			}
			return new RtssEnsureResult(Running: false, Installed: true, launched, installedNow, "已拉起 RTSS 进程，但共享内存尚未就绪，请稍等片刻或确认 RTSS 托盘图标已启动");
		}
		finally
		{
			_startGate.Release();
		}
	}

	private static string? ScanRtssInstall()
	{
		string[] array = new string[2] { "SOFTWARE\\WOW6432Node\\Unwinder\\RTSS", "SOFTWARE\\Unwinder\\RTSS" };
		string[] array2 = array;
		foreach (string name in array2)
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey(name, writable: false);
			if (registryKey == null)
			{
				continue;
			}
			if (registryKey.GetValue("InstallPath") is string text && !string.IsNullOrWhiteSpace(text) && File.Exists(text))
			{
				return text;
			}
			if (registryKey.GetValue("InstallDir") is string text2 && !string.IsNullOrWhiteSpace(text2))
			{
				string text3 = Path.Combine(text2, "RTSS.exe");
				if (File.Exists(text3))
				{
					return text3;
				}
			}
		}
		Environment.SpecialFolder[] array3 = new Environment.SpecialFolder[2]
		{
			Environment.SpecialFolder.ProgramFilesX86,
			Environment.SpecialFolder.ProgramFiles
		};
		for (int j = 0; j < array3.Length; j++)
		{
			string text4 = Path.Combine(Environment.GetFolderPath(array3[j]), "RivaTuner Statistics Server", "RTSS.exe");
			if (File.Exists(text4))
			{
				return text4;
			}
		}
		array = new string[2] { "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall" };
		for (int k = 0; k < array.Length; k++)
		{
			string? text5 = ScanUninstallEntries(array[k]);
			if (text5 != null)
			{
				return text5;
			}
		}
		return null;
	}

	private static string? ScanUninstallEntries(string rootPath)
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey(rootPath, writable: false);
			if (registryKey == null)
			{
				return null;
			}
			string[] subKeyNames = registryKey.GetSubKeyNames();
			foreach (string name in subKeyNames)
			{
				using RegistryKey? registryKey2 = registryKey.OpenSubKey(name, writable: false);
				if (registryKey2 != null && LooksLikeRtss(registryKey2.GetValue("DisplayName") as string))
				{
					string? text = TryExeFromLocation(registryKey2.GetValue("InstallLocation") as string);
					if (text != null)
					{
						return text;
					}
					string? text2 = TryExeFromIcon(registryKey2.GetValue("DisplayIcon") as string);
					if (text2 != null)
					{
						return text2;
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static bool LooksLikeRtss(string? displayName)
	{
		if (string.IsNullOrEmpty(displayName))
		{
			return false;
		}
		if (!displayName.Contains("RivaTuner", StringComparison.OrdinalIgnoreCase))
		{
			return displayName.Contains("RTSS", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static string? TryExeFromLocation(string? location)
	{
		if (string.IsNullOrWhiteSpace(location))
		{
			return null;
		}
		string text = Path.Combine(location.Trim('"'), "RTSS.exe");
		if (!File.Exists(text))
		{
			return null;
		}
		return text;
	}

	private static string? TryExeFromIcon(string? displayIcon)
	{
		if (string.IsNullOrWhiteSpace(displayIcon))
		{
			return null;
		}
		string? directoryName = Path.GetDirectoryName(displayIcon.Trim().Trim('"').Split(',')[0].Trim('"'));
		if (string.IsNullOrWhiteSpace(directoryName))
		{
			return null;
		}
		string text = Path.Combine(directoryName, "RTSS.exe");
		if (!File.Exists(text))
		{
			return null;
		}
		return text;
	}

	private static void OpenDownloadPage()
	{
		try
		{
			Process.Start(new ProcessStartInfo("https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/")
			{
				UseShellExecute = true
			});
		}
		catch
		{
		}
	}

	public bool IsRtssRunning(bool forceProbe = false)
	{
		lock (_sync)
		{
			if (!forceProbe && DateTime.UtcNow - _lastStatusProbe < TimeSpan.FromMilliseconds(1500.0))
			{
				return _statusCache;
			}
			_lastStatusProbe = DateTime.UtcNow;
			_statusCache = SegmentHeaderReadable();
			return _statusCache;
		}
	}

	public bool IsRtssProcessRunning()
	{
		Process[] processesByName;
		try
		{
			processesByName = Process.GetProcessesByName("RTSS");
		}
		catch
		{
			return false;
		}
		try
		{
			return processesByName.Length != 0;
		}
		finally
		{
			Process[] array = processesByName;
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Dispose();
			}
		}
	}

	public bool SetRuntimeDetectionLevel(int level, out string error)
	{
		int value = Math.Clamp(level, 0, 3);
		lock (_sync)
		{
			if (!_hooks.EnsureLoaded(out error))
			{
				return false;
			}
			return _hooks.TrySetInt("Global", "AppDetectionLevel", value, persist: false, out error);
		}
	}

	public bool SetRuntimeInjectionDelay(int delayMs, out string error)
	{
		int value = Math.Clamp(delayMs, 0, 60000);
		lock (_sync)
		{
			if (!_hooks.EnsureLoaded(out error))
			{
				return false;
			}
			return _hooks.TrySetInt("Global", "InjectionDelay", value, persist: false, out error);
		}
	}

	public int GetRuntimeDetectionLevel()
	{
		lock (_sync)
		{
			if (!_hooks.EnsureLoaded(out string _))
			{
				return -1;
			}
			int value;
			return _hooks.TryGetInt("Global", "AppDetectionLevel", out value) ? value : (-1);
		}
	}

	public bool UpdateOsd(string text, byte[]? embeddedObjectBuffer = null)
	{
		if (string.IsNullOrEmpty(text))
		{
			ClearOsd();
			return false;
		}
		lock (_sync)
		{
			try
			{
				using MemoryMappedFile memoryMappedFile = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.ReadWrite);
				using MemoryMappedViewAccessor view = memoryMappedFile.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.ReadWrite);
				bool ready;
				bool num = UpdateMappedOsd(view, text, embeddedObjectBuffer, out ready);
				_display = (num ? $"写入正常 字符={text.Length} 对象字节={((embeddedObjectBuffer != null) ? embeddedObjectBuffer.Length : 0)}" : (ready ? "写入失败或无空槽" : "共享区无效"));
				_statusCache = ready;
				_lastStatusProbe = DateTime.UtcNow;
				return num;
			}
			catch (FileNotFoundException)
			{
				_display = "等待重新连接";
				_nextSweep = 0L;
				_statusCache = false;
				_lastStatusProbe = DateTime.UtcNow;
				return false;
			}
			catch (Exception ex2)
			{
				_display = "写入异常 " + ex2.GetType().Name;
				return false;
			}
		}
	}

	public void ClearOsd()
	{
		lock (_sync)
		{
			if (!_ownsSlot)
			{
				return;
			}
			try
			{
				using MemoryMappedFile memoryMappedFile = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.ReadWrite);
				using MemoryMappedViewAccessor view = memoryMappedFile.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.ReadWrite);
				ReleaseMappedOsd(view);
			}
			catch (FileNotFoundException)
			{
				_ownsSlot = false;
			}
			catch
			{
			}
		}
	}

	internal bool UpdateMappedOsd(MemoryMappedViewAccessor view, string text, byte[]? objects, out bool ready)
	{
		lock (PublishGate)
		{
			ready = TryReadLayout(view, requireWholeArray: true, out var layout);
			if (!ready || text.Length == 0)
			{
				return false;
			}
			int num = PickSlot(view, layout, allowFree: true);
			if (num < 1)
			{
				return false;
			}
			long num2 = layout.ArrayStart + num * layout.EntryBytes;
			long offset = num2 + 256;
			string text2 = ReadAscii(view, offset, 256);
			if (text2.Length == 0)
			{
				Interlocked.Increment(ref _claims);
				WriteAscii(view, offset, 256, _ownerTag);
			}
			else if (!string.Equals(text2, _ownerTag, StringComparison.Ordinal))
			{
				return false;
			}
			if (!OwnerIsSelf(view, num2))
			{
				return false;
			}
			_ownsSlot = true;
			bool num3 = layout.Version >= 131079 && layout.EntryBytes >= 4608;
			bool flag = layout.Version >= 131092 && layout.EntryBytes >= 299520;
			bool flag2 = layout.Version >= 131084 && layout.EntryBytes >= 266752;
			if (num3)
			{
				view.Write(num2, (byte)0);
				WriteOsdText(view, num2 + 512, 4096, text);
			}
			else
			{
				WriteOsdText(view, num2, 256, text);
			}
			if (flag)
			{
				view.Write(num2 + 266752, (byte)0);
			}
			if (flag2)
			{
				if (objects != null && objects.Length != 0)
				{
					view.WriteArray(num2 + 4608, objects, 0, Math.Min(objects.Length, 262144));
				}
				else
				{
					view.Write(num2 + 4608, 0u);
				}
			}
			if (!OwnerIsSelf(view, num2))
			{
				return false;
			}
			BumpSerial(view);
			return true;
		}
	}

	internal bool ReleaseMappedOsd(MemoryMappedViewAccessor view)
	{
		lock (PublishGate)
		{
			if (!_ownsSlot || !TryReadLayout(view, requireWholeArray: true, out var layout))
			{
				return false;
			}
			int num = PickSlot(view, layout, allowFree: false);
			if (num < 1)
			{
				_ownsSlot = false;
				return false;
			}
			long rowStart = layout.ArrayStart + num * layout.EntryBytes;
			if (!OwnerIsSelf(view, rowStart))
			{
				return false;
			}
			if (!Erase(view, layout, rowStart, _ownerTag))
			{
				return false;
			}
			_display = "已清除";
			_ownsSlot = false;
			return true;
		}
	}

	private bool OwnerIsSelf(MemoryMappedViewAccessor view, long rowStart)
	{
		return string.Equals(ReadAscii(view, rowStart + 256, 256), _ownerTag, StringComparison.Ordinal);
	}

	private static void BumpSerial(MemoryMappedViewAccessor view)
	{
		uint num = view.ReadUInt32(32L);
		view.Write(32L, num + 1);
	}

	public bool SetRuntimeOsdEnabled(bool enabled, out string error)
	{
		lock (_sync)
		{
			if (!_hooks.EnsureLoaded(out error))
			{
				return false;
			}
			return _hooks.TrySetInt(string.Empty, "EnableOSD", enabled ? 1 : 0, persist: false, out error);
		}
	}

	public int? GetGlobalFramerateLimit(bool forceProbe = false)
	{
		int? num;
		lock (_sync)
		{
			if (IsRtssProcessRunning())
			{
				num = ((forceProbe || !(DateTime.UtcNow - _lastLimitProbe < TimeSpan.FromSeconds(2.0))) ? ProbeLimitLocked() : _limitCache);
			}
			else
			{
				_lastLimitProbe = DateTime.MinValue;
				num = null;
				num = (_limitCache = num);
			}
		}
		return num;
	}

	private int? ProbeLimitLocked()
	{
		_lastLimitProbe = DateTime.UtcNow;
		string error;
		int value;
		return _limitCache = ReadLimitFromRtss(IsRtssProcessRunning, () => (_hooks.EnsureLoaded(out error) && _hooks.TryGetInt(string.Empty, "FramerateLimit", out value)) ? new int?(value) : null);
	}

	internal static int? ReadLimitFromRtss(Func<bool> isRunning, Func<int?> read)
	{
		if (!isRunning())
		{
			return null;
		}
		int? result = read();
		if (!isRunning() || !result.HasValue || result.GetValueOrDefault() < 0)
		{
			return null;
		}
		return result;
	}

	public (bool Accepted, int? ReadBack, string Error) SetGlobalFramerateLimit(int limitFps)
	{
		int value = ((limitFps > 0) ? Math.Clamp(limitFps, 15, 300) : 0);
		lock (_sync)
		{
			_limitCache = null;
			_lastLimitProbe = DateTime.MinValue;
			if (!IsRtssProcessRunning())
			{
				return (Accepted: false, ReadBack: null, Error: "RTSS 未运行，无法写入并复查全局上限。");
			}
			if (!_hooks.EnsureLoaded(out string error) || !_hooks.TrySetInt(string.Empty, "FramerateLimit", value, persist: true, out error))
			{
				return (Accepted: false, ReadBack: null, Error: error);
			}
			return (Accepted: true, ReadBack: ProbeLimitLocked(), Error: string.Empty);
		}
	}

	public void Dispose()
	{
		ClearOsd();
		lock (_sync)
		{
			_hooks.Release();
		}
	}

	private static bool SegmentHeaderReadable()
	{
		try
		{
			using MemoryMappedFile memoryMappedFile = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
			using MemoryMappedViewAccessor view = memoryMappedFile.CreateViewAccessor(0L, 64L, MemoryMappedFileAccess.Read);
			SegmentLayout layout;
			return TryReadLayout(view, requireWholeArray: false, out layout);
		}
		catch
		{
			return false;
		}
	}

	private static bool TryReadLayout(MemoryMappedViewAccessor view, bool requireWholeArray, out SegmentLayout layout)
	{
		layout = default(SegmentLayout);
		if (view.Capacity < 40)
		{
			return false;
		}
		if (view.ReadUInt32(0L) != 1381258067)
		{
			return false;
		}
		uint num = view.ReadUInt32(4L);
		if (num < 131072)
		{
			return false;
		}
		uint num2 = view.ReadUInt32(20L);
		uint num3 = view.ReadUInt32(24L);
		uint num4 = view.ReadUInt32(28L);
		if (num2 < 512 || num4 < 2 || num4 > 64 || num3 < 36)
		{
			return false;
		}
		if (requireWholeArray && num3 + (long)num4 * (long)num2 > view.Capacity)
		{
			return false;
		}
		layout = new SegmentLayout(num, num2, num3, num4);
		return true;
	}

	internal static int ReadGameFps(int target, int[] children, out int source, out uint stamp, out int ageMs)
	{
		source = 0;
		stamp = 0u;
		ageMs = int.MaxValue;
		try
		{
			using MemoryMappedFile memoryMappedFile = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
			using MemoryMappedViewAccessor v = memoryMappedFile.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read);
			return ReadAppSample(v, target, children, (uint)Environment.TickCount, out source, out stamp, out ageMs);
		}
		catch
		{
			return 0;
		}
	}

	internal static int ReadAppSample(MemoryMappedViewAccessor v, int pid, int[] children, uint now, out int source)
	{
		uint stamp;
		int ageMs;
		return ReadAppSample(v, pid, children, now, out source, out stamp, out ageMs);
	}

	internal static int ReadAppSample(MemoryMappedViewAccessor v, int pid, int[] children, uint now, out int source, out uint stamp, out int ageMs)
	{
		source = 0;
		stamp = 0u;
		ageMs = int.MaxValue;
		if (pid <= 4 || v.Capacity < 32 || v.ReadUInt32(0L) != 1381258067 || v.ReadUInt32(4L) >> 16 != 2)
		{
			return 0;
		}
		uint num = v.ReadUInt32(8L);
		uint num2 = v.ReadUInt32(12L);
		uint num3 = v.ReadUInt32(16L);
		if (num < 284 || num3 > 4096 || num2 < 32 || num2 + (long)num * (long)num3 > v.Capacity)
		{
			return 0;
		}
		int result = 0;
		for (int i = 0; i < num3; i++)
		{
			long num4 = num2 + i * num;
			int num5 = v.ReadInt32(num4);
			if (num5 <= 4 || (num5 != pid && !children.Contains(num5)))
			{
				continue;
			}
			uint num6 = v.ReadUInt32(num4 + 268);
			uint num7 = v.ReadUInt32(num4 + 272);
			uint num8 = v.ReadUInt32(num4 + 276);
			uint num9 = num7 - num6;
			if (num9 < 100 || num9 > 5000 || false || now - num7 > 2500 || num8 == 0 || v.ReadInt32(num4) != num5 || v.ReadUInt32(num4 + 272) != num7)
			{
				continue;
			}
			string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(ReadAscii(v, num4 + 4, 260));
			if (string.IsNullOrEmpty(fileNameWithoutExtension) || EtwPresentFpsTracker.Excluded(fileNameWithoutExtension) || EtwPresentFpsTracker.IsLauncher(fileNameWithoutExtension))
			{
				continue;
			}
			double num10 = (double)num8 * 1000.0 / (double)num9;
			if (!(num10 < 1.0) && !(num10 > 2000.0))
			{
				source = num5;
				stamp = num7;
				ageMs = (int)(now - num7);
				result = (int)Math.Round(num10);
				if (num5 == pid)
				{
					break;
				}
			}
		}
		return result;
	}

	private static bool IsExpired(string tag)
	{
		if (!tag.StartsWith("MaxTool-", StringComparison.Ordinal))
		{
			return false;
		}
		string[] array = tag.Split('-');
		if (array.Length != 3 || !Guid.TryParseExact(array[2], "N", out var _) || !int.TryParse(array[1], out var result2) || result2 <= 0 || result2 == Environment.ProcessId)
		{
			return false;
		}
		try
		{
			using (Process.GetProcessById(result2))
			{
				return false;
			}
		}
		catch (ArgumentException)
		{
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static bool Erase(MemoryMappedViewAccessor view, SegmentLayout layout, long rowStart, string tag)
	{
		if (ReadAscii(view, rowStart + 256, 256) != tag)
		{
			return false;
		}
		view.Write(rowStart, (byte)0);
		if (layout.Version >= 131079 && layout.EntryBytes >= 4608)
		{
			view.Write(rowStart + 512, (byte)0);
		}
		if (layout.Version >= 131092 && layout.EntryBytes >= 299520)
		{
			view.Write(rowStart + 266752, (byte)0);
		}
		if (layout.Version >= 131084 && layout.EntryBytes >= 266752)
		{
			view.Write(rowStart + 4608, 0u);
		}
		if (ReadAscii(view, rowStart + 256, 256) != tag)
		{
			return false;
		}
		view.Write(rowStart + 256, (byte)0);
		BumpSerial(view);
		return true;
	}

	private int PickSlot(MemoryMappedViewAccessor view, SegmentLayout layout, bool allowFree)
	{
		int num = -1;
		int num2 = -1;
		bool flag = allowFree && Environment.TickCount64 >= _nextSweep;
		if (flag)
		{
			_nextSweep = Environment.TickCount64 + 15000;
		}
		for (uint num3 = 1u; num3 < layout.SlotCount; num3++)
		{
			long num4 = layout.ArrayStart + (long)num3 * (long)layout.EntryBytes;
			string text = ReadAscii(view, num4 + 256, 256);
			if (text == _ownerTag && num2 < 0)
			{
				num2 = (int)num3;
				if (!flag)
				{
					return num2;
				}
				continue;
			}
			if (flag && (text == _ownerTag || IsExpired(text)) && Erase(view, layout, num4, text))
			{
				Interlocked.Increment(ref _removed);
				text = string.Empty;
			}
			if (allowFree && num < 0 && text.Length == 0)
			{
				num = (int)num3;
			}
		}
		if (num2 <= 0)
		{
			return num;
		}
		return num2;
	}

	private static string ReadAscii(MemoryMappedViewAccessor view, long offset, int limit)
	{
		byte[] array = new byte[Math.Min(limit, 64)];
		view.ReadArray(offset, array, 0, array.Length);
		int num = Array.IndexOf(array, (byte)0);
		int num2 = ((num >= 0) ? num : array.Length);
		if (num2 != 0)
		{
			return Encoding.ASCII.GetString(array, 0, num2);
		}
		return string.Empty;
	}

	[DllImport("kernel32.dll")]
	private static extern uint GetACP();

	internal static byte[] EncodeOsdText(string text, uint page, int limit)
	{
		Encoding? encoding;
		switch (page)
		{
		case 65001u:
			encoding = Encoding.UTF8;
			break;
		case 936u:
		case 54936u:
			encoding = CodePagesEncodingProvider.Instance.GetEncoding((int)page);
			break;
		default:
			encoding = null;
			break;
		}
		Encoding? encoding2 = encoding;
		if (encoding2 == null)
		{
			text = text.Replace("实时帧率", "FPS", StringComparison.Ordinal).Replace("帧率", "FPS", StringComparison.Ordinal).Replace("实时功耗", "Live Power", StringComparison.Ordinal);
			encoding2 = Encoding.ASCII;
		}
		byte[] array = new byte[Math.Min(Math.Max(0, limit), encoding2.GetByteCount(text))];
		if (text.Length == 0 || array.Length < encoding2.GetByteCount(text.AsSpan(0, (!char.IsSurrogatePair(text, 0)) ? 1 : 2)))
		{
			return Array.Empty<byte>();
		}
		encoding2.GetEncoder().Convert(text.AsSpan(), array.AsSpan(), flush: false, out var _, out var bytesUsed, out var _);
		if (bytesUsed != array.Length)
		{
			return array[..bytesUsed];
		}
		return array;
	}

	private static void WriteOsdText(MemoryMappedViewAccessor view, long offset, int limit, string text)
	{
		byte[] array = EncodeOsdText(text, GetACP(), limit - 1);
		if (array.Length != 0)
		{
			view.WriteArray(offset, array, 0, array.Length);
		}
		view.Write(offset + array.Length, (byte)0);
	}

	private static void WriteAscii(MemoryMappedViewAccessor view, long offset, int limit, string text)
	{
		byte[] bytes = Encoding.ASCII.GetBytes(text);
		int num = Math.Min(bytes.Length, limit - 1);
		if (num > 0)
		{
			view.WriteArray(offset, bytes, 0, num);
		}
		view.Write(offset + num, (byte)0);
	}
}
