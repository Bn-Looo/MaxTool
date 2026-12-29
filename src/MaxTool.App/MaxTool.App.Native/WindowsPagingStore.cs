using System;
using System.IO;
using System.Linq;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal sealed class WindowsPagingStore : IPagingStore, IDisposable
{
	internal const string MemoryKey = "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management";

	internal const string CommitSwitch = "--commit-pagefile-plan";

	private readonly RegistryKey key;

	public string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory) ?? "";

	public long FreeBytes => new DriveInfo(SystemDrive).AvailableFreeSpace;

	public WindowsPagingStore(bool write)
	{
		key = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", write) ?? throw new InvalidOperationException("Windows 内存设置不可读。");
	}

	public string[] Read()
	{
		string[]? obj = key.GetValue("PagingFiles", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string[];
		if (obj == null || key.GetValueKind("PagingFiles") != RegistryValueKind.MultiString)
		{
			throw new InvalidOperationException("现有分页设置缺失或类型不明；未覆盖。");
		}
		return obj;
	}

	public void Backup(string[] before)
	{
		string name = "MaxTool.PagingFiles.Before." + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff") + "." + Guid.NewGuid().ToString("N");
		key.SetValue(name, before, RegistryValueKind.MultiString);
		key.Flush();
		if (!(key.GetValue(name) is string[] first) || !first.SequenceEqual<string>(before, StringComparer.Ordinal))
		{
			throw new IOException("无法核对原设置备份，已放弃写入。");
		}
	}

	public void Write(string[] after)
	{
		key.SetValue("PagingFiles", after, RegistryValueKind.MultiString);
		key.Flush();
	}

	public void Dispose()
	{
		key.Dispose();
	}

	public static int RunCommit(string revision)
	{
		if (revision.Length != 64 || !revision.All(Uri.IsHexDigit))
		{
			return 2;
		}
		try
		{
			using WindowsPagingStore store = new WindowsPagingStore(write: true);
			return PagingFileChange.Commit(store, revision);
		}
		catch
		{
			return 4;
		}
	}
}
