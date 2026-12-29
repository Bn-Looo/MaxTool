using System;
using System.IO;
using System.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace MaxTool.Core.Components;

public static class ArchiveExtractor
{
	private const int MaxWrapperDepth = 3;

	private static readonly string[] PayloadFileNames = new string[5] { "OptiScaler.dll", "nvngx.dll", "OptiPatcher.asi", "fakenvapi.dll", "nvapi64.dll" };

	public static string ExtractToCleanDirectory(string archivePath, string destinationDirectory)
	{
		string fullPath = Path.GetFullPath(destinationDirectory);
		if (Directory.Exists(fullPath))
		{
			Directory.Delete(fullPath, recursive: true);
		}
		Directory.CreateDirectory(fullPath);
		string text;
		if (!fullPath.EndsWith(Path.DirectorySeparatorChar))
		{
			ReadOnlySpan<char> readOnlySpan = fullPath;
			char reference = Path.DirectorySeparatorChar;
			text = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		}
		else
		{
			text = fullPath;
		}
		string fence = text;
		using (IArchive archive = ArchiveFactory.OpenArchive(archivePath))
		{
			if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
			{
				UnpackSequentially(archive, fullPath, fence);
			}
			else
			{
				UnpackRandomAccess(archive, fullPath, fence);
			}
		}
		return ResolvePayloadRoot(fullPath);
	}

	private static void UnpackRandomAccess(IArchive bundle, string root, string fence)
	{
		foreach (IArchiveEntry entry in bundle.Entries)
		{
			string? key = entry.Key;
			if (!string.IsNullOrWhiteSpace(key) && !entry.IsDirectory)
			{
				entry.WriteToFile(ResolveInside(root, fence, key), EntryOptions());
			}
		}
	}

	private static void UnpackSequentially(IArchive bundle, string root, string fence)
	{
		using IReader reader = bundle.ExtractAllEntries();
		while (reader.MoveToNextEntry())
		{
			IEntry entry = reader.Entry;
			string? key = entry.Key;
			if (!string.IsNullOrWhiteSpace(key) && !entry.IsDirectory)
			{
				reader.WriteEntryToFile(ResolveInside(root, fence, key), EntryOptions());
			}
		}
	}

	private static ExtractionOptions EntryOptions()
	{
		return new ExtractionOptions
		{
			ExtractFullPath = false,
			Overwrite = true
		};
	}

	private static string ResolveInside(string root, string fence, string entryName)
	{
		string text = entryName.Replace('/', Path.DirectorySeparatorChar);
		text = text.TrimStart(Path.DirectorySeparatorChar);
		string fullPath = Path.GetFullPath(Path.Combine(root, text));
		if (!fullPath.StartsWith(fence, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("条目路径越出目标目录：" + entryName);
		}
		string? directoryName = Path.GetDirectoryName(fullPath);
		if (!string.IsNullOrEmpty(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		return fullPath;
	}

	public static string ResolvePayloadRoot(string directory)
	{
		for (int i = 0; i < 3; i++)
		{
			string[] files = Directory.GetFiles(directory);
			if (ContainsTaggedPayload(files))
			{
				return directory;
			}
			string[] directories = Directory.GetDirectories(directory);
			if (files.Length == 0 && directories.Length == 1)
			{
				directory = directories[0];
				continue;
			}
			return directories.FirstOrDefault((string dir) => ContainsTaggedPayload(Directory.GetFiles(dir))) ?? directory;
		}
		return directory;
	}

	private static bool ContainsTaggedPayload(string[] files)
	{
		return files.Any(delegate(string file)
		{
			string file2 = file;
			return PayloadFileNames.Any((string name) => string.Equals(Path.GetFileName(file2), name, StringComparison.OrdinalIgnoreCase));
		});
	}
}
