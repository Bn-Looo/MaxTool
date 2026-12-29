using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Diagnostics;

namespace MaxTool.App.Native;

public static class NvidiaDriverControl
{
	internal sealed record NvidiaDisplayTarget(uint DevInst, uint? RemovalPolicy, uint? Bus, uint? Address, bool DriverReady, bool HasProblem);

	private struct SP_DEVINFO_DATA
	{
		public uint cbSize;

		public Guid ClassGuid;

		public uint DevInst;

		public nint Reserved;
	}

	private const string DisplayService = "NVDisplay.ContainerLocalSystem";

	private const string ContainerService = "NvContainerLocalSystem";

	private const uint DIGCF_PRESENT = 2u;

	private const uint SPDRP_DEVICEDESC = 0u;

	private const uint SPDRP_HARDWAREID = 1u;

	private const uint CR_SUCCESS = 0u;

	private const uint DN_STARTED = 8u;

	private const uint DN_DRIVER_LOADED = 2u;

	private static readonly Guid DevClassDisplay = new Guid("4D36E968-E325-11CE-BFC1-08002BE10318");

	private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

	private static string _lastAction = string.Empty;

	private static long _guardStart = Environment.TickCount64;

	private static long _captionAt = -10000L;

	private static string _caption = "正在检查";

	private static readonly object CaptionLock = new object();

	private static long _deviceRevision;

	private static long _settleUntil;

    // Absence on a single SetupAPI sample can be a driver recovery, not a
    // real undock. Require repeated complete observations with the same device
    // revision and no long observation gap. Do not touch hardware to establish
    // absence; the original sixty-second startup/wake guard also still applies.
    internal sealed class StablePresenceTracker
    {
        private long _revision = -1;
        private long _first = -1;
        private long _last = -1;

        internal string Observe(string state, bool complete, int targets, long now, long revision)
        {
            if (state != "absent" || !complete || targets != 0 || now < 0)
            {
                _revision = revision;
                _first = _last = -1;
                return state == "ready" ? "ready" : "unknown";
            }
            if (revision != _revision || _first < 0 || now < _last || now - _last > 20000L)
            {
                _revision = revision;
                _first = now;
            }
            _last = now;
            return now - _first >= 30000L ? "absent" : "unknown";
        }
    }

    private static readonly object PresenceGate = new object();
    private static readonly StablePresenceTracker Presence = new StablePresenceTracker();

    internal static string ObserveStablePresence()
    {
        lock (PresenceGate)
        {
            long revision = Revision;
            long now = Environment.TickCount64;
            if (Settling) return Presence.Observe("unknown", false, 0, now, revision);
            try
            {
                string state = FindNvidiaDisplayDevice().State;
            if (state == "ready" && revision == Revision && !Settling)
                return Presence.Observe("ready", true, 1, now, revision);
            if (state == "absent")
            {
                var enumeration = ReadNvidiaDisplayTargets();
                if (revision == Revision && !Settling)
                    return Presence.Observe(state, enumeration.Complete, enumeration.Targets.Count, now, revision);
            }
            }
            catch { }
            return Presence.Observe("unknown", false, 0, now, Revision);
        }
    }


	internal static long GuardAge => Environment.TickCount64 - Interlocked.Read(ref _guardStart);

	internal static bool GuardComplete => PastGuard(Environment.TickCount64, GuardAge);

	internal static long Revision => Interlocked.Read(ref _deviceRevision);

	internal static bool Settling => Environment.TickCount64 < Interlocked.Read(ref _settleUntil);

