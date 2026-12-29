using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MaxTool.TaskMgr.Core.Models;

namespace MaxTool.App.TaskMgr;

/// <summary>
/// 提取并持久化缓存 Windows 真实 EXE 程序图标为高清 PNG（无内嵌图标的系统进程跳过提取，交由前端双主题矢量 SVG 渲染；严格 DestroyIcon 防 GDI 句柄泄漏）。
/// </summary>
public sealed class TaskMgrProcessIconCache
{
	private const uint SHGFI_ICON = 0x000000100;
	private const uint SHGFI_LARGEICON = 0x000000000;
	private const int MaxNewExtractsPerBatch = 22;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHFILEINFO
	{
		public IntPtr hIcon;
		public int iIcon;
		public uint dwAttributes;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string szDisplayName;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
		public string szTypeName;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr SHGetFileInfoW(
		string pszPath,
		uint dwFileAttributes,
		ref SHFILEINFO psfi,
		uint cbFileInfo,
		uint uFlags);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern uint ExtractIconExW(
		string lpszFile,
		int nIconIndex,
		IntPtr[]? phiconLarge,
		IntPtr[]? phiconSmall,
		uint nIcons);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern uint PrivateExtractIconsW(
		string szFileName,
		int nIconIndex,
		int cxIcon,
		int cyIcon,
		IntPtr[] phicon,
		uint[] piconid,
		uint nIcons,
		uint flags);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DestroyIcon(IntPtr hIcon);

	private readonly string _cacheDir;
	private readonly ConcurrentDictionary<string, string> _urlByPath = new(StringComparer.OrdinalIgnoreCase);

	public string CacheDir => _cacheDir;

	public TaskMgrProcessIconCache()
	{
		string baseDir = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"MaxToolTaskMgr");
		_cacheDir = Path.Combine(baseDir, "icon-cache-v2");
		Directory.CreateDirectory(_cacheDir);

		try
		{
			string legacyDir = Path.Combine(baseDir, "icon-cache");
			if (Directory.Exists(legacyDir))
			{
				Directory.Delete(legacyDir, true);
			}
		}
		catch
		{
		}
	}

	public void PopulateProcesses(List<ProcessEntryDto> processes)
	{
		int extracted = 0;
		foreach (ProcessEntryDto p in processes)
		{
			if (string.IsNullOrEmpty(p.Path)) continue;
			string url = GetOrExtractUrl(p.Path, allowExtract: extracted < MaxNewExtractsPerBatch, out bool didExtract);
			if (didExtract) extracted++;
			p.IconUrl = url;
		}
	}

	public void PopulateStartup(List<StartupItemDto> items)
	{
		foreach (StartupItemDto it in items)
		{
			if (string.IsNullOrEmpty(it.FilePath)) continue;
			it.IconUrl = GetOrExtractUrl(it.FilePath, allowExtract: true, out _);
		}
	}

	public string GetOrExtractUrl(string filePath, bool allowExtract, out bool didExtract)
	{
		didExtract = false;
		if (string.IsNullOrWhiteSpace(filePath)) return string.Empty;
		if (_urlByPath.TryGetValue(filePath, out string? cached)) return cached;

		string fileName = Path.GetFileName(filePath);
		if (IsSystemVectorPreferredExe(fileName))
		{
			_urlByPath[filePath] = string.Empty;
			return string.Empty;
		}

		string hash = ComputePathHash(filePath);
		string pngName = hash + ".png";
		string pngPath = Path.Combine(_cacheDir, pngName);
		string url = "https://taskmgr-icons.local/" + pngName;

		if (File.Exists(pngPath))
		{
			_urlByPath[filePath] = url;
			return url;
		}

		if (!allowExtract || !File.Exists(filePath))
		{
			return string.Empty;
		}

		didExtract = true;
		if (HasEmbeddedIcon(filePath) && TryExtractPng(filePath, pngPath))
		{
			_urlByPath[filePath] = url;
			return url;
		}

		_urlByPath[filePath] = string.Empty;
		return string.Empty;
	}

	private static bool IsSystemVectorPreferredExe(string fileName)
	{
		if (string.IsNullOrEmpty(fileName)) return false;
		return fileName.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("smss.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("wininit.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("services.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("lsass.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("winlogon.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("fontdrvhost.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("sihost.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("taskhostw.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("RuntimeBroker.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("dllhost.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("audiodg.exe", StringComparison.OrdinalIgnoreCase)
			|| fileName.Equals("WmiPrvSE.exe", StringComparison.OrdinalIgnoreCase);
	}

	private static bool HasEmbeddedIcon(string exePath)
	{
		try
		{
			uint count = ExtractIconExW(exePath, -1, null, null, 0);
			return count > 0 && count != uint.MaxValue;
		}
		catch
		{
			return false;
		}
	}

	private static bool TryExtractPng(string exePath, string destPng)
	{
		IntPtr[] hIcons = new IntPtr[1];
		uint[] ids = new uint[1];
		uint extracted = PrivateExtractIconsW(exePath, 0, 32, 32, hIcons, ids, 1, 0);
		if (extracted >= 1 && hIcons[0] != IntPtr.Zero)
		{
			try
			{
				using Icon icon = Icon.FromHandle(hIcons[0]);
				using Bitmap bmp = icon.ToBitmap();
				bmp.Save(destPng, ImageFormat.Png);
				return true;
			}
			catch
			{
			}
			finally
			{
				DestroyIcon(hIcons[0]);
			}
		}

		SHFILEINFO shfi = default;
		IntPtr ok = SHGetFileInfoW(exePath, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
		if (ok == IntPtr.Zero || shfi.hIcon == IntPtr.Zero) return false;

		try
		{
			using Icon icon = Icon.FromHandle(shfi.hIcon);
			using Bitmap bmp = icon.ToBitmap();
			bmp.Save(destPng, ImageFormat.Png);
			return true;
		}
		catch
		{
			return false;
		}
		finally
		{
			DestroyIcon(shfi.hIcon);
		}
	}

	private static string ComputePathHash(string path)
	{
		byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(path.Trim().ToLowerInvariant()));
		return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
	}
}
