using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public static class EmbeddedSelfTest
{
	public static int Run(IReadOnlyList<string> args, int flagIndex)
	{
		string outPath = ((flagIndex + 1 < args.Count && !args[flagIndex + 1].StartsWith("--", StringComparison.Ordinal)) ? args[flagIndex + 1] : Path.Combine(Path.GetTempPath(), "max3-selftest.jsonl"));
		List<string> lines = new List<string>();
		int exitCode = 0;
		PawnIoHardwareDaemon? pawnIoHardwareDaemon = null;
		try
		{
			if (!Win32Interop.IsCurrentProcessElevated())
			{
				Record("fatal", new
				{
					error = "需要管理员权限运行自检"
				});
				exitCode = 2;
				return Write(lines, outPath, exitCode);
			}
			pawnIoHardwareDaemon = PawnIoHardwareDaemon.StartEmbedded();
			Record("boot", new
			{
				daemonReady = (pawnIoHardwareDaemon != null)
			});
			if (pawnIoHardwareDaemon == null) throw new InvalidOperationException("Hardware daemon unavailable.");
			object Check(string stage, object reply)
			{
				Record(stage, reply);
				string serialized = reply is string s ? s : JsonSerializer.Serialize(reply);
				if (string.IsNullOrWhiteSpace(serialized) || serialized.Contains("\"ok\":false", StringComparison.OrdinalIgnoreCase))
				{
					exitCode = 3;
				}
				return reply;
			}
			Check("probe", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"probe_hardware\"}"));
			Check("status_initial", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"status\"}"));
			Check("fan_manual_25", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"set_fan\",\"mode\":\"manual\",\"percent\":25}"));
			Thread.Sleep(3000);
			Check("status_after_25", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"status\"}"));
			Check("fan_manual_75", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"set_fan\",\"mode\":\"manual\",\"percent\":75}"));
			Thread.Sleep(3000);
			Check("status_after_75", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"status\"}"));
			Check("tdp_40", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"set_tdp\",\"watts\":40}"));
			Thread.Sleep(2000);
			Check("status_after_tdp", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"status\"}"));
			Check("fan_auto", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"set_fan\",\"mode\":\"auto\"}"));
			Thread.Sleep(2000);
			Check("status_final", pawnIoHardwareDaemon.HandleCommand("{\"op\":\"status\"}"));
		}
		catch (Exception ex)
		{
			Record("exception", new
			{
				type = ex.GetType().FullName,
				message = ex.Message,
				stack = ex.ToString()
			});
			exitCode = 1;
		}
		finally
		{
			try
			{
				pawnIoHardwareDaemon?.StopEmbedded();
				Record("shutdown", new
				{
					stopped = true
				});
			}
			catch (Exception ex2)
			{
				Record("shutdown_error", new
				{
					message = ex2.Message
				});
			}
		}
		return Write(lines, outPath, exitCode);
		void Record(string stage, object payload)
		{
			string text = JsonSerializer.Serialize(new
			{
				stage = stage,
				utc = DateTime.UtcNow.ToString("O"),
				payload = payload
			});
			lines.Add(text);
			Console.WriteLine(text);
		}
	}

	private static int Write(List<string> lines, string outPath, int exitCode)
	{
		try
		{
			string? directoryName = Path.GetDirectoryName(outPath);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			File.WriteAllText(outPath, string.Join(Environment.NewLine, lines) + Environment.NewLine, Encoding.UTF8);
			Console.WriteLine("selftest_out=" + outPath);
		}
		catch (Exception ex)
		{
			Console.WriteLine("selftest_write_failed=" + ex.Message);
			if (exitCode == 0)
			{
				exitCode = 4;
			}
		}
		return exitCode;
	}

	public static int RunFusionLogicTests()
	{
		List<string> failures = new List<string>();
		int total = 0;
		string[] array = new string[9] { "LosslessScaling", "PresentMon-x64", "NVIDIA Overlay", "MaxTool-0.53-Setup-1219-1444.tmp", "Client-Win64-Shipping", "Wuthering Waves", "AzurPromilia", "obs64", "Launcher_Main" };
		foreach (string text in array)
		{
			Assert(GameProcessProtection.Matches(text, null), "protect " + text);
		}
		Assert(GameProcessProtection.Matches("helper", "D:\\SteamLibrary\\steamapps\\common\\abc\\helper.exe"), "game folder");
		Assert(!GameProcessProtection.Matches("msedge", "C:\\apps\\edge\\msedge.exe"), "ordinary background remains eligible");
		Assert(NvidiaDriverControl.MayStop(auto: true, guardPassed: true, "absent", 3, game: false, changed: false), "stable absent after startup guard");
		Assert(!NvidiaDriverControl.PastGuard(59999L, 50000L), "boot guard");
		Assert(!NvidiaDriverControl.PastGuard(100000L, 59999L), "app guard");
		Assert(NvidiaDriverControl.PastGuard(60000L, 60000L), "cold absent allowed");
		Assert(BootMemoryClean.DelayMs(1000L) == 59000 && BootMemoryClean.DelayMs(59999L) == 1, "boot clean waits for system uptime");
		Assert(BootMemoryClean.DelayMs(60000L) == 0 && BootMemoryClean.DelayMs(180001L) < 0, "boot clean startup window");
		List<bool> memoryCalls = new List<bool>();
		MemoryCleanTaskCoordinator memoryCleanTaskCoordinator = new MemoryCleanTaskCoordinator(() => true, () => 0L, delegate(bool auto)
		{
			memoryCalls.Add(auto);
			return new MemoryCleanerService.CleanReport
			{
				Elevated = true,
				Ok = true,
				Steps = (auto ? new MemoryCleanerService.StepKind[1] { MemoryCleanerService.StepKind.StandbyLists } : new MemoryCleanerService.StepKind[2]
				{
					MemoryCleanerService.StepKind.CombinePages,
					MemoryCleanerService.StepKind.StandbyLists
				}).Select((MemoryCleanerService.StepKind step) => new MemoryCleanerService.StepResult
				{
					Step = step,
					State = MemoryCleanerService.StepState.Succeeded
				}).ToList()
			};
		});
		MemoryCleanTaskCoordinator.Result? result = memoryCleanTaskCoordinator.RequestStartupOnceAsync(enabledOnStart: true, () => true, (CancellationToken _) => Task.CompletedTask, CancellationToken.None).GetAwaiter().GetResult();
		Assert((object?)result != null && result.Ok && memoryCalls.SequenceEqual(new bool[1] { true }), "automatic path only standby");
		memoryCleanTaskCoordinator.RequestStartupOnceAsync(enabledOnStart: true, () => true, (CancellationToken _) => Task.CompletedTask, CancellationToken.None).GetAwaiter().GetResult();
		Assert(memoryCalls.Count == 1, "no duplicate schedule");
		Assert(memoryCleanTaskCoordinator.RequestAsync().GetAwaiter().GetResult()
			.Ok && memoryCalls.SequenceEqual(new bool[2] { true, false }), "manual path independent");
		string text2 = Path.Combine(Path.GetTempPath(), "mt-boot-test-" + Guid.NewGuid().ToString("N"));
		try
		{
			Guid guid = BootMemoryClean.CurrentBoot();
			Assert(guid != Guid.Empty && guid == BootMemoryClean.CurrentBoot(), "stable Windows boot identifier");
			Assert(!BootMemoryClean.Claim(text2, Guid.Empty), "unknown boot skipped");
			Assert(BootMemoryClean.Claim(text2, guid) && !BootMemoryClean.Claim(text2, guid), "restart cannot repeat boot clean");
			Assert(BootMemoryClean.Claim(text2, Guid.NewGuid()), "new boot eligible");
		}
		finally
		{
			if (Directory.Exists(text2))
			{
				File.Delete(Path.Combine(text2, "memory-clean.boot"));
				Directory.Delete(text2);
			}
		}
		Assert(!NvidiaDriverControl.MayStop(auto: true, guardPassed: false, "absent", 3, game: false, changed: false), "guard active");
		Assert(NvidiaDriverControl.IdleSeconds(4) == 60 && NvidiaDriverControl.IdleSeconds(5) == 180, "quiet dock cadence");
		Assert(!NvidiaDriverControl.MayStop(auto: true, guardPassed: true, "absent", 2, game: false, changed: false), "transient absence");
		Assert(!NvidiaDriverControl.MayStop(auto: true, guardPassed: true, "absent", 3, game: true, changed: false), "running game");
		Assert(!NvidiaDriverControl.MayStop(auto: true, guardPassed: true, "absent", 3, game: false, changed: true), "PnP generation changed");
		array = new string[4] { "unknown", "ready", "problem", "initializing" };
		foreach (string text3 in array)
		{
			Assert(!NvidiaDriverControl.MayStop(auto: true, guardPassed: true, text3, 3, game: false, changed: false), "never pause on " + text3);
		}
		Assert(NvidiaDriverControl.RetryDelay(1) == 5000 && NvidiaDriverControl.RetryDelay(8) == 30000, "sensor backoff");
		Assert(!NvidiaDriverControl.CanSample(100L, 50L, settling: true) && !NvidiaDriverControl.CanSample(100L, 150L, settling: false), "probe suppression");
		DeviceCapabilityProfile deviceCapabilityProfile = DeviceProfileDetector.Detect("GPD", "G1638-01", "G1638-01", "AMD Radeon 8060S", gpdV2Connected: true, ecReady: true);
		Assert(!deviceCapabilityProfile.IsGpdWin5 && deviceCapabilityProfile.SupportsGpdBackKeys && deviceCapabilityProfile.SupportsEcFan, "GPD protocol independent from Win5 identity");
		string? text4 = SystemIncidentReport.Describe("Microsoft-Windows-Kernel-Power", 41, "<Event><EventData><Data Name='BugcheckCode'>278</Data><Data Name='User'>SECRET</Data></EventData></Event>");
		Assert(text4 != null && text4.Contains("0x00000116") && !text4.Contains("SECRET"), "event code only");
		Assert(SystemIncidentReport.Describe("Windows Error Reporting", 1001, "<Event><EventData><Data Name='BugcheckCode'>278</Data><Data Name='User'>SECRET</Data></EventData></Event>") == null, "reject unrelated report");
		Assert(SystemIncidentReport.Describe("Microsoft-Windows-Kernel-PnP", 410, "<Event><EventData><Data Name='BugcheckCode'>278</Data><Data Name='User'>SECRET</Data></EventData></Event>") == null, "exclude unrelated peripheral");
		NetworkSpeedSampler networkSpeedSampler = new NetworkSpeedSampler();
		networkSpeedSampler.Calculate(new Dictionary<string, (long, long)> { ["a"] = (100L, 100L) }, 1000L);
		(double, double) tuple = networkSpeedSampler.Calculate(new Dictionary<string, (long, long)>
		{
			["a"] = (110L, 120L),
			["b"] = (8000000L, 9000000L)
		}, 2000L);
		Assert(tuple.Item1 == 10.0 && tuple.Item2 == 20.0, "Network addition excludes history");
		tuple = networkSpeedSampler.Calculate(new Dictionary<string, (long, long)> { ["a"] = (120L, 140L) }, 3000L);
		Assert(tuple.Item1 == 10.0 && tuple.Item2 == 20.0, "Network removal keeps remaining traffic");
		tuple = networkSpeedSampler.Calculate(new Dictionary<string, (long, long)> { ["a"] = (1L, 1L) }, 4000L);
		Assert(tuple.Item1 == 0.0 && tuple.Item2 == 0.0, "Network counter reset");
		string mutexName = "MaxToolTest-" + Guid.NewGuid().ToString("N");
		int calls = 0;
		try
		{
			PawnIoHardwareDaemon.WithNamedMutex(mutexName, delegate
			{
				calls++;
				throw new InvalidOperationException();
			});
		}
		catch (InvalidOperationException)
		{
		}
		Assert(calls == 1, "Hardware operation never replayed on error");
		using (Mutex mutex = new Mutex(initiallyOwned: true, mutexName))
		{
			try
			{
				bool result2 = Task.Run(delegate
				{
					try
					{
						PawnIoHardwareDaemon.WithNamedMutex(mutexName, delegate
						{
							calls++;
						});
						return false;
					}
					catch (TimeoutException)
					{
						return true;
					}
				}).GetAwaiter().GetResult();
				Assert(result2 && calls == 1, "Busy hardware bus refuses unprotected operation");
			}
			finally
			{
				mutex.ReleaseMutex();
			}
		}
		AmdSmuMailboxProfile amdSmuMailboxProfile = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.StrixHalo);
		AmdSmuMailboxProfile amdSmuMailboxProfile2 = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Phoenix);
		AmdSmuMailboxProfile amdSmuMailboxProfile3 = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Raphael);
		AmdSmuMailboxProfile amdSmuMailboxProfile4 = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Unknown);
		Assert(amdSmuMailboxProfile.Mp1CmdReg == 61933864 && amdSmuMailboxProfile.CmdPsmuGfxClock == 0 && !amdSmuMailboxProfile.SupportsGfxClockLock, "SMU StrixHalo profile (395 no PSMU 0x89 lock)");
		Assert(amdSmuMailboxProfile2.Family == AmdSmuFamily.Mobile && amdSmuMailboxProfile2.Mp1RspReg == 61932920 && amdSmuMailboxProfile2.SupportsGfxClockLock, "SMU Mobile(Phoenix) profile");
		Assert(amdSmuMailboxProfile3.Family == AmdSmuFamily.Raphael && amdSmuMailboxProfile3.CmdStapmLimit == 79 && !amdSmuMailboxProfile3.SupportsGfxClockLock, "SMU Raphael profile");
		Assert(amdSmuMailboxProfile4.Family == AmdSmuFamily.Unknown && amdSmuMailboxProfile4.CodeName == AmdCpuCodeName.Unknown && amdSmuMailboxProfile4.Mp1CmdReg == 0 && amdSmuMailboxProfile4.CmdStapmLimit == 0 && !amdSmuMailboxProfile4.SupportsGfxClockLock, "SMU Unknown safe fallback (read-only)");
		IgpuClockChipSpec igpuClockChipSpec = IgpuClockCatalog.Match("AMD Radeon 8060S Graphics");
		IgpuClockChipSpec igpuClockChipSpec2 = IgpuClockCatalog.Match("Intel Arc 140V GPU");
		int num27 = IgpuClockCatalog.RecommendClockForTdp(igpuClockChipSpec, 25);
		int num28 = IgpuClockCatalog.RecommendClockForTdp(igpuClockChipSpec, 60);
		Assert(igpuClockChipSpec.ChipId == "radeon-8060s" && num27 == 1500 && num28 == 2500, "iGPU 8060S TDP->Clock curve");
		Assert(igpuClockChipSpec2.ChipId == "intel-arc-140v" && igpuClockChipSpec2.Vendor == "Intel", "iGPU Intel Arc 140V match");
		IgpuDynamicFloatController igpuDynamicFloatController = new IgpuDynamicFloatController();
		DateTime utcNow = DateTime.UtcNow;
		(bool ShouldApply, int TargetMhz) tuple2 = igpuDynamicFloatController.Evaluate(utcNow, 90.0, 1000, 2400, 1600);
		bool item = tuple2.ShouldApply;
		int item2 = tuple2.TargetMhz;
		(bool ShouldApply, int TargetMhz) tuple3 = igpuDynamicFloatController.Evaluate(utcNow.AddSeconds(2.0), 92.0, 1000, 2400, item2);
		bool item3 = tuple3.ShouldApply;
		int item4 = tuple3.TargetMhz;
		(bool, int) tuple4 = igpuDynamicFloatController.Evaluate(utcNow.AddSeconds(4.0), 40.0, 1000, 2400, item4);
		var (flag, _) = tuple4;
		var (flag2, num29) = igpuDynamicFloatController.Evaluate(currentObservedMhz: tuple4.Item2, nowUtc: utcNow.AddSeconds(6.0), gpuUsagePct: 38.0, minMhz: 1000, maxMhz: 2400);
		Assert(item && item2 == 1600 && item3 && item4 == 1700 && !flag && flag2 && num29 == 1600, "iGPU dynamic float hysteresis");
		FanRiseDelayController fanRiseDelayController = new FanRiseDelayController();
		int num30 = fanRiseDelayController.Evaluate(utcNow, 30, 80, 68, 10);
		int num31 = fanRiseDelayController.Evaluate(utcNow.AddSeconds(5.0), 30, 80, 68, 10);
		int num32 = fanRiseDelayController.Evaluate(utcNow.AddSeconds(10.0), 30, 80, 68, 10);
		Assert(num30 == 30 && num31 == 55 && num32 == 80, "Fan rise delay smooth ramp 30->55->80");
		fanRiseDelayController.Reset();
		int fall0 = fanRiseDelayController.Evaluate(utcNow, 80, 30, 52, 10);
		int fallMid = fanRiseDelayController.Evaluate(utcNow.AddSeconds(7.5), 80, 30, 52, 10);
		int fallEnd = fanRiseDelayController.Evaluate(utcNow.AddSeconds(15.0), 80, 30, 52, 10);
		Assert(fall0 == 80 && fallMid == 55 && fallEnd == 30, "Fan bidirectional smooth ramp-down 80->55->30");
		fanRiseDelayController.Reset();
		int num33 = fanRiseDelayController.Evaluate(utcNow, 30, 98, 100, 15);
		Assert(num33 == 98, "Fan rise delay safety-critical immediate bypass");
		Assert(MemoryCleanerService.IsExcludedNonGameProcess("Antigravity") && MemoryCleanerService.IsExcludedNonGameProcess("QQ") && MemoryCleanerService.IsExcludedNonGameProcess("wallpaper64") && !MemoryCleanerService.IsExcludedNonGameProcess("b1-Win64-Shipping"), "Memory clean non-game fullscreen exclusion");
		AudioHapticsProcessor audioHapticsProcessor = new AudioHapticsProcessor
		{
			SampleRate = 48000,
			IntensityPercent = 100,
			LowMinHz = 20,
			LowMaxHz = 100,
			HighMinHz = 120,
			HighMaxHz = 400
		};
		float[] array2 = new float[8192];
		for (int j = 0; j < array2.Length; j++)
		{
			array2[j] = (float)(0.6 * Math.Sin(Math.PI * 120.0 * (double)j / 48000.0));
		}
		AudioHapticsMotorOutput output;
		bool flag3 = audioHapticsProcessor.ProcessMonoSamples(array2, out output);
		Assert(flag3 && output.LeftMotor > 15000 && output.LeftMotor > output.RightMotor * 2, "Audio haptics 60Hz -> strong left motor");
		audioHapticsProcessor.Reset();
		float[] array3 = new float[8192];
		for (int k = 0; k < array3.Length; k++)
		{
			array3[k] = (float)(0.6 * Math.Sin(Math.PI * 480.0 * (double)k / 48000.0));
		}
		AudioHapticsMotorOutput output2;
		bool flag4 = audioHapticsProcessor.ProcessMonoSamples(array3, out output2);
		Assert(flag4 && output2.RightMotor > 15000 && output2.RightMotor > output2.LeftMotor * 2, "Audio haptics 240Hz -> strong right motor");
		AudioHapticsMotorOutput audioHapticsMotorOutput = output2;
		for (int l = 0; l < 30; l++)
		{
			audioHapticsMotorOutput = audioHapticsProcessor.DecayTowardZero();
		}
		Assert(audioHapticsMotorOutput.LeftMotor == 0 && audioHapticsMotorOutput.RightMotor == 0, "Audio haptics silence decay to zero");
		OneEuroFilter oneEuroFilter = new OneEuroFilter(0.5, 0.05);
		oneEuroFilter.Filter(0.0, 0.01);
		double num34 = 0.0;
		for (int m = 0; m < 40; m++)
		{
			double value = oneEuroFilter.Filter((m % 2 == 0) ? 1.0 : (-1.0), 0.01);
			if (m > 10)
			{
				num34 = Math.Max(num34, Math.Abs(value));
			}
		}
		Assert(num34 < 0.25, "One-Euro suppresses small high-freq jitter");
		double num35 = 0.0;
		for (int n = 0; n < 15; n++)
		{
			num35 = oneEuroFilter.Filter(50.0, 0.01);
		}
		Assert(num35 > 40.0, "One-Euro tracks fast flick with low lag");
		GyroSettings settings = new GyroSettings
		{
			Mode = "mouse",
			SensitivityX = 2.0,
			SensitivityY = 2.0,
			Smoothing = 0.0,
			DeadzoneDegPerSec = 0.0,
			SwapXY = false,
			UseOneEuroFilter = false,
			GainButton = "rb",
			GainMultiplier = 2.0
		};
		GyroSignalProcessor gyroSignalProcessor = new GyroSignalProcessor();
		GyroSignalProcessor gyroSignalProcessor2 = new GyroSignalProcessor();
		GyroMouseOutput gyroMouseOutput = gyroSignalProcessor.ProcessSample(0.0, -10.0, 0.0, 0.01, settings, mouseOutputActive: true);
		GyroMouseOutput gyroMouseOutput2 = gyroSignalProcessor2.ProcessSample(0.0, -10.0, 0.0, 0.01, settings, mouseOutputActive: true, 2.0);
		Assert(gyroMouseOutput.Dx > 0 && gyroMouseOutput2.Dx >= gyroMouseOutput.Dx * 2 - 1, "Gyro gain button scales mouse delta");
		HandheldDeviceSpec? handheldDeviceSpec = HandheldBrandCatalog.Match("ASUSTeK COMPUTER INC.", "ROG Ally RC71L", "RC71L");
		HandheldDeviceSpec? handheldDeviceSpec2 = HandheldBrandCatalog.Match("LENOVO", "83E1", "LNVNB161216");
		HandheldDeviceSpec? handheldDeviceSpec3 = HandheldBrandCatalog.Match("AYANEO", "AYANEO 2S", "AYANEO 2S");
		HandheldDeviceSpec? handheldDeviceSpec4 = HandheldBrandCatalog.Match("Micro-Star International", "Claw A1M", "MS-1T41");
		Assert((object?)handheldDeviceSpec != null && handheldDeviceSpec.FanBackend == HandheldFanBackendKind.AsusAtkAcpi && handheldDeviceSpec.HasVerifiedFanWrite, "Handheld ROG Ally ATKACPI");
		Assert((object?)handheldDeviceSpec2 != null && handheldDeviceSpec2.FanBackend == HandheldFanBackendKind.LenovoLegionWmi && handheldDeviceSpec2.HasVerifiedFanWrite, "Handheld Legion Go WMI");
		Assert((object?)handheldDeviceSpec3 != null && handheldDeviceSpec3.FanBackend == HandheldFanBackendKind.GenericPawnIoSuperIo && handheldDeviceSpec3.LpcIoSlot == 1, "Handheld AYANEO PawnIO SuperIO");
		Assert((object?)handheldDeviceSpec4 != null && !handheldDeviceSpec4.HasVerifiedFanWrite && handheldDeviceSpec4.FanBackend == HandheldFanBackendKind.None, "Handheld MSI Claw safe BIOS-auto boundary");
		RtssOsdMetrics rtssOsdMetrics = new RtssOsdMetrics(60, 16.6, 25, 25, 80, 1800, 62, 40, 3500, 65, 4096, 16384, 12.0, 2800, HasBattery: true, 80, 32.0, "battery", 32.0, -32.0, 90, "top-center", 0.86, "F8FAFC", 1.0, 0, 0.0, 0.0, 0.0, "fps,ls_fps");
		RtssOsdMetrics m2 = rtssOsdMetrics with
		{
			CustomItemIds = "clock,fps,frame_ms,apu_pwr,cpu_usage,cpu_temp,cpu_clk,cpu_boost,gpu_usage,gpu_temp,gpu_clk,gpu_mem_clk,vram,ram_used,ram_pct,fan_rpm,bat_pct,sys_pwr,net_down,net_up,refresh_hz",
			RefreshRateHz = 165
		};
		string text5 = RtssOsdFormatter.BuildPayload(5, m2).Text;
		Assert(!text5.Contains('\n') && text5.Contains("165") && text5.Contains("<S="), "RTSS horizontal retains last item on one line");
		Assert(RtssOsdFormatter.BuildPayload(3, m2).Text.Contains('\n') && RtssOsdFormatter.BuildPayload(4, m2).Text.Contains('\n'), "RTSS grid and vertical remain multirow");
		int[] array4 = new int[11]
		{
			100, 125, 150, 175, 200, 225, 250, 275, 300, 350,
			400
		};
		for (int num36 = 0; num36 < array4.Length; num36++)
		{
			int num37 = array4[num36];
			bool flag5 = true;
			int[] array5 = new int[5] { 720, 1280, 1920, 2560, 3840 };
			foreach (int num38 in array5)
			{
				double[] array6 = new double[5] { 0.8, 1.0, 1.25, 1.5, 1.8 };
				foreach (double num40 in array6)
				{
					double num41 = (double)num38 * 100.0 / (double)num37;
					double num42 = 2500.0 * num40;
					double num43 = 460.0 * num40;
					double num44 = OverlayHudWindow.FitFactor(num42, num43, num41, num41 * 0.5625);
					flag5 &= num44 > 0.0 && num44 <= 1.0 && Math.Ceiling(num42 * num44) <= num41 && Math.Ceiling(num43 * num44) <= num41 * 0.5625;
				}
			}
			Assert(flag5, "HUD bounds " + num37 + "%");
		}
		HandheldDeviceSpec? rogG14 = HandheldBrandCatalog.Match("ASUS", "ROG Zephyrus G14 GU405AR", "GU405AR");
		Assert((object?)rogG14 != null && rogG14.FanBackend == HandheldFanBackendKind.AsusAtkAcpi && rogG14.HasVerifiedFanWrite, "Handheld ROG Zephyrus G14 GU405AR ATKACPI");
		DeviceCapabilityProfile g14Profile = DeviceProfileDetector.Detect("ASUS", "ROG Zephyrus G14 GU405AR", "GU405AR", "NVIDIA GeForce RTX 5070 Ti Laptop GPU", gpdV2Connected: false, ecReady: true);
		Assert(g14Profile.DisplayModel.Contains("GU405AR", StringComparison.OrdinalIgnoreCase), "ROG G14 GU405AR display model not truncated");
		HardwareFingerprint g14Fp = new HardwareFingerprint("Intel", 6, 204, 2, "Intel64", "Intel 平台", "other", "GU405AR", "", "Intel-RAPL-MSR");
		IReadOnlyList<CapabilityEntry> g14Caps = HardwareCapabilityMatrix.Probe(g14Fp, true, true, true, true, false, true, "NVIDIA", hasVendorFanBackend: true, vendorFanProvider: "asus-atkacpi");
		Assert(g14Caps.Any(c => c.Id == "tdp" && c.Status == CapStatus.Likely && c.Provider == "intel-rapl-msr"), "Intel RAPL capability reported");
		Assert(g14Caps.Any(c => c.Id == "fan" && c.Status == CapStatus.Supported && c.Provider == "asus-atkacpi"), "ASUS ATKACPI fan capability reported");
		Assert(g14Caps.Any(c => c.Id == "gpu-telemetry" && c.Status == CapStatus.Supported && c.Provider == "nvml"), "NVIDIA NVML telemetry capability reported");
		RtssOsdMetrics rtssLow = rtssOsdMetrics with { CurrentFps = 9, ApuPowerWatts = 8, CpuUsagePercent = 5, CpuTempC = 42, CpuClockMhz = 800, GpuUsagePercent = 7, GpuTempC = 40, GfxClockMhz = 600, FanRpm = 900, BatteryPercent = 9 };
		RtssOsdMetrics rtssHigh = rtssOsdMetrics with { CurrentFps = 144, ApuPowerWatts = 115, CpuUsagePercent = 98, CpuTempC = 95, CpuClockMhz = 4850, GpuUsagePercent = 99, GpuTempC = 88, GfxClockMhz = 2400, FanRpm = 4200, BatteryPercent = 100 };
		Assert(RtssOsdFormatter.MeasureMaxVisibleLineChars(RtssOsdFormatter.BuildPayload(1, rtssLow).Text) == RtssOsdFormatter.MeasureMaxVisibleLineChars(RtssOsdFormatter.BuildPayload(1, rtssHigh).Text), "RTSS level 1 fixed width");
		Assert(RtssOsdFormatter.MeasureMaxVisibleLineChars(RtssOsdFormatter.BuildPayload(2, rtssLow).Text) == RtssOsdFormatter.MeasureMaxVisibleLineChars(RtssOsdFormatter.BuildPayload(2, rtssHigh).Text), "RTSS level 2 fixed width");
		RtssOsdPayload rtssOsdPayload = RtssOsdFormatter.BuildPayload(5, rtssOsdMetrics);
		string text6 = Regex.Replace(rtssOsdPayload.Text, "<[^>]+>", "");
		Assert(text6.Replace("\b", "").Trim() == "FPS  60" && !rtssOsdPayload.Text.Contains("<FR>"), "RTSS legacy dual items migrate to one live value");
		RtssOsdPayload rtssOsdPayload2 = RtssOsdFormatter.BuildPayload(5, rtssOsdMetrics with
		{
			CurrentFps = 0
		});
		Assert(Regex.Replace(rtssOsdPayload2.Text, "<[^>]+>", "").Replace("\b", "").Trim() == "FPS  --" && !rtssOsdPayload2.Text.Contains("<FR>"), "RTSS missing output is unknown");
		RtssOsdPayload rtssOsdPayload3 = RtssOsdFormatter.BuildPayload(5, rtssOsdMetrics with
		{
			CustomItemIds = "ls_fps",
			EnglishLabels = true
		});
		Assert(Regex.Replace(rtssOsdPayload3.Text, "<[^>]+>", "").Replace("\b", "").Trim() == "FPS  60" && !rtssOsdPayload3.Text.Contains("<FR>"), "RTSS legacy single item uses unified FPS");
		Assert(NvidiaGpuService.IsPlausiblePowerSample(15.8, true, 115.0, true, 0), "NVML allows idle 15.8W on 115W GPU");
		Assert(!NvidiaGpuService.IsPlausiblePowerSample(190.4, true, 115.0, true, 0), "NVML rejects 190.4W spike on 115W GPU");
		Assert(!NvidiaGpuService.IsPlausiblePowerSample(190.4, true, 175.0, true, 0), "NVML rejects 190.4W idle spike on 175W GPU");
		Assert(NvidiaGpuService.IsPlausiblePowerSample(115.0, true, 115.0, true, 98), "NVML allows full load 115W on 115W GPU");
		Assert(NvidiaGpuService.IsPlausiblePowerSample(575.0, true, 575.0, true, 99), "NVML allows full load 575W on 575W GPU");
		Assert(OverlayHudWindow.CenterNum(8, 3).Length == 3 && OverlayHudWindow.CenterNum(120, 3).Length == 3, "OverlayHudWindow CenterNum fixed width 3");
		Assert(OverlayHudWindow.CenterNum(5, 4, "", "%").Length == 4 && OverlayHudWindow.CenterNum(100, 4, "", "%").Length == 4, "OverlayHudWindow CenterNum fixed width 4");
		Assert(RtssOsdFormatter.ResolveBackgroundRgb("", "single", false) == "0F172A", "RTSS bg default dark preset");
		Assert(RtssOsdFormatter.ResolveBackgroundRgb("", "pro-soft", true) == "F2F6F9", "RTSS bg default pro-soft");
		Assert(RtssOsdFormatter.ResolveBackgroundRgb("#1b102e", "single", true) == "1B102E", "RTSS bg custom hex");
		Assert(RtssOsdFormatter.ResolveRtssLabel("apu_pwr", "PWR", new Dictionary<string, string> { ["apu_pwr"] = "APU" }) == "APU", "RTSS accepts ASCII custom label");
		Assert(RtssOsdFormatter.ResolveRtssLabel("apu_pwr", "PWR", new Dictionary<string, string> { ["apu_pwr"] = "功耗" }) == "PWR", "RTSS falls back to ASCII when custom label has CJK");
		Assert(RtssOsdFormatter.BuildPayload(5, rtssOsdMetrics with { CustomItemIds = "frame_ms", FrameTimeMs = 0.0, CurrentFps = 50 }).Text.Contains("20.0ms"), "RTSS frame_ms falls back to 1000/fps");
		Assert(OverlayHudWindow.ResolveDisplayFrameTimeMs(new SystemControlState { CurrentFps = 40 }) == 25.0, "HUD frame_ms falls back to 1000/fps");
		{
			var spikeRec = new MaxTool.App.Services.RecentSpikeRecorder();
			spikeRec.Observe(95, 97, 92, 91, 93, 25, 65.0, true);
			string spikeTxt = spikeRec.BuildDiagnosticReportText(null);
			Assert(spikeTxt.Contains("CPU高占用") && spikeTxt.Contains("高内存进程"), "RecentSpikeRecorder captures high-load spike report");

			string tok = MaxTool.App.Services.LocalAiApiService.GenerateToken();
			int testPort = 28971;
			using var aiApi = new MaxTool.App.Services.LocalAiApiService(
				(name, args) => System.Threading.Tasks.Task.FromResult(new MaxTool.App.Services.AiApiCallResult(true, new { tool = name })),
				() => "0.65-test",
				_ => { });
			aiApi.Configure(true, "read_only", testPort, tok);
			Assert(aiApi.IsListening, "LocalAiApiService listens on loopback port");
			using var http = new System.Net.Http.HttpClient { Timeout = System.TimeSpan.FromSeconds(5) };
			var r401 = http.GetAsync($"http://127.0.0.1:{testPort}/api/v1/status").GetAwaiter().GetResult();
			Assert((int)r401.StatusCode == 401, "LocalAiApiService rejects missing token with 401");
			using var reqList = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, $"http://127.0.0.1:{testPort}/mcp");
			reqList.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tok);
			reqList.Content = new System.Net.Http.StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", System.Text.Encoding.UTF8, "application/json");
			var rList = http.SendAsync(reqList).GetAwaiter().GetResult();
			string listBody = rList.Content.ReadAsStringAsync().GetAwaiter().GetResult();
			Assert((int)rList.StatusCode == 200 && listBody.Contains("get_status") && listBody.Contains("list_processes") && listBody.Contains("get_recent_spikes") && !listBody.Contains("kill_process"), "MCP tools/list exposes read_only tools only");
			using var reqDeny = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, $"http://127.0.0.1:{testPort}/api/v1/action");
			reqDeny.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tok);
			reqDeny.Content = new System.Net.Http.StringContent("{\"tool\":\"kill_process\",\"args\":{\"pid\":9999}}", System.Text.Encoding.UTF8, "application/json");
			var rDeny = http.SendAsync(reqDeny).GetAwaiter().GetResult();
			Assert((int)rDeny.StatusCode == 403, "LocalAiApiService blocks kill_process under read_only with 403");
		}
		Assert(OverlayHudWindow.CenterNum(15.8, 6, "F1", "W").Length == 6 && OverlayHudWindow.CenterNum(115.0, 6, "F1", "W").Length == 6, "OverlayHudWindow CenterNum fixed width 6");
		Assert(EgpuReadinessTracker.PreserveOriginalStockFingerprint("gpu-a", "FINGERPRINT", "gpu-a", "") == "FINGERPRINT", "eGPU second apply keeps same-card stock fingerprint");
		Assert(EgpuReadinessTracker.PreserveOriginalStockFingerprint("gpu-a", "FINGERPRINT", "gpu-b", "") == "", "eGPU fingerprint is dropped when the bound adapter changes");
		Assert(EgpuReadinessTracker.PreserveOriginalStockFingerprint("gpu-a", "FINGERPRINT", "gpu-a", "NEW") == "NEW", "eGPU fresh stock fingerprint wins");
		List<(int, int)> list = new List<(int, int)>();
		int[] array7 = new int[127];
		for (int num45 = 0; num45 < array7.Length; num45++)
		{
			int num46 = 450 + num45 * 6;
			list.Add((num46, 2000 + num45));
			array7[num45] = ((num46 <= 820 || num46 >= 885) ? 456000 : 0);
		}
		Assert(!EgpuReadinessTracker.ObserveCoreOffset(list, array7, 900).HasValue, "eGPU core offset is unverified when flattened anchors leak past the estimate");
		Assert(EgpuReadinessTracker.ObserveCoreOffset(list, array7, 820).GetValueOrDefault() == 456, "eGPU core offset filters anchors above the requested voltage cap");
		int[] basis = (from num26 in Enumerable.Range(0, 17)
			select 1200 + num26 * 75).ToArray();
		NvidiaTuningProbe gpu = new NvidiaTuningProbe
		{
			FullCurveDeltaRead = true,
            P0OffsetsVerified = true,
			CurveReadable = true,
			Curve = basis.Select((int mhz, int num26) => (620 + num26 * 25, mhz: mhz)).ToList(),
			DeltasKhz = new int[17],
			VerifiedMemoryOffsetKhz = 0
		};
		string stock = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(";", gpu.Curve.Select(((int Mv, int Mhz) p) => FormattableString.Invariant($"{p.Mv}:{p.Mhz}"))))));
		gpu.StockFingerprint = stock;
		int[] verified = basis.Select((int v, int num26) => (num26 != 0) ? ((Math.Min(basis[8], v) + 467 - v) * 1000) : 0).ToArray();
		Assert(DockState() == "factory", "Clean original fingerprint can restore");
        gpu.P0OffsetsVerified = false;
        Assert(DockState() == "waiting-confirmation", "Missing P0 domains cannot authorize factory restore");
        gpu.P0OffsetsVerified = true;
		gpu.StockFingerprint = "";
		gpu.VerifiedMemoryOffsetKhz = 3000000;
		Assert(DockState() == "partial", "Verified memory and stock core can recover");
		SetTable(verified);
		Assert(DockState() == "already-matches", "820 mV table matches; skip writes");
		gpu.VerifiedMemoryOffsetKhz = 0;
		Assert(DockState() == "partial", "Lost memory on known table");
		gpu.VerifiedMemoryOffsetKhz = 3000000;
		SetTable(verified.Select((int v, int num26) => (num26 <= 10) ? v : 0).ToArray());
		Assert(DockState() == "partial", "Known anchors reset by driver");
		SetTable(verified.Select((int v, int num26) => (num26 == 11) ? 99999 : v).ToArray());
		Assert(DockState() == "foreign-curve", "Unknown table protected");
		gpu.VerifiedMemoryOffsetKhz = null;
		Assert(DockState() == "waiting-confirmation", "Missing memory cannot authorize write");
		// GamepadKeymap pure logic checks
		var kmWasd = GamepadKeymapConfig.CreatePresetBindings("wasd_only");
		Assert(kmWasd["LS_UP"] == "KEY:W" && kmWasd["LS_DOWN"] == "KEY:S" && kmWasd["LS_LEFT"] == "KEY:A" && kmWasd["LS_RIGHT"] == "KEY:D", "GamepadKeymap wasd_only preset");
		Assert(GamepadKeymapConfig.TryParseTarget("KEY:W", out ushort vkW, out string? mW) && vkW == 87 && mW == null, "GamepadKeymap parse KEY:W");
		Assert(GamepadKeymapConfig.TryParseTarget("MOUSE:RIGHT", out ushort vkR, out string? mR) && vkR == 0 && mR == "RIGHT", "GamepadKeymap parse MOUSE:RIGHT");
		Assert(!GamepadKeymapConfig.TryParseTarget("BAD:TOKEN", out _, out _), "GamepadKeymap rejects invalid token");
		var kmNorm = GamepadKeymapConfig.Normalize(new GamepadKeymapConfig { LeftStickMode = "invalid", StickDeadzonePercent = 5, MouseSensitivity = 999 });
		Assert(kmNorm.LeftStickMode == "keys" && kmNorm.StickDeadzonePercent == 10 && kmNorm.MouseSensitivity == 300, "GamepadKeymap clamps and normalizes");
		// 0.64 pure logic regression checks (MT-17, MT-23, MT-30, MT-37/NEW-04, NEW-06)
		var singleTrackFlip = new[] { new ScreenOutputMeter.HardwareFlip(1uL, 0u, 144, 2560, 1600, 50, 1, 0u) };
		Assert(ScreenOutputMeter.SelectHardwareFlip(new ScreenOutputMeter.ForegroundDisplay(IntPtr.Zero, 0u, 2560, 1600, 1, Resolved: false, SourceAmbiguous: false), singleTrackFlip) == null, "MT-17 unresolved foreground display must not bind single-track hardware flip");
		Assert(ScreenOutputMeter.SelectHardwareFlip(new ScreenOutputMeter.ForegroundDisplay((nint)1, 0u, 2560, 1600, 1, Resolved: true, SourceAmbiguous: true), singleTrackFlip) == null, "MT-17 ambiguous VidPnSource must not bind single-track hardware flip");
		Assert(ScreenOutputMeter.SelectHardwareFlip(new ScreenOutputMeter.ForegroundDisplay((nint)1, 0u, 2560, 1600, 1, Resolved: true, SourceAmbiguous: false), singleTrackFlip)?.Fps == 144, "MT-17 resolved unambiguous foreground display binds matching hardware flip");
		Assert(SystemControlService.MapPowerBoostValueIndex(0u) == "off" && SystemControlService.MapPowerBoostValueIndex(2u) == "aggressive" && SystemControlService.MapPowerBoostValueIndex(4u) == "efficient" && SystemControlService.MapPowerBoostValueIndex(99u) == null, "MT-23 power boost index maps 0..6 and rejects unknown values");
		var defaultSys = new SystemControlState();
		Assert(!defaultSys.GpuUsageValid && !defaultSys.ApuPowerValid && !defaultSys.BatteryPercentKnown && defaultSys.BatteryPercent == 0 && !defaultSys.CpuBoostKnown && defaultSys.CpuBoostMode == "", "MT-23/MT-30 default SystemControlState has zero fabricated sensor defaults");
		var steamDef = new MaxTool.App.Services.StoreAppDef { Id = "steam", Name = "Steam", MatchKeys = new[] { "Steam" } };
		var edgeDef = new MaxTool.App.Services.StoreAppDef { Id = "edge", Name = "Microsoft Edge", MatchKeys = new[] { "Microsoft Edge" } };
		var vscodeDef = new MaxTool.App.Services.StoreAppDef { Id = "vscode", Name = "Visual Studio Code", MatchKeys = new[] { "Visual Studio Code" } };
		var dotnet8Def = new MaxTool.App.Services.StoreAppDef { Id = "dotnet8_desktop", Name = ".NET 8 Desktop Runtime", MatchKeys = new[] { "Windows Desktop Runtime - 8." } };
		Assert(!MaxTool.App.Services.AppDownloadService.IsInstalledMatch(steamDef, new HashSet<string> { "SteamVR" }), "MT-37 SteamVR must not match Steam");
		Assert(!MaxTool.App.Services.AppDownloadService.IsInstalledMatch(edgeDef, new HashSet<string> { "Microsoft Edge WebView2 Runtime" }), "MT-37 Edge WebView2 Runtime must not match Microsoft Edge");
		Assert(MaxTool.App.Services.AppDownloadService.IsInstalledMatch(vscodeDef, new HashSet<string> { "Microsoft Visual Studio Code (User)" }), "NEW-04 VS Code user install matches");
		Assert(MaxTool.App.Services.AppDownloadService.IsInstalledMatch(dotnet8Def, new HashSet<string> { "Microsoft Windows Desktop Runtime - 8.0.34 (x64)" }), "NEW-04 .NET 8 Desktop Runtime matches Microsoft vendor prefix and major dot");
		Assert(MaxTool.App.Bridge.WebUiBridge.IsUnverifiedProcessEntry(new GameEntry { Id = "proc:1234", Platform = GamePlatform.RunningProcess }) && !MaxTool.App.Bridge.WebUiBridge.IsUnverifiedProcessEntry(new GameEntry { Id = "steam:730", Platform = GamePlatform.Steam }), "NEW-06 RunningProcess entries stay unverified");
		const string sampleReleaseHtml = "<a href=\"MaxTool-0.65-Setup-1226-1000.exe\">dl</a><section id=\"release\"><div class=\"release\"><span class=\"release-tag\"><span class=\"dot\"></span> 2026.12.26 · 10:00 构建</span><p class=\"sub\">显卡坞监控自愈与更新说明弹窗上线</p><div class=\"meta\"><div>体积<b>75.10 MB</b></div></div><code id=\"sha\">2ee970f021ecb2a04436c085817ec0522be41322db660cfbf54e623939e0af6f</code><div class=\"change\"><span class=\"num\">01</span><div><h3>显卡坞热插拔自愈</h3><p>重连自动恢复 NVML 与 PDH 读数。</p></div></div><div class=\"change\"><span class=\"num\">02</span><div><h3>更新说明弹窗</h3><p>更新前自动展示亮点列表。</p></div></div></div></section>";
		MaxTool.Core.Services.AppUpdateInfo parsedUpd = MaxTool.Core.Services.WorkBuddyUpdateClient.ParseUpdatePage(sampleReleaseHtml, MaxTool.Core.Services.WorkBuddyUpdateClient.DefaultUpdatePageUrl, "0.6.4", "1225-1838");
		Assert(parsedUpd.HasUpdate && !parsedUpd.ExactSizeKnown && parsedUpd.AssetSizeBytes > 75000000L && parsedUpd.ExpectedSha256 == "2ee970f021ecb2a04436c085817ec0522be41322db660cfbf54e623939e0af6f" && parsedUpd.PublishedAt.Contains("2026.12.26") && parsedUpd.Summary.Contains("显卡坞监控自愈") && parsedUpd.Changes.Count == 2 && parsedUpd.Changes[0].Num == "01" && parsedUpd.ReleaseNotes.Contains("02. 更新说明弹窗"), "Option A update page parses summary, publishedAt, changes, sha256, and non-exact size");
		string tmpPe = Path.Combine(Path.GetTempPath(), "maxtool-upd-check-" + Guid.NewGuid().ToString("N") + ".exe");
		try
		{
			byte[] peBytes = new byte[5 * 1024 * 1024 + 64];
			peBytes[0] = 0x4D;
			peBytes[1] = 0x5A;
			File.WriteAllBytes(tmpPe, peBytes);
			string peSha = MaxTool.Core.Services.WorkBuddyUpdateClient.ComputeFileSha256(tmpPe);
			bool okRounded = MaxTool.Core.Services.WorkBuddyUpdateClient.IsFileCompleteAndValid(tmpPe, peBytes.Length + 3890L, exactTotalKnown: false, peSha, out _);
			bool badSha = MaxTool.Core.Services.WorkBuddyUpdateClient.IsFileCompleteAndValid(tmpPe, peBytes.Length, exactTotalKnown: false, new string('0', 64), out _);
			Assert(okRounded && !badSha, "Update verifier accepts rounded HTML size when SHA-256 matches and rejects wrong SHA-256");
		}
		finally
		{
			try { if (File.Exists(tmpPe)) File.Delete(tmpPe); } catch { }
		}
		string tmpUpdDir = Path.Combine(Path.GetTempPath(), "maxtool-upd-clean-" + Guid.NewGuid().ToString("N"));
		try
		{
			Directory.CreateDirectory(tmpUpdDir);
			string oldSetup = Path.Combine(tmpUpdDir, "MaxTool-0.64-Setup-1225-1931.exe");
			string stalePart = Path.Combine(tmpUpdDir, "MaxTool-0.64-Setup-1225-1951.exe.part");
			string keepHid = Path.Combine(tmpUpdDir, "HidHide_1.5.230_x64.exe");
			File.WriteAllText(oldSetup, "old");
			File.WriteAllText(stalePart, "part");
			File.WriteAllText(keepHid, "hid");
			File.SetLastWriteTimeUtc(stalePart, DateTime.UtcNow.AddDays(-2));
			int removed = MaxTool.Core.Services.WorkBuddyUpdateClient.CleanupOldUpdateInstallers(tmpUpdDir);
			Assert(removed == 2 && !File.Exists(oldSetup) && !File.Exists(stalePart) && File.Exists(keepHid), "CleanupOldUpdateInstallers removes old MaxTool setup and stale part while preserving HidHide");
		}
		finally
		{
			try { if (Directory.Exists(tmpUpdDir)) Directory.Delete(tmpUpdDir, recursive: true); } catch { }
		}
		Assert(!NvidiaGpuService.EvaluateComputeWorkload(0, true, 10, 5, true, 2200, 11944, out _), "Compute guard allows idle desktop GPU");
		Assert(
			NvidiaGpuService.EvaluateComputeWorkload(1, true, 0, 0, true, 300, 11944, out string rCuda) && rCuda == "cuda-proc:1" &&
			NvidiaGpuService.EvaluateComputeWorkload(0, true, 30, 5, true, 1000, 11944, out string rBusy) && rBusy.StartsWith("gpu-busy:") &&
			NvidiaGpuService.EvaluateComputeWorkload(0, true, 5, 30, true, 1000, 11944, out string rBw) && rBw.StartsWith("vram-bw:") &&
			NvidiaGpuService.EvaluateComputeWorkload(0, true, 0, 0, true, 7000, 11944, out string rVram) && rVram.StartsWith("vram-heavy:"),
			"Compute guard blocks CUDA processes, heavy GPU/VRAM activity, and resident large models");
		var prBase = PowerRuntimeEstimator.Compute(true, true, false, 90, null, 50.0, 20, 50, 3000, 0.0, false, -1.0, 0.0);
		var prIntDgpu = PowerRuntimeEstimator.Compute(true, true, false, 90, null, 50.0, 20, 50, 3000, 0.0, false, -1.0, 100.0);
		Assert(prIntDgpu.SystemDrawWatts > prBase.SystemDrawWatts + 100.0, "0.65h internal dGPU watts are included in SystemDrawWatts while eGPU (0) is excluded");
		var blankLabels = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["frame_ms"] = " ", ["cpu_temp"] = " ", ["apu_pwr"] = "PWR" };
		Assert(RtssOsdFormatter.ResolveRtssLabel("frame_ms", "FT", blankLabels) == "" && RtssOsdFormatter.ResolveRtssLabel("cpu_temp", "CPU", blankLabels) == "" && RtssOsdFormatter.ResolveRtssLabel("apu_pwr", "PWR", blankLabels) == "PWR", "0.65h space-only label hides RTSS item label without affecting named labels");
		Assert(AsusHardwareControlService.NormalizeThermalProfile("manual") == "manual" && AsusHardwareControlService.NormalizeThermalProfile("silent") == "silent", "0.65i ASUS thermal profile supports manual mode");
		Assert(RtssOsdFormatter.ResolveRtssLabel("cpu_pwr", "CPU", new System.Collections.Generic.Dictionary<string, string> { ["cpu_pwr"] = " " }) == "", "0.65i RTSS cpu_pwr supports space-only blank label");
		Assert(MaxTool.App.Bridge.WebUiBridge.ResolveFanControlTemp(55, 82, useInternalDgpuPeak: false, internalDgpuTemp: 82) == 55 && MaxTool.App.Bridge.WebUiBridge.ResolveFanControlTemp(55, 82, useInternalDgpuPeak: true, internalDgpuTemp: 82) == 82, "0.65j fan peak temp uses internal dGPU only on ASUS internal dGPU laptops");
		byte[] asusCurve0 = MultiBrandHandheldBackend.BuildAsusFanCurvePayload(0);
		byte[] asusCurve45 = MultiBrandHandheldBackend.BuildAsusFanCurvePayload(45);
		Assert(asusCurve0.Length == 16 && asusCurve0[8] == 0 && asusCurve0[13] == 0 && asusCurve0[14] == 40 && asusCurve0[15] == 80 && asusCurve45[8] == 45 && asusCurve45[13] == 45 && asusCurve45[14] == 50 && asusCurve45[15] == 80, "0.65k ASUS fan curve allows 0% below 90C with monotonic high-temp safety floor");
		var sampleCurve = new System.Collections.Generic.List<(int Mv, int Mhz)> { (700, 1200), (800, 1600), (950, 2400), (1050, 3200) };
		int[] capDeltas = NvidiaGpuService.BuildClockCapCurveDeltasKhz(sampleCurve, 1500, 4);
		int[] zeroDeltas = NvidiaGpuService.BuildClockCapCurveDeltasKhz(sampleCurve, 0, 4);
		Assert(capDeltas[0] == 0 && capDeltas[1] == -100000 && capDeltas[2] == -900000 && capDeltas[3] == -1500000 && zeroDeltas.All(d => d == 0), "0.65k VF clock cap flattens points above capMhz with -1500MHz floor and resets on 0");
		Assert(System.Runtime.InteropServices.Marshal.SizeOf<NvidiaGpuService.NvmlProcessInfoV3>() == 32, "0.65k NvmlProcessInfoV3 struct is 32 bytes");
		var rtx50P0 = NvidiaNvApi.ParseP0Offsets(1, 2, 0, new[] { new NvidiaNvApi.P0StateInput(0, new NvidiaNvApi.P0DomainValue[] { new(0, 0), new(4, 0) }, Array.Empty<NvidiaNvApi.P0DomainValue>()) });
		Assert(rtx50P0.TableValid && !rtx50P0.AllKnown && rtx50P0.AutoRestoreVerified && !rtx50P0.VoltageDomainDeclared, "0.65l RTX 50 P0 with 0 declared base-voltage slots authorizes auto-restore");
		Assert(AsusHotkeyHidService.NormalizeCustomFnAction("screenshot") == "screenshot" && AsusHotkeyHidService.NormalizeCustomFnAction("bogus") == "default", "0.65l ASUS custom Fn action normalizer");
		Assert(DisplayColorProfileService.IsTargetIdentityMatched("0000000000012345:1:\\\\.\\DISPLAY1", "0000000000012345:1:\\\\.\\DISPLAY1") && !DisplayColorProfileService.IsTargetIdentityMatched("0000000000012345:1:\\\\.\\DISPLAY1", "0000000000012345:2:\\\\.\\DISPLAY2") && !DisplayColorProfileService.IsTargetIdentityMatched("0000000000012345:1:\\\\.\\DISPLAY1", "") && DisplayColorProfileService.IsTargetIdentityMatched("", "anything"), "0.65n color profile target identity matching blocks display switch");
		var aiPrev = new MaxTool.App.Services.AiApiSaveSnapshot(true, "full", 28765, "tok1");
		var aiDisableFail = MaxTool.App.Services.LocalAiApiService.ExecuteSaveTransition(aiPrev, new MaxTool.App.Services.AiApiSaveSnapshot(false, "read_only", 28765, "tok1"), _ => throw new IOException("disk full"), s => s.Enabled);
		Assert(!aiDisableFail.Ok && !aiDisableFail.Persisted && aiDisableFail.RuntimeApplied && !aiDisableFail.Effective.Enabled, "0.65n AI disable applies safely even when disk write fails and reports persisted=false");
		var aiEnableDiskFail = MaxTool.App.Services.LocalAiApiService.ExecuteSaveTransition(new MaxTool.App.Services.AiApiSaveSnapshot(false, "read_only", 28765, "tok1"), new MaxTool.App.Services.AiApiSaveSnapshot(true, "tune", 28765, "tok1"), _ => throw new IOException("readonly"), s => s.Enabled);
		Assert(!aiEnableDiskFail.Ok && !aiEnableDiskFail.Persisted && !aiEnableDiskFail.RuntimeApplied && !aiEnableDiskFail.Effective.Enabled, "0.65n AI enable aborts listener startup when disk write fails");
		var aiPortConflict = MaxTool.App.Services.LocalAiApiService.ExecuteSaveTransition(new MaxTool.App.Services.AiApiSaveSnapshot(false, "read_only", 28765, "tok1"), new MaxTool.App.Services.AiApiSaveSnapshot(true, "read_only", 28766, "tok1"), _ => { }, _ => false);
		Assert(!aiPortConflict.Ok && aiPortConflict.Persisted && !aiPortConflict.Effective.Enabled && aiPortConflict.Effective.Port == 28765, "0.65n AI port conflict rolls back listener and persisted state");
		int rollbackAttempt = 0;
		var aiPortRollbackFail = MaxTool.App.Services.LocalAiApiService.ExecuteSaveTransition(new MaxTool.App.Services.AiApiSaveSnapshot(false, "read_only", 28765, "tok1"), new MaxTool.App.Services.AiApiSaveSnapshot(true, "read_only", 28766, "tok1"), _ => { rollbackAttempt++; if (rollbackAttempt == 2) throw new IOException("locked"); }, _ => false);
		Assert(!aiPortRollbackFail.Ok && !aiPortRollbackFail.Persisted && !aiPortRollbackFail.Effective.Enabled, "0.65n AI port conflict + rollback disk failure reports persisted=false");
		var aiOk = MaxTool.App.Services.LocalAiApiService.ExecuteSaveTransition(new MaxTool.App.Services.AiApiSaveSnapshot(false, "read_only", 28765, "tok1"), new MaxTool.App.Services.AiApiSaveSnapshot(true, "tune", 28765, "tok1"), _ => { }, s => s.Enabled);
		Assert(aiOk.Ok && aiOk.Persisted && aiOk.RuntimeApplied && aiOk.Effective.Enabled && aiOk.Effective.PermissionLevel == "tune", "0.65n AI save succeeds when persist and listener succeed");
		var fgSel = new ForegroundCaptureSelection();
		var fgDummy = new FrameCaptureTarget("foreground", 0L, 12345, 999L, (nint)0x1234) { Title = "Game1200p" };
		var fgObserved = fgSel.Observe(own: false, fgDummy, 1000L, previousStillOwned: false);
		var fgRetained60s = fgSel.Observe(own: true, null, 61000L, previousStillOwned: true);
		var fgExpired = fgSel.Observe(own: true, null, 125000L, previousStillOwned: true);
		Assert(fgObserved != null && fgRetained60s != null && fgRetained60s.SameWindow(fgObserved) && fgExpired == null && ForegroundCaptureSelection.IsTransientShellClass("Shell_TrayWnd") && ForegroundCaptureSelection.IsTransientShellClass("WorkerW"), "0.66n ForegroundCaptureSelection retains 1200p target up to 120s across own/shell focus and expires after 120s");
		var guideNames = XInputInterop.ToExtendedButtonNames((uint)XInputButtons.Guide);
		var modeNames = XInputInterop.ToExtendedButtonNames(XInputInterop.ExtendedModeKeyMask);
		Assert(guideNames.Count == 1 && guideNames[0] == "GUIDE" && XInputInterop.CombineExtendedMask(guideNames) == (uint)XInputButtons.Guide && modeNames.Count == 1 && modeNames[0] == "MODE" && XInputInterop.CombineExtendedMask(modeNames) == XInputInterop.ExtendedModeKeyMask && XInputInterop.CombineExtendedMask(new[] { "F13" }) == XInputInterop.ExtendedModeKeyMask, "0.66n XInputInterop round-trips GUIDE (0x0400) and MODE/F13 (0x800000) for GPD Mode key binding");
		Assert(AsusHotkeyHidService.KeyboardInitPayloads.Any(p => p.Length >= 15 && p[0] == 0x5A) && AsusHotkeyHidService.KeyboardInitPayloads.Any(p => p.Length >= 15 && p[0] == 0x5D), "0.66n ASUS keyboard init payloads cover both 0x5A and 0x5D cold-boot handshakes");
		Assert(AsusHardwareControlService.BatteryChargeLimitDeviceId == 0x00120057u && new BatteryChargeLimitService(new AsusHardwareControlService()).GetStatus(false, 80) != null, "0.66p ASUS ATKACPI battery charge limit 0x00120057 wired cleanly into BatteryChargeLimitService");
		Assert(Math.Abs(NoticeService.ResolveNoticeOpacity(new AppSettings { UiCardOpacityPercent = 0 }) - 0.45) < 0.001 && Math.Abs(NoticeService.ResolveNoticeOpacity(new AppSettings { UiCardOpacityPercent = 100 }) - 1.0) < 0.001, "0.66r NoticeService.ResolveNoticeOpacity scales cleanly between 0.45 and 1.0");
		Assert(MaxTool.App.Bridge.WebUiBridge.IsAllowedUiLayoutBackupKey("maxTool.homeFreeCanvas.v1") && MaxTool.App.Bridge.WebUiBridge.IsAllowedUiLayoutBackupKey("maxTool.consoleNavPosition") && !MaxTool.App.Bridge.WebUiBridge.IsAllowedUiLayoutBackupKey("arbitrary.key"), "0.66r WebUiBridge enforces strict allowlist for layout-state.json disk backup");
		string foreignSavePath = @"C:\Users\__MaxToolOtherPcUser_Test__\AppData\Local\NonExistentGame_066u\Saves";
		string adaptedSavePath = MaxTool.Core.Saves.SaveGameService.AdaptPathToCurrentUserIfNeeded(foreignSavePath);
		string curUserProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		Assert(!string.IsNullOrWhiteSpace(curUserProf) && adaptedSavePath.StartsWith(curUserProf, StringComparison.OrdinalIgnoreCase) && adaptedSavePath.EndsWith(@"AppData\Local\NonExistentGame_066u\Saves", StringComparison.OrdinalIgnoreCase), "0.66u SaveGameService remaps foreign-PC \\Users\\<other> paths to current UserProfile even before first launch");
		var gpuInfoWithLuid = new MaxTool.TaskMgr.Core.Models.GpuAdapterInfo { LuidKey = 0x0000000000012345UL };
		Assert(gpuInfoWithLuid.Luid == "0x0000000000012345" && new MaxTool.TaskMgr.Core.Models.GpuAdapterInfo { LuidKey = 0UL }.Luid == string.Empty, "0.66u GpuAdapterInfo serializes stable hex Luid for TaskMgr hotplug history keying");
		// 0.66v 专项防回归测试：覆盖 #1/#2/#4/A-01/C01-C04/F-02/#37
		Assert(WorkBuddyUpdateClient.CompareBuildStamps("1227-1735", "1227-1735") == 0
			&& WorkBuddyUpdateClient.CompareBuildStamps("1227-1736", "1227-1735") > 0
			&& WorkBuddyUpdateClient.CompareBuildStamps("0101-0010", "1231-2350") > 0
			&& WorkBuddyUpdateClient.CompareBuildStamps("1231-2350", "0101-0010") < 0, "0.66v WorkBuddyUpdateClient.CompareBuildStamps handles equal, newer, and Dec->Jan cross-year rollover");
		string stampTmpDir = Path.Combine(Path.GetTempPath(), "MaxToolStampTest_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(stampTmpDir);
		try
		{
			File.WriteAllText(Path.Combine(stampTmpDir, "build-stamp.txt"), "1227-1735\n");
			Assert(MaxTool.App.Bridge.WebUiBridge.ResolveLocalBuildStampForDirectory(stampTmpDir, null) == "1227-1735", "0.66v ResolveLocalBuildStampForDirectory reads build-stamp.txt first");
		}
		finally { try { Directory.Delete(stampTmpDir, recursive: true); } catch { } }
		MaxTool.Core.Saves.SaveGameService.ResolveEntryPrefixAdjustment(
			@"C:\Users\Old\AppData\LocalLow\BigFish\Yinmi",
			@"C:\Users\Demo\AppData\LocalLow\BigFish\Yinmi\SteamSaves",
			new[] { "SteamSaves/slot1.sav", "SteamSaves/profile.dat" },
			out string? stripPref,
			out string? prependPref);
		Assert(stripPref == "SteamSaves/" && string.IsNullOrEmpty(prependPref)
			&& MaxTool.Core.Saves.SaveGameService.AdjustRelativePathWithPrefix("SteamSaves/slot1.sav", stripPref, prependPref) == "slot1.sav", "0.66v SaveGameService strips duplicate SteamSaves/SteamSaves nesting");
		Assert(HandheldBrandCatalog.IsAsusDesktopMotherboard("System Product Name", "TUF GAMING B850M-PLUS WIFI7")
			&& HandheldBrandCatalog.IsAsusDesktopMotherboard("ASUS", "PRIME Z790-A WIFI")
			&& !HandheldBrandCatalog.IsAsusDesktopMotherboard("ROG Ally RC71L", "RC71L")
			&& !HandheldBrandCatalog.IsAsusDesktopMotherboard("ROG Zephyrus G14 GU405AR", "GU405AR"), "0.66v HandheldBrandCatalog excludes ASUS desktop motherboards while keeping ROG handheld/laptop");
		var (smallMinW, smallMinH, smallMaxW, smallMaxH) = MaxTool.App.MainWindow.ComputeWorkAreaBoundsDip(new System.Windows.Rect(0, 0, 640, 360));
		var (largeMinW, largeMinH, _, _) = MaxTool.App.MainWindow.ComputeWorkAreaBoundsDip(new System.Windows.Rect(0, 0, 1920, 1040));
		Assert(smallMinW <= 640 && smallMinH <= 360 && smallMaxW <= 640 && smallMaxH <= 360 && largeMinW == 880 && largeMinH == 520, "0.66v MainWindow.ComputeWorkAreaBoundsDip fits 1280x720@200% (640x360 DIP) and preserves 880x520 on large screens");
		using var emptyObjDoc = JsonDocument.Parse("{}");
		using var badFanDoc = JsonDocument.Parse("{\"mode\":\"bogus\"}");
		using var maxFanDoc = JsonDocument.Parse("{\"mode\":\"max\"}");
		using var noTargetColorDoc = JsonDocument.Parse("{\"fileName\":\"sRGB.icm\"}");
		using var okColorDoc = JsonDocument.Parse("{\"fileName\":\"sRGB.icm\",\"targetId\":\"123:1\"}");
		using var okHdrDoc = JsonDocument.Parse("{\"enable\":true}");
		using var badHdrDoc = JsonDocument.Parse("{\"enable\":\"yes\"}");
		Assert(!MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_tdp", emptyObjDoc.RootElement, out _)
			&& !MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_fan_mode", badFanDoc.RootElement, out _)
			&& MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_fan_mode", maxFanDoc.RootElement, out _)
			&& !MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_color_profile", noTargetColorDoc.RootElement, out _)
			&& MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_color_profile", okColorDoc.RootElement, out _)
			&& MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_hdr", okHdrDoc.RootElement, out _)
			&& !MaxTool.App.Services.LocalAiApiService.ValidateToolArguments("set_hdr", badHdrDoc.RootElement, out _), "0.66v LocalAiApiService.ValidateToolArguments enforces required fields, types, enums, and color targetId");
		var failBiz = MaxTool.App.Bridge.WebUiBridge.WrapAiBusinessResult(new { ok = false, message = "offline" }, 400);
		var okBiz = MaxTool.App.Bridge.WebUiBridge.WrapAiBusinessResult(new { ok = true, message = "done" });
		Assert(!failBiz.Ok && failBiz.StatusCode == 400 && failBiz.Error == "offline" && okBiz.Ok && okBiz.StatusCode == 200, "0.66v WebUiBridge.WrapAiBusinessResult propagates inner ok:false to outer HTTP 400 / Ok=false");
		string corruptTmpDir = Path.Combine(Path.GetTempPath(), "MaxToolCorruptDedup_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(corruptTmpDir);
		try
		{
			var store = new MaxTool.Core.Config.SettingsStore(corruptTmpDir);
			string cfgFile = store.SettingsFilePath;
			for (int ci = 0; ci < 3; ci++)
			{
				File.WriteAllText(cfgFile, "{bad json identical");
				store.Load();
			}
			int countAfterSame = Directory.GetFiles(corruptTmpDir, "*.corrupt.*").Length;
			File.WriteAllText(cfgFile, "{bad json DIFFERENT");
			store.Load();
			int countAfterDiff = Directory.GetFiles(corruptTmpDir, "*.corrupt.*").Length;
			Assert(countAfterSame == 1 && countAfterDiff == 2, "0.66v SettingsStore deduplicates identical corrupt backups by SHA-256 while preserving distinct ones");
			// F2-02: TryLoadStrict rejects invalid JSON without falling back to default or backup
			File.WriteAllText(cfgFile, "{broken strict json");
			bool strictBroken = store.TryLoadStrict(out _, out string? strictErr);
			File.WriteAllText(cfgFile, "{\"currentTdpWatts\":35}");
			bool strictGood = store.TryLoadStrict(out AppSettings? strictLoaded, out _);
			Assert(!strictBroken && !string.IsNullOrWhiteSpace(strictErr) && strictGood && strictLoaded?.CurrentTdpWatts == 35, "0.66v Batch2 F2-02 SettingsStore.TryLoadStrict rejects corrupt JSON and loads valid JSON strictly");
		}
		finally { try { Directory.Delete(corruptTmpDir, recursive: true); } catch { } }
		// C2-14: WorkBuddyUpdateClient requires valid 64-hex SHA-256
		string shaTmpFile = Path.Combine(Path.GetTempPath(), "mt_sha_test_" + Guid.NewGuid().ToString("N") + ".bin");
		try
		{
			File.WriteAllBytes(shaTmpFile, new byte[] { 1, 2, 3, 4 });
			Assert(!WorkBuddyUpdateClient.IsValidSha256Hex("") && !WorkBuddyUpdateClient.IsValidSha256Hex("abc")
				&& WorkBuddyUpdateClient.IsValidSha256Hex(new string('a', 64))
				&& !WorkBuddyUpdateClient.IsFileCompleteAndValid(shaTmpFile, 4, true, "", out _, requireSha256: true),
				"0.66v Batch2 C2-14 WorkBuddyUpdateClient rejects missing/malformed SHA-256 before launch");
		}
		finally { try { File.Delete(shaTmpFile); } catch { } }
		// C2-05 & C2-04: TaskMgrEngine anti-cheat tree validation & canonical data directory
		bool acRootBlocked = !string.IsNullOrEmpty(MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ValidateKillTreeTargets(new[] { (100, "EasyAntiCheat_EOS.exe") }, 99999));
		bool acChildBlocked = !string.IsNullOrEmpty(MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ValidateKillTreeTargets(new[] { (100, "game.exe"), (101, "BEService.exe") }, 99999));
		bool normalAllowed = string.IsNullOrEmpty(MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ValidateKillTreeTargets(new[] { (100, "notepad.exe"), (101, "child.exe") }, 99999));
		string canonDir = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ResolveCanonicalDataDir(null);
		Assert(acRootBlocked && acChildBlocked && normalAllowed && canonDir.EndsWith(Path.Combine("MaxTool", "TaskMgr"), StringComparison.OrdinalIgnoreCase),
			"0.66v Batch2 C2-04/C2-05 TaskMgrEngine blocks root/child anti-cheat kill tree and unifies canonical data dir");
		// B201 backend: SaveGameService.SetCloudConfig never wipes existing user with empty string
		string saveTmpDir = Path.Combine(Path.GetTempPath(), "mt_save_b201_" + Guid.NewGuid().ToString("N"));
		try
		{
			var svc = new MaxTool.Core.Saves.SaveGameService(saveTmpDir);
			var r1 = svc.SetCloudConfig("alice@example.com", "secret-app-pw", "MaxToolSaves", null);
			var r2 = svc.SetCloudConfig("", null, "MaxToolSaves2", null);
			var cfgAfter = svc.GetCloudConfig();
			Assert(r1.Ok && r2.Ok && cfgAfter.User == "alice@example.com" && cfgAfter.RemoteDir == "MaxToolSaves2",
				"0.66v Batch2 B201 SaveGameService.SetCloudConfig preserves saved cloud user when blank user submitted");
		}
		finally { try { Directory.Delete(saveTmpDir, recursive: true); } catch { } }
		// 0.66w: ASUS laptop suffixed model codes must NOT be flagged as desktop motherboards
		Assert(!HandheldBrandCatalog.IsAsusDesktopMotherboard("System Product Name", "ROG STRIX G614JZ")
			&& !HandheldBrandCatalog.IsAsusDesktopMotherboard("ROG Flow Z13", "GZ302EA")
			&& !HandheldBrandCatalog.IsAsusDesktopMotherboard("System Product Name", "RC71L")
			&& !HandheldBrandCatalog.IsAsusDesktopMotherboard("System Product Name", "FA507NV")
			&& HandheldBrandCatalog.IsAsusDesktopMotherboard("System Product Name", "ROG STRIX B650E-F GAMING WIFI"),
			"0.66w HandheldBrandCatalog.AsusLaptopModelRegex matches suffixed laptop/handheld models without breaking desktop exclusion");
		// 0.66w: TaskMgrEngine one-time legacy migration sentinel prevents deleted rules from resurrecting
		string tmMigRoot = Path.Combine(Path.GetTempPath(), "mt_tm_mig_" + Guid.NewGuid().ToString("N"));
		try
		{
			string legDir = Path.Combine(tmMigRoot, "legacy");
			string canDir = Path.Combine(tmMigRoot, "canon");
			Directory.CreateDirectory(legDir);
			File.WriteAllText(Path.Combine(legDir, "rules.json"), "[{\"ExeName\":\"demo.exe\",\"Rule\":\"pcore\",\"EcoMode\":false}]");
			MaxTool.TaskMgr.Core.Services.TaskMgrEngine.MigrateLegacyTaskMgrDataOnce(canDir, legDir);
			bool migratedFirst = File.Exists(Path.Combine(canDir, ".legacy-migrated")) && File.ReadAllText(Path.Combine(canDir, "rules.json")).Contains("demo.exe");
			File.WriteAllText(Path.Combine(canDir, "rules.json"), "[]");
			MaxTool.TaskMgr.Core.Services.TaskMgrEngine.MigrateLegacyTaskMgrDataOnce(canDir, legDir);
			bool noResurrect = !File.ReadAllText(Path.Combine(canDir, "rules.json")).Contains("demo.exe");
			Assert(migratedFirst && noResurrect, "0.66w TaskMgrEngine legacy migration runs once with sentinel and does not resurrect deleted rules");
		}
		finally { try { Directory.Delete(tmMigRoot, recursive: true); } catch { } }
		// 0.67 专项防回归：MT2106-001 同根合法同名嵌套子目录不剥离 + MT2106-005 三态读取 + 侧栏字号连续区间
		MaxTool.Core.Saves.SaveGameService.ResolveEntryPrefixAdjustment(
			@"C:\Users\Demo\AppData\Local\Game\slot",
			@"C:\Users\Demo\AppData\Local\Game\slot",
			new[] { "slot/state.sav" },
			out string? sameRootStrip,
			out string? sameRootPrepend);
		MaxTool.Core.Saves.SaveGameService.ResolveEntryPrefixAdjustment(
			@"C:\Users\OldPc\AppData\Local\Game\slot",
			@"C:\Users\NewPc\AppData\Local\Game\slot",
			new[] { "slot/state.sav" },
			out string? crossSameLeafStrip,
			out string? crossSameLeafPrepend);
		MaxTool.Core.Saves.SaveGameService.ResolveEntryPrefixAdjustment(
			"",
			@"C:\Users\Demo\AppData\LocalLow\BigFish\Yinmi\SteamSaves",
			new[] { "SteamSaves/slot1.sav" },
			out string? legacyUnknownStrip,
			out string? legacyUnknownPrepend);
		Assert(string.IsNullOrEmpty(sameRootStrip) && string.IsNullOrEmpty(sameRootPrepend)
			&& string.IsNullOrEmpty(crossSameLeafStrip) && string.IsNullOrEmpty(crossSameLeafPrepend)
			&& string.IsNullOrEmpty(legacyUnknownStrip) && string.IsNullOrEmpty(legacyUnknownPrepend),
			"0.67 MT2106-001 SaveGameService preserves same-root/same-leaf nested slot/slot/state.sav and unknown-src legacy paths without silent flattening");
		Assert(MaxTool.App.Bridge.WebUiBridge.NormalizeQamFontScale(70) == 75
			&& MaxTool.App.Bridge.WebUiBridge.NormalizeQamFontScale(110) == 110
			&& MaxTool.App.Bridge.WebUiBridge.NormalizeQamFontScale(160) == 150
			&& MaxTool.App.Bridge.WebUiBridge.NormalizeQamFontScale(0) == 100,
			"0.67 NormalizeQamFontScale supports continuous 75-150 range with safe clamping");
		Assert(MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out _, out _),
			"0.67 MT2106-005 TaskMgrEngine.TryGetReplaceSystemTaskMgrState returns known tri-state");
		Console.WriteLine((failures.Count == 0) ? $"ALL FUSION LOGIC TESTS PASSED ({total}/{total})" : $"FUSION LOGIC TESTS FAILED ({failures.Count}/{total} failures)");
		return (failures.Count != 0) ? 1 : 0;
		void Assert(bool cond, string name)
		{
			total++;
			if (cond)
			{
				Console.WriteLine("[PASS] " + name);
			}
			else
			{
				Console.WriteLine("[FAIL] " + name);
				failures.Add(name);
			}
		}
		string DockState()
		{
			return NvidiaTuningService.RestoreState(gpu, stock, verified, 820, 467, 3000);
		}
		void SetTable(int[] values)
		{
			int[] values2 = values;
			gpu.DeltasKhz = values2;
			gpu.Curve = basis.Select((int v, int num26) => (620 + 25 * num26, v + values2[num26] / 1000)).ToList();
		}
	}
}