	public static string FlagPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "nv-paused.flag");

	internal static void RenewGuard()
	{
		Interlocked.Exchange(ref _guardStart, Environment.TickCount64);
	}

	internal static bool PastGuard(long uptime, long age)
	{
		if (uptime >= 60000)
		{
			return age >= 60000;
		}
		return false;
	}

	internal static int IdleSeconds(int clean)
	{
		if (clean < 5)
		{
			return 60;
		}
		return 180;
	}

	internal static bool IsReadyNow()
	{
		return FindNvidiaDisplayDevice().State == "ready";
	}

	internal static string BackgroundCaption()
	{
		lock (CaptionLock)
		{
			long tickCount = Environment.TickCount64;
			if (tickCount - _captionAt < 3000)
			{
				return _caption;
			}
			_captionAt = tickCount;
			try
			{
				ServiceControllerStatus? serviceControllerStatus = ServiceState("NVDisplay.ContainerLocalSystem");
				ServiceControllerStatus? serviceControllerStatus2 = ServiceState("NvContainerLocalSystem");
				if (!serviceControllerStatus.HasValue || !serviceControllerStatus2.HasValue)
				{
					return _caption = "后台状态未确认";
				}
				if (serviceControllerStatus.GetValueOrDefault() == ServiceControllerStatus.Running || serviceControllerStatus2.GetValueOrDefault() == ServiceControllerStatus.Running)
				{
					return _caption = ((serviceControllerStatus.GetValueOrDefault() == ServiceControllerStatus.Stopped || serviceControllerStatus2.GetValueOrDefault() == ServiceControllerStatus.Stopped) ? "部分服务运行中" : "运行中");
				}
				bool flag = ((serviceControllerStatus.HasValue && (uint)serviceControllerStatus.GetValueOrDefault() <= 1u) ? true : false);
				bool flag2 = !flag;
				if (!flag2)
				{
					bool flag3 = ((serviceControllerStatus2.HasValue && (uint)serviceControllerStatus2.GetValueOrDefault() <= 1u) ? true : false);
					flag2 = !flag3;
				}
				if (flag2)
				{
					return _caption = "服务切换中";
				}
				if (serviceControllerStatus == (ServiceControllerStatus)0 && serviceControllerStatus2 == (ServiceControllerStatus)0)
				{
					return _caption = "未安装容器服务";
				}
				int num = CountContainers();
				return _caption = ((num == 0) ? "已暂停 · 残留 0 个" : $"服务已停止 · 仍有 {num} 个容器进程");
			}
			catch
			{
				return _caption = "后台状态未确认";
			}
		}
	}

	private static int CountContainers()
	{
		int num = 0;
		string[] array = new string[2] { "nvcontainer", "NVDisplay.Container" };
		for (int i = 0; i < array.Length; i++)
		{
			Process[] processesByName = Process.GetProcessesByName(array[i]);
			num += processesByName.Length;
			Process[] array2 = processesByName;
			for (int j = 0; j < array2.Length; j++)
			{
				array2[j].Dispose();
			}
		}
		return num;
	}

    private static readonly object TopologyGate = new object();
    private static string? _lastCompleteNvidiaTopology;

    internal static string? BuildCompleteNvidiaTopology(bool complete, IReadOnlyList<NvidiaDisplayTarget> targets)
    {
        if (!complete) return null;
        return string.Join(";", targets.Select(x => $"{x.DevInst:X}:{x.RemovalPolicy}:{x.Bus}:{x.Address}:{x.DriverReady}:{x.HasProblem}").OrderBy(x => x, StringComparer.Ordinal));
    }

    // A generic USB/WM_DEVICECHANGE notification is not by itself an NVIDIA
    // topology change. Incomplete reads are treated conservatively. Caller
    // should coalesce notifications off the window procedure.
    internal static bool DeviceChanged()
    {
        lock (TopologyGate)
        {
            string? signature = null;
            try { var current = ReadNvidiaDisplayTargets(); signature = BuildCompleteNvidiaTopology(current.Complete, current.Targets); }
            catch { }
            if (signature != null && _lastCompleteNvidiaTopology != null && string.Equals(signature, _lastCompleteNvidiaTopology, StringComparison.Ordinal)) return false;
            _lastCompleteNvidiaTopology = signature;
            Interlocked.Increment(ref _deviceRevision);
            Interlocked.Exchange(ref _settleUntil, Environment.TickCount64 + 2500);
            return true;
        }
    }

	internal static bool MayStop(bool auto, bool guardPassed, string state, int observations, bool game, bool changed)
	{
		if (CanPauseAfterDetection(auto, guardPassed, state) && observations >= 3 && !game)
		{
			return !changed;
		}
		return false;
	}

	internal static bool CanSample(long now, long next, bool settling)
	{
		if (!settling)
		{
			return now >= next;
		}
		return false;
	}

	internal static int RetryDelay(int misses)
	{
		if (misses > 1)
		{
			return misses switch
			{
				2 => 10000, 
				3 => 20000, 
				_ => 30000, 
			};
		}
		return 5000;
	}

	public static NvidiaDriverSnapshot Probe()
	{
		NvidiaDriverSnapshot nvidiaDriverSnapshot = new NvidiaDriverSnapshot
		{
			LastAction = _lastAction
		};
		(string State, string DeviceId, string Debug) tuple = FindNvidiaDisplayDevice();
		string item = tuple.State;
		string item2 = tuple.DeviceId;
		string item3 = tuple.Debug;
		nvidiaDriverSnapshot.DeviceState = item;
		nvidiaDriverSnapshot.EgpuPresent = item == "ready";
		nvidiaDriverSnapshot.DeviceId = item2;
		nvidiaDriverSnapshot.Debug = item3;
		nvidiaDriverSnapshot.DisplayServiceRunning = IsServiceRunning("NVDisplay.ContainerLocalSystem");
		nvidiaDriverSnapshot.ContainerServiceRunning = IsServiceRunning("NvContainerLocalSystem");
		try
		{
			if (File.Exists(FlagPath))
			{
				nvidiaDriverSnapshot.PausedFlagPresent = true;
				nvidiaDriverSnapshot.PausedFlagDetail = File.ReadAllText(FlagPath).Trim();
			}
		}
		catch
		{
		}
		return nvidiaDriverSnapshot;
	}

	public static async Task<string> ReconcileAsync(bool autoPause, string reason, Func<bool> blockPause, CancellationToken token = default(CancellationToken), Func<bool>? stillCurrent = null)
	{
		Func<bool> blockPause2 = blockPause;
		await Gate.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: false);
		long revision;
		try
		{
			if (!IsCurrentPreference(stillCurrent)) return "状态已更新，跳过旧请求。";
			revision = Revision;
			NvidiaDriverSnapshot nvidiaDriverSnapshot = Probe();
			string text = reason;
			if (((text == "startup" || text == "power-resume") ? true : false) || reason.Contains("resume", StringComparison.OrdinalIgnoreCase))
			{
				LogDisplayState(reason, nvidiaDriverSnapshot);
			}
			if (reason != "idle")
			{
				OsdEventLog.Write($"nvdriver detect reason={reason} state={nvidiaDriverSnapshot.DeviceState} revision={revision}");
			}
			bool flag = nvidiaDriverSnapshot.DeviceState == "ready";
			if (!flag)
			{
				bool flag2 = !autoPause;
				if (flag2)
				{
					text = reason;
					flag2 = ((text == "setting-off" || text == "egpu-toggle") ? true : false);
				}
				flag = flag2;
			}
			if (flag)
			{
				if (!nvidiaDriverSnapshot.PausedFlagPresent)
				{
					return string.Empty;
				}
				bool explicitDisable = !autoPause && (reason == "setting-off" || reason == "egpu-toggle");
                bool MayRestoreRecordedService() => IsCurrentPreference(stillCurrent) && (explicitDisable || (revision == Revision && !Settling && FindNvidiaDisplayDevice().State == "ready"));
                string text2 = await StartServicesAsync(token, MayRestoreRecordedService).ConfigureAwait(continueOnCapturedContext: false);
				_lastAction = (text2.Contains("state=running", StringComparison.Ordinal) ? "已恢复 MaxTool 暂停的显卡服务。" : "显卡服务还没全部恢复，可以稍后重试。");
				OsdEventLog.Write("nvdriver resume reason=" + reason + " " + text2);
				return _lastAction;
			}
			if (!CanPauseAfterDetection(autoPause, GuardComplete, nvidiaDriverSnapshot.DeviceState) || (!nvidiaDriverSnapshot.DisplayServiceRunning && !nvidiaDriverSnapshot.ContainerServiceRunning))
			{
				switch (nvidiaDriverSnapshot.DeviceState)
				{
				case "unknown":
				case "problem":
				case "initializing":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					return "显卡暂未确认可用，未暂停服务。";
				}
				return string.Empty;
			}
			if (ObserveStablePresence() != "absent" || Blocked())
			{
				OsdEventLog.Write("nvdriver hold reason=" + reason + " absence-unconfirmed-or-workload");
				return "游戏运行中或设备状态在变化，保持显卡服务。";
			}
			NvidiaDriverSnapshot nvidiaDriverSnapshot2 = nvidiaDriverSnapshot;
			for (int i = 2; i <= 3; i++)
			{
				await Task.Delay(1500, token).ConfigureAwait(continueOnCapturedContext: false);
				if (Blocked())
				{
					return "游戏运行中或设备状态在变化，保持显卡服务。";
				}
				nvidiaDriverSnapshot2 = Probe();
				OsdEventLog.Write($"nvdriver check={i} state={nvidiaDriverSnapshot2.DeviceState} revision={revision}");
				if (nvidiaDriverSnapshot2.DeviceState != "absent")
				{
					return "显卡状态还在变化，未暂停服务。";
				}
			}
			if (!MayStop(autoPause, GuardComplete, nvidiaDriverSnapshot2.DeviceState, 3, blockPause2(), revision != Revision || Settling))
			{
				return "游戏运行中或显卡状态不确定，未暂停服务。";
			}
			if (!nvidiaDriverSnapshot2.DisplayServiceRunning && !nvidiaDriverSnapshot2.ContainerServiceRunning)
			{
				return string.Empty;
			}
			(bool, IReadOnlyList<NvidiaDisplayTarget>) tuple = ReadNvidiaDisplayTargets();
			if (!tuple.Item1 || tuple.Item2.Count > 0 || ObserveStablePresence() != "absent" || Blocked())
			{
				return "显卡仍在或状态变化，不暂停后台。";
			}
			string paused = await StopServicesAsync(reason, Blocked, token).ConfigureAwait(continueOnCapturedContext: false);
			if (paused.Contains("state=stopped", StringComparison.Ordinal))
			{
				await Task.Delay(700, token).ConfigureAwait(continueOnCapturedContext: false);
				try
				{
					OsdEventLog.Write($"nvdriver remaining containers={CountContainers()}");
				}
				catch
				{
				}
			}
			_lastAction = (paused.Contains("state=stopped", StringComparison.Ordinal) ? "已确认显卡拔出，按你的设置暂停服务。" : "显卡服务未全部暂停，保留恢复记录。");
			OsdEventLog.Write("nvdriver pause reason=" + reason + " " + paused);
			return _lastAction;
		}
		finally
		{
			Gate.Release();
		}
		bool Blocked()
		{
			if (GuardComplete && revision == Revision && !Settling && IsCurrentPreference(stillCurrent))
			{
				return blockPause2();
			}
			return true;
		}
	}

	internal static void LogDisplayState(string reason, NvidiaDriverSnapshot snap)
	{
		string text = SystemControlService.ActiveDisplayPaths();
		string value = "unknown";
		try
		{
			using EventLogReader eventLogReader = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]")
			{
				ReverseDirection = true
			});
			using EventRecord eventRecord = eventLogReader.ReadEvent(TimeSpan.FromMilliseconds(400.0));
			if (eventRecord != null && eventRecord.Properties.Count > 0)
			{
				value = Convert.ToInt32(eventRecord.Properties[0].Value) switch
				{
					0 => "full", 
					1 => "hybrid", 
					_ => "other", 
				};
			}
		}
		catch
		{
		}
		OsdEventLog.Write($"dock {reason} boot={value} uptime={Environment.TickCount64} guardAge={GuardAge} driver={snap.DeviceState} displaySvc={snap.DisplayServiceRunning} container={snap.ContainerServiceRunning} paths={((text.Length == 0) ? "unknown" : text)}");
	}

	internal static bool CanPauseAfterDetection(bool requested, bool guardPassed, string state)
	{
		if (requested && guardPassed)
		{
			return state == "absent";
		}
		return false;
	}

	public static async Task<string> ForceResumeAsync(string reason, CancellationToken token = default(CancellationToken))
	{
		await Gate.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (!File.Exists(FlagPath))
			{
				return string.Empty;
			}
			string text = await StartServicesAsync(token).ConfigureAwait(continueOnCapturedContext: false);
			_lastAction = (text.Contains("state=running", StringComparison.Ordinal) ? "已恢复 MaxTool 暂停的显卡服务。" : "显卡服务还没全部恢复，保留恢复记录。");
			OsdEventLog.Write("nvdriver force-resume reason=" + reason + " " + text);
			return _lastAction;
		}
		finally
		{
			Gate.Release();
		}
	}

    private static bool IsCurrentPreference(Func<bool>? stillCurrent)
    {
        try { return stillCurrent == null || stillCurrent(); }
        catch { return false; }
    }

	private static async Task<string> StartServicesAsync(CancellationToken token, Func<bool>? stillCurrent = null)
	{
		if (!IsCurrentPreference(stillCurrent)) return "state=stale";
		string text;
		try
		{
			text = File.ReadAllText(FlagPath);
		}
		catch
		{
			return "state=untracked";
		}
		bool flag = text.Contains("plan=v2", StringComparison.Ordinal);
		bool displayWasOn = !flag || text.Contains("display=restore", StringComparison.Ordinal);
		bool containerWasOn = !flag || text.Contains("container=restore", StringComparison.Ordinal);
		StringBuilder parts = new StringBuilder();
		if (containerWasOn && !IsServiceRunning("NvContainerLocalSystem"))
		{
            if (!IsCurrentPreference(stillCurrent)) return "state=stale";
			StringBuilder stringBuilder = parts.Append("container:");
			StringBuilder stringBuilder2 = stringBuilder;
			stringBuilder2.Append(await ScAsync("start", "NvContainerLocalSystem", token).ConfigureAwait(continueOnCapturedContext: false)).Append(' ');
		}
		if (displayWasOn && !IsServiceRunning("NVDisplay.ContainerLocalSystem"))
		{
            if (!IsCurrentPreference(stillCurrent)) return "state=stale";
			StringBuilder stringBuilder3 = parts.Append("display:");
			StringBuilder stringBuilder2 = stringBuilder3;
			stringBuilder2.Append(await ScAsync("start", "NVDisplay.ContainerLocalSystem", token).ConfigureAwait(continueOnCapturedContext: false)).Append(' ');
		}
		for (int i = 0; i <= 40; i++)
		{
			if ((!displayWasOn || IsServiceRunning("NVDisplay.ContainerLocalSystem")) && (!containerWasOn || IsServiceRunning("NvContainerLocalSystem")))
			{
				ClearFlag();
				return parts.Append("state=running").ToString().Trim();
			}
			if (i < 40)
			{
				await Task.Delay(250, token).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		return parts.Append("state=timeout").ToString().Trim();
	}

	private static async Task<string> StopServicesAsync(string reason, Func<bool> blocked, CancellationToken token)
	{
		ServiceControllerStatus? serviceControllerStatus = ServiceState("NVDisplay.ContainerLocalSystem");
		ServiceControllerStatus? serviceControllerStatus2 = ServiceState("NvContainerLocalSystem");
		bool flag;
		switch (serviceControllerStatus)
		{
		case (ServiceControllerStatus)0:
		case ServiceControllerStatus.Stopped:
		case ServiceControllerStatus.Running:
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		bool flag2 = !flag;
		if (!flag2)
		{
			bool flag3;
			switch (serviceControllerStatus2)
			{
			case (ServiceControllerStatus)0:
			case ServiceControllerStatus.Stopped:
			case ServiceControllerStatus.Running:
				flag3 = true;
				break;
			default:
				flag3 = false;
				break;
			}
			flag2 = !flag3;
		}
		if (flag2)
		{
			return "state=unknown";
		}
		bool flag4 = serviceControllerStatus.GetValueOrDefault() == ServiceControllerStatus.Running;
		bool stopContainer = serviceControllerStatus2.GetValueOrDefault() == ServiceControllerStatus.Running;
		if (!flag4 && !stopContainer)
		{
			return "state=unchanged";
		}
		if (blocked() || ObserveStablePresence() != "absent")
		{
			return "state=unchanged";
		}
		if (!WriteFlag(reason, flag4, stopContainer))
		{
			return "state=not-recorded";
		}
		StringBuilder parts = new StringBuilder();
        if (blocked() || ObserveStablePresence() != "absent") return "state=deferred";
        bool stopIssued = false;
		if (flag4)
		{
			stopIssued = true;
			StringBuilder stringBuilder = parts.Append("display:");
			StringBuilder stringBuilder2 = stringBuilder;
			stringBuilder2.Append(await ScAsync("stop", "NVDisplay.ContainerLocalSystem", token).ConfigureAwait(continueOnCapturedContext: false)).Append(' ');
		}
		if (blocked() || ObserveStablePresence() != "absent")
		{
			return stopIssued ? "state=interrupted " + await StartServicesAsync(token).ConfigureAwait(continueOnCapturedContext: false) : "state=deferred";
		}
		if (stopContainer)
		{
			stopIssued = true;
			StringBuilder stringBuilder3 = parts.Append("container:");
			StringBuilder stringBuilder2 = stringBuilder3;
			stringBuilder2.Append(await ScAsync("stop", "NvContainerLocalSystem", token).ConfigureAwait(continueOnCapturedContext: false)).Append(' ');
		}
		for (int i = 0; i <= 40; i++)
		{
			if (blocked() || ObserveStablePresence() != "absent")
			{
				return "state=interrupted " + await StartServicesAsync(token).ConfigureAwait(continueOnCapturedContext: false);
			}
			if (Stopped("NVDisplay.ContainerLocalSystem") && Stopped("NvContainerLocalSystem"))
			{
				return parts.Append("state=stopped").ToString().Trim();
			}
			if (i < 40)
			{
				await Task.Delay(250, token).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		return parts.Append("state=timeout").ToString().Trim();
	}

	private static async Task<string> ScAsync(string verb, string service, CancellationToken token)
	{
		_ = 2;
		try
		{
			ProcessStartInfo startInfo = new ProcessStartInfo("sc.exe", verb + " \"" + service + "\"")
			{
				CreateNoWindow = true,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			using Process? process = Process.Start(startInfo);
			if (process == null) throw new InvalidOperationException("Process start failed.");
			Task<string> output = process.StandardOutput.ReadToEndAsync(token);
			Task<string> error = process.StandardError.ReadToEndAsync(token);
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
			timeout.CancelAfter(TimeSpan.FromSeconds(15.0));
			try
			{
				await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				try
				{
					process.Kill(entireProcessTree: true);
				}
				catch
				{
				}
				return "timeout";
			}
			string text = (await output.ConfigureAwait(continueOnCapturedContext: false) + await error.ConfigureAwait(continueOnCapturedContext: false)).Trim();
			return string.IsNullOrEmpty(text) ? $"exit={process.ExitCode}" : FirstLine(text);
		}
		catch (Exception ex2)
		{
			return "error:" + ex2.GetType().Name;
		}
	}

	private static string FirstLine(string text)
	{
		int num = text.IndexOfAny(new char[2] { '\r', '\n' });
		if (num <= 0)
		{
			return text;
		}
		return text.Substring(0, num);
	}

	private static ServiceControllerStatus? ServiceState(string name)
	{
		try
		{
			using ServiceController serviceController = new ServiceController(name);
			return serviceController.Status;
		}
		catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception ex2 && ex2.NativeErrorCode == 1060)
		{
			return (ServiceControllerStatus)0;
		}
		catch
		{
			return null;
		}
	}

	private static bool IsServiceRunning(string name)
	{
		return ServiceState(name).GetValueOrDefault() == ServiceControllerStatus.Running;
	}

	private static bool Stopped(string name)
	{
		ServiceControllerStatus? serviceControllerStatus = ServiceState(name);
		if (serviceControllerStatus.HasValue && (uint)serviceControllerStatus.GetValueOrDefault() <= 1u)
		{
			return true;
		}
		return false;
	}

	private static bool WriteFlag(string reason, bool display, bool container)
	{
		string text = FlagPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FlagPath) ?? throw new IOException("Missing path component."));
			string text2 = (File.Exists(FlagPath) ? File.ReadAllText(FlagPath) : string.Empty);
			bool flag = text2.Length > 0 && !text2.Contains("plan=v2", StringComparison.Ordinal);
			display |= flag || text2.Contains("display=restore", StringComparison.Ordinal);
			container |= flag || text2.Contains("container=restore", StringComparison.Ordinal);
			string text3 = $"plan=v2{Environment.NewLine}pausedAt={DateTimeOffset.UtcNow:O}{Environment.NewLine}reason={reason}{Environment.NewLine}" + (display ? ("display=restore" + Environment.NewLine) : "") + (container ? ("container=restore" + Environment.NewLine) : "");
			File.WriteAllText(text, text3);
			File.Move(text, FlagPath, overwrite: true);
			return string.Equals(File.ReadAllText(FlagPath), text3, StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
		finally
		{
			try
			{
				File.Delete(text);
			}
			catch
			{
			}
		}
	}

	private static void ClearFlag()
	{
		try
		{
			if (File.Exists(FlagPath))
			{
				File.Delete(FlagPath);
			}
		}
		catch
		{
		}
	}

	private static (string State, string DeviceId, string Debug) FindNvidiaDisplayDevice()
	{
		StringBuilder stringBuilder = new StringBuilder();
		Guid classGuid = DevClassDisplay;
		nint num = SetupDiGetClassDevs(ref classGuid, IntPtr.Zero, IntPtr.Zero, 2u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return (State: "unknown", DeviceId: string.Empty, Debug: "device enumeration did not start");
		}
		try
		{
			string? text = null;
			string? text2 = null;
			bool flag = false;
			SP_DEVINFO_DATA sP_DEVINFO_DATA = default(SP_DEVINFO_DATA);
			sP_DEVINFO_DATA.cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>();
			SP_DEVINFO_DATA deviceInfoData = sP_DEVINFO_DATA;
			int num2 = 0;
			for (uint num3 = 0u; SetupDiEnumDeviceInfo(num, num3, ref deviceInfoData); num3++)
			{
				num2++;
				string text3 = ReadMultiStringProperty(num, ref deviceInfoData, 1u);
				string text4 = text3.Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
				if (stringBuilder.Length < 400)
				{
					stringBuilder.Append('[').Append(num2).Append("] ")
						.Append(text4)
						.Append(' ');
				}
				if (text4.Length == 0)
				{
					flag = true;
				}
				else
				{
					if (!text3.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					if (CM_Get_DevNode_Status(out var status, out var problemNumber, deviceInfoData.DevInst, 0u) != 0)
					{
						flag = true;
						stringBuilder.Append("status unavailable ");
						continue;
					}
					if (problemNumber != 0)
					{
						text2 = text4;
						stringBuilder.Append("device problem=").Append(problemNumber).Append(' ');
						continue;
					}
					if ((status & 8u) != 0 && (status & 2u) != 0)
					{
						return (State: "ready", DeviceId: text4, Debug: stringBuilder.Append("ready").ToString());
					}
					text = text4;
					stringBuilder.Append("not started ");
				}
			}
			int lastWin32Error = Marshal.GetLastWin32Error();
			stringBuilder.Append("count=").Append(num2).Append(" err=")
				.Append(lastWin32Error);
			if (text2 != null)
			{
				return (State: "problem", DeviceId: text2, Debug: stringBuilder.ToString());
			}
			if (text != null)
			{
				return (State: "initializing", DeviceId: text, Debug: stringBuilder.ToString());
			}
			if (flag || lastWin32Error != 259 || num2 == 0)
			{
				return (State: "unknown", DeviceId: string.Empty, Debug: stringBuilder.ToString());
			}
			return (State: "absent", DeviceId: string.Empty, Debug: stringBuilder.ToString());
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
	}

    internal sealed record FanOtherDisplayTarget(uint DevInst,uint Vendor,uint? RemovalPolicy,uint? Bus,uint? Address,bool Ready);
    // All non-NVIDIA PCI display devices must be classified, not merely omitted
    // from an NVML enumeration. Use read-only PnP identity, never labels or VRAM size.
    internal static (bool Complete,List<FanOtherDisplayTarget> Targets) ReadOtherFanDisplayTargets()
    {
        var result=new List<FanOtherDisplayTarget>();
        Guid cls=DevClassDisplay;
        nint set=SetupDiGetClassDevs(ref cls,IntPtr.Zero,IntPtr.Zero,DIGCF_PRESENT);
        if(set==IntPtr.Zero || set==new IntPtr(-1)) return (false,result);
        try
        {
            var info=new SP_DEVINFO_DATA{cbSize=(uint)Marshal.SizeOf<SP_DEVINFO_DATA>()};
            bool complete=true;
            for(uint i=0;SetupDiEnumDeviceInfo(set,i,ref info);i++)
            {
                string ids=ReadMultiStringProperty(set,ref info,SPDRP_HARDWAREID);
                if(string.IsNullOrWhiteSpace(ids)){complete=false;continue;}
                var pciId=ids.Split('\0',StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault(x=>x.StartsWith("PCI\\VEN_",StringComparison.OrdinalIgnoreCase));
                if(pciId==null) continue; // non-PCI/software display devices are not board GPUs
                if(pciId.Length<12 || !uint.TryParse(pciId.AsSpan(8,4),System.Globalization.NumberStyles.HexNumber,null,out uint vendor)){complete=false;continue;}
                if(vendor==0x10de) continue;
                uint status,problem;
                bool ready=CM_Get_DevNode_Status(out status,out problem,info.DevInst,0)==0 && problem==0 && (status&10)==10;
                result.Add(new FanOtherDisplayTarget(info.DevInst,vendor,ReadDword(set,ref info,31),ReadDword(set,ref info,21),ReadDword(set,ref info,28),ready));
            }
            return (complete && Marshal.GetLastWin32Error()==259,result);
        }
        finally{SetupDiDestroyDeviceInfoList(set);}
    }

	internal static (bool Complete, IReadOnlyList<NvidiaDisplayTarget> Targets) ReadNvidiaDisplayTargets()
	{
		List<NvidiaDisplayTarget> list = new List<NvidiaDisplayTarget>();
		Guid classGuid = DevClassDisplay;
		nint num = SetupDiGetClassDevs(ref classGuid, IntPtr.Zero, IntPtr.Zero, 2u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return (Complete: false, Targets: list);
		}
		try
		{
			bool flag = true;
			SP_DEVINFO_DATA sP_DEVINFO_DATA = default(SP_DEVINFO_DATA);
			sP_DEVINFO_DATA.cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>();
			SP_DEVINFO_DATA deviceInfoData = sP_DEVINFO_DATA;
			for (uint num2 = 0u; SetupDiEnumDeviceInfo(num, num2, ref deviceInfoData); num2++)
			{
				string text = ReadMultiStringProperty(num, ref deviceInfoData, 1u);
				if (string.IsNullOrEmpty(text))
				{
					flag = false;
				}
				else if (text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Any((string id) => id.StartsWith("PCI\\VEN_10DE&", StringComparison.OrdinalIgnoreCase)))
				{
					uint status;
					uint problemNumber;
					uint num3 = CM_Get_DevNode_Status(out status, out problemNumber, deviceInfoData.DevInst, 0u);
					list.Add(new NvidiaDisplayTarget(deviceInfoData.DevInst, ReadDword(num, ref deviceInfoData, 31u), ReadDword(num, ref deviceInfoData, 21u), ReadDword(num, ref deviceInfoData, 28u), num3 == 0 && problemNumber == 0 && (status & 8u) != 0 && (status & 2) != 0, num3 == 0 && problemNumber != 0));
				}
			}
			return (Complete: flag && Marshal.GetLastWin32Error() == 259, Targets: list);
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
	}

	private static uint? ReadDword(nint set, ref SP_DEVINFO_DATA info, uint prop)
	{
		byte[] array = new byte[4];
		if (!SetupDiGetDeviceRegistryProperty(set, ref info, prop, out var propertyRegDataType, array, 4u, out var requiredSize) || propertyRegDataType != 4 || requiredSize != 4)
		{
			return null;
		}
		return BitConverter.ToUInt32(array);
	}

	private static string ReadMultiStringProperty(nint set, ref SP_DEVINFO_DATA info, uint property)
	{
		byte[] array = new byte[4096];
		if (!SetupDiGetDeviceRegistryProperty(set, ref info, property, out var _, array, (uint)array.Length, out var requiredSize))
		{
			return string.Empty;
		}
		int count = ((requiredSize != 0) ? ((int)Math.Min(requiredSize, (uint)array.Length)) : array.Length);
		return Encoding.Unicode.GetString(array, 0, count).TrimEnd('\0').Trim();
	}

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint SetupDiGetClassDevs(ref Guid classGuid, nint enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInfo(nint deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceRegistryProperty(nint deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property, out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

	[DllImport("cfgmgr32.dll", SetLastError = true)]
	private static extern uint CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, uint flags);
}
