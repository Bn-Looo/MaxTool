using System;
using System.IO;
using MaxTool.Core.Config;

namespace MaxTool.App.Services;

internal static class OpenClSentinel
{
	private static readonly object Gate = new object();

	private static bool _checked;

	private static bool _blocked;

	private static string _reason = string.Empty;

	private static string _path = string.Empty;

	internal static bool Blocked
	{
		get
		{
			EnsureChecked();
			return _blocked;
		}
	}

	internal static string Reason
	{
		get
		{
			EnsureChecked();
			return _reason;
		}
	}

	internal static string ReportForStartup()
	{
		EnsureChecked();
		if (!_blocked)
		{
			return "clean path=" + _path;
		}
		return "blocked path=" + _path + " reason=" + _reason;
	}

	internal static void Begin(string who)
	{
		EnsureChecked();
		Append(Now() + " pid=" + Environment.ProcessId + " who=" + who + " phase=begin");
	}

	internal static void End(string who, string result)
	{
		EnsureChecked();
		Append(Now() + " pid=" + Environment.ProcessId + " who=" + who + " phase=end result=" + result);
	}

	private static string Now()
	{
		return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
	}

	private static void EnsureChecked()
	{
		lock (Gate)
		{
			if (_checked)
			{
				return;
			}
			_checked = true;
			try
			{
				_path = ResolvePath();
			}
			catch
			{
				_path = string.Empty;
				return;
			}
			if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
			{
				return;
			}
			try
			{
				Detect();
			}
			catch
			{
			}
		}
	}

	private static void Detect()
	{
		string[] array = File.ReadAllLines(_path);
		for (int num = array.Length - 1; num >= 0; num--)
		{
			string text = array[num];
			int num2 = text.IndexOf(" phase=", StringComparison.Ordinal);
			if (num2 >= 0)
			{
				if (text.Substring(num2 + 7).Trim().StartsWith("begin", StringComparison.Ordinal))
				{
					_blocked = true;
					_reason = "上次进程在 OpenCL 初始化中退出（" + text.Trim() + "），内建负载已禁用；删掉该日志可重新启用";
				}
				break;
			}
		}
	}

	private static string ResolvePath()
	{
		string text;
		try
		{
			text = MaxToolPaths.ResolveLogsDirectory();
		}
		catch
		{
			text = Path.GetTempPath();
		}
		Directory.CreateDirectory(text);
		return Path.Combine(text, "opencl-sentinel.log");
	}

	private static void Append(string line)
	{
		if (string.IsNullOrEmpty(_path))
		{
			return;
		}
		try
		{
			if (File.Exists(_path) && new FileInfo(_path).Length > 262144)
			{
				File.Delete(_path);
			}
			File.AppendAllText(_path, line + Environment.NewLine);
		}
		catch
		{
		}
	}
}
