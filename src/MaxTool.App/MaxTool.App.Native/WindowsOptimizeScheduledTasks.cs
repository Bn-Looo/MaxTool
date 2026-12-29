using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeScheduledTasks
{
	internal sealed record Rule(string Id, string Name, string[] Tasks, WindowsOptimizeCatalog.Choice[] Choices, string Note = "");

	internal interface ITaskBackend
	{
		string? VersionBlock();

		bool CanWrite(Rule rule);

		string Read(Rule rule);

		bool CompareAndWrite(Rule rule, string expected, string target);
	}

	private sealed class LocalTasks : ITaskBackend
	{
		public string? VersionBlock()
		{
			VersionInfo versionInfo = default(VersionInfo);
			versionInfo.Size = (uint)Marshal.SizeOf<VersionInfo>();
			VersionInfo version = versionInfo;
			if (!Environment.Is64BitOperatingSystem || RtlGetVersion(ref version) != 0 || !WindowsOptimizeMachineProfile.SupportsVersion(version.Major, version.Build, version.ProductType))
			{
				return "此计划任务兼容项未在当前 Windows 版本启用。";
			}
			return null;
		}

		public bool CanWrite(Rule rule)
		{
			return WindowsOptimizeMachineProfile.IsAuthorizedAdministrator();
		}

		public string Read(Rule rule)
		{
			return ReadPaths(rule.Tasks);
		}

		public bool CompareAndWrite(Rule rule, string expected, string target)
		{
			if (VersionBlock() != null || !CanWrite(rule))
			{
				return false;
			}
			return WritePaths(rule.Tasks, expected, target);
		}
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct VersionInfo
	{
		internal uint Size;

		internal uint Major;

		internal uint Minor;

		internal uint Build;

		internal uint Platform;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		internal string ServicePackage;

		internal ushort ServicePackMajor;

		internal ushort ServicePackMinor;

		internal ushort SuiteMask;

		internal byte ProductType;

		internal byte Reserved;
	}

	internal const string Scope = "系统所有用户共享的任务计划；只改启用/禁用状态，不运行、不删除任务";

	internal const string Missing = "当前系统缺少此计划任务，无法保证原样还原，仅供查看。";

	private static readonly Rule[] Rules = new Rule[17]
	{
		One("task.compatibility-appraiser", "Microsoft 兼容性评估程序任务", "\\Microsoft\\Windows\\Application Experience\\Microsoft Compatibility Appraiser"),
		One("task.program-data-updater", "程序数据更新程序任务", "\\Microsoft\\Windows\\Application Experience\\ProgramDataUpdater"),
		One("task.ceip-consolidator", "客户体验改善计划整合器", "\\Microsoft\\Windows\\Customer Experience Improvement Program\\Consolidator"),
		One("task.usb-ceip", "USB CEIP 任务", "\\Microsoft\\Windows\\Customer Experience Improvement Program\\UsbCeip"),
		One("task.disk-diagnostic", "磁盘诊断数据收集器任务", "\\Microsoft\\Windows\\DiskDiagnostic\\Microsoft-Windows-DiskDiagnosticDataCollector"),
		One("task.feedback-dmclient", "反馈 DmClient 任务", "\\Microsoft\\Windows\\Feedback\\Siuf\\DmClient"),
		One("task.feedback-dmclient-download", "反馈 DmClient 方案下载任务", "\\Microsoft\\Windows\\Feedback\\Siuf\\DmClientOnScenarioDownload"),
		One("task.error-reporting-queue", "Windows 错误报告队列任务", "\\Microsoft\\Windows\\Windows Error Reporting\\QueueReporting"),
		One("task.sqm", "软件质量指标任务", "\\Microsoft\\Windows\\PI\\Sqm-Tasks"),
		One("task.mare-backup", "MAR（恶意软件删除）备份任务", "\\Microsoft\\Windows\\Application Experience\\MareBackup"),
		One("task.startup-app", "启动应用任务", "\\Microsoft\\Windows\\Application Experience\\StartupAppTask"),
		One("task.maps-update", "地图更新任务", "\\Microsoft\\Windows\\Maps\\MapsUpdateTask"),
		One("task.autochk-proxy", "AutoChk 代理任务", "\\Microsoft\\Windows\\Autochk\\Proxy"),
		One("task.family-safety", "家庭安全监视器任务", "\\Microsoft\\Windows\\Shell\\FamilySafetyMonitor"),
		One("task.power-efficiency", "电源效率诊断任务", "\\Microsoft\\Windows\\Power Efficiency Diagnostics\\AnalyzeSystem"),
		new Rule("task.windows-ai", "Windows AI 任务", new string[2] { "\\Microsoft\\Windows\\WindowsAI\\RecallConfiguration", "\\Microsoft\\Windows\\WindowsAI\\RecallPipeline" }, Uniform(2)),
		One("task.office-actions-server", "Office 操作服务器任务", "\\Microsoft\\Office\\Office Actions Server")
	};

	private static readonly ITaskBackend Live = new LocalTasks();

	private static WindowsOptimizeCatalog.Choice[] Uniform(int count)
	{
		if (count != 2)
		{
			return new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("1", "已启用"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			};
		}
		return new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("11", "全部启用"),
			new WindowsOptimizeCatalog.Choice("00", "全部禁用")
		};
	}

	private static Rule One(string id, string name, string task)
	{
		return new Rule(id, name, new string[1] { task }, Uniform(1));
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		return Rules.Select((Rule r) => new WindowsOptimizeCatalog.Setting(r.Id, r.Name, WindowsOptimizeCatalog.Argument.ScheduledTask, 0u, 0u, r.Choices));
	}

	internal static Rule Definition(WindowsOptimizeCatalog.Setting row)
	{
		WindowsOptimizeCatalog.Setting row2 = row;
		return Rules.First((Rule r) => r.Id == row2.Id && row2.Kind == WindowsOptimizeCatalog.Argument.ScheduledTask);
	}

	internal static bool AcceptsOriginal(Rule rule, string raw)
	{
		if (raw.Length == rule.Tasks.Length)
		{
			return raw.All((char c) => (c == '0' || c == '1' || c == 'x') ? true : false);
		}
		return false;
	}

	internal static bool SameScope(Rule rule, string a, string b)
	{
		string b2 = b;
		if (a.Length == rule.Tasks.Length && b2.Length == rule.Tasks.Length)
		{
			return !a.Where((char c, int i) => c == 'x' != (b2[i] == 'x')).Any();
		}
		return false;
	}

	internal static string Describe(WindowsOptimizeCatalog.Setting row, string raw)
	{
		if (raw.Contains('x'))
		{
			if (!raw.All((char c) => c == 'x'))
			{
				return "部分计划任务不存在";
			}
			return "当前系统没有此计划任务";
		}
		if (raw.All((char c) => c == '1'))
		{
			return "已启用";
		}
		if (raw.All((char c) => c == '0'))
		{
			return "已禁用";
		}
		return $"混合状态（{raw.Count((char c) => c == '1')}/{raw.Length} 项启用）";
	}

	internal static bool GuardLegacy(string taskPath, out string id)
	{
		string taskPath2 = taskPath;
		id = Rules.FirstOrDefault((Rule r) => r.Tasks.Any((string t) => t.Equals(taskPath2, StringComparison.OrdinalIgnoreCase)))?.Id ?? "";
		return id.Length > 0;
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting row, ITaskBackend? backend = null)
	{
		Rule rule = Definition(row);
		ITaskBackend taskBackend = backend ?? Live;
		string? text = taskBackend.VersionBlock();
		string scope = "系统所有用户共享的任务计划；只改启用/禁用状态，不运行、不删除任务" + ((rule.Note.Length == 0) ? "" : ("。" + rule.Note));
		if (text != null)
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text, scope);
		}
		string text2 = taskBackend.Read(rule);
		string? guard = (text2.Contains('x') ? "当前系统缺少此计划任务，无法保证原样还原，仅供查看。" : ((!AcceptsOriginal(rule, text2)) ? "当前计划任务状态不受支持，无法保证原样还原，不会改变。" : ((!taskBackend.CanWrite(rule)) ? "没有当前账户的管理员授权或任务本身无写权限；仅供查看。MaxTool 不提升权限。" : null)));
		return new PreferenceReading(text2, rule.Choices, guard, scope);
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting row, string expected, string target, ITaskBackend? backend = null)
	{
		Rule rule = Definition(row);
		ITaskBackend taskBackend = backend ?? Live;
		if (AcceptsOriginal(rule, expected) && AcceptsOriginal(rule, target) && !expected.Contains('x') && !target.Contains('x') && expected != target && SameScope(rule, expected, target) && taskBackend.VersionBlock() == null && taskBackend.CanWrite(rule) && taskBackend.CompareAndWrite(rule, expected, target))
		{
			return taskBackend.Read(rule) == target;
		}
		return false;
	}

	internal static string ReadPaths(string[] paths)
	{
		string[] paths2 = paths;
		try
		{
			return WithService(delegate(dynamic svc)
			{
				dynamic svc2 = svc;
				return string.Concat(paths2.Select((string path) => WindowsOptimizeScheduledTasks.ReadOne(svc2, path)));
			});
		}
		catch (COMException)
		{
			return "unsupported";
		}
		catch (InvalidOperationException)
		{
			return "unsupported";
		}
		catch (UnauthorizedAccessException)
		{
			return "unsupported";
		}
	}

	internal static bool WritePaths(string[] paths, string expected, string target)
	{
		string target2 = target;
		string[] paths2 = paths;
		string expected2 = expected;
		if (paths2.Length == 0 || expected2.Length != paths2.Length || target2.Length != paths2.Length)
		{
			return false;
		}
		string text;
		try
		{
			text = ReadPaths(paths2);
		}
		catch (Exception)
		{
			return false;
		}
		if (text != expected2)
		{
			return false;
		}
		bool flag = false;
		try
		{
			flag = WithService(delegate(dynamic svc)
			{
				List<(string, bool)> list = new List<(string, bool)>();
				bool flag2 = true;
				object? value = null;
				object? obj = null;
				for (int i = 0; i < paths2.Length; i++)
				{
					bool flag3 = target2[i] == '1';
					if ((!WindowsOptimizeScheduledTasks.Open(svc, paths2[i], out value, out obj)))
					{
						flag2 = false;
						break;
					}
					try
					{
						dynamic? val = obj;
						if (val is null) throw new InvalidOperationException("Task is unavailable.");
						bool flag4 = (bool)val.Enabled;
						if (flag4 != (expected2[i] == '1'))
						{
							flag2 = false;
							break;
						}
						val.Enabled = flag3;
						if ((bool)val.Enabled != flag3)
						{
							flag2 = false;
							break;
						}
						list.Add((paths2[i], flag4));
					}
					finally
					{
						Release(obj);
						Release(value);
					}
				}
				if (!flag2)
				{
					object? value2 = null;
					dynamic? val2 = null;
					foreach (var (text2, flag5) in list)
					{
						try
						{
							if (WindowsOptimizeScheduledTasks.Open(svc, text2, out value2, out val2))
							{
								try
								{
									if (val2 is null) throw new InvalidOperationException("Task is unavailable.");
									val2.Enabled = flag5;
								}
								finally
								{
									Release((object?)val2);
									Release(value2);
								}
							}
						}
						catch (COMException)
						{
						}
					}
				}
				return flag2;
			});
		}
		catch (COMException)
		{
			return false;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
		if (flag)
		{
			return ReadPaths(paths2) == target2;
		}
		return false;
	}

	private static string ReadOne(dynamic svc, string path)
	{
		object? value = null;
		dynamic? val = null;
		if ((!WindowsOptimizeScheduledTasks.Open(svc, path, out value, out val)))
		{
			return "x";
		}
		try
		{
			if (val is null) throw new InvalidOperationException("Task is unavailable.");
			return ((bool)val.Enabled) ? "1" : "0";
		}
		finally
		{
			Release((object?)val);
			Release(value);
		}
	}

	private static bool Open(dynamic svc, string path, out object? folder, out object? task)
	{
		folder = null;
		task = null;
		int num = path.LastIndexOf('\\');
		if (num < 0 || num + 1 >= path.Length)
		{
			return false;
		}
		string text = ((num == 0) ? "\\" : path.Substring(0, num));
		try
		{
			folder = svc.GetFolder(text);
			dynamic val = folder;
			int num2 = num + 1;
			task = val.GetTask(path.Substring(num2, path.Length - num2));
			return true;
		}
		catch (Exception ex) when (((ex is COMException || ex is FileNotFoundException || ex is DirectoryNotFoundException) ? 1 : 0) != 0)
		{
			Release(task);
			Release(folder);
			folder = null;
			task = null;
			return false;
		}
	}

	private static T WithService<T>(Func<dynamic, T> body)
	{
		Type? typeFromProgID = Type.GetTypeFromProgID("Schedule.Service", throwOnError: false);
		if (typeFromProgID == null)
		{
			throw new InvalidOperationException("Task Scheduler COM unavailable.");
		}
		object? obj = null;
		try
		{
			obj = Activator.CreateInstance(typeFromProgID) ?? throw new InvalidOperationException();
			dynamic val = obj;
			val.Connect();
			return ((Func<object, T>)body)(val);
		}
		finally
		{
			Release(obj);
		}
	}

	private static void Release(object? value)
	{
		if (value != null && Marshal.IsComObject(value))
		{
			Marshal.FinalReleaseComObject(value);
		}
	}

	[DllImport("ntdll.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int RtlGetVersion(ref VersionInfo version);
}
