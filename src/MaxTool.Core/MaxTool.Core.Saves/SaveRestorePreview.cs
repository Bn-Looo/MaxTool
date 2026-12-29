using System;

namespace MaxTool.Core.Saves;

public sealed record SaveRestorePreview(
	string Token,
	DateTimeOffset BackupCreatedAt,
	int OverwriteCount,
	int NewerThanBackupCount,
	int NewFileCount,
	int UnchangedCount,
	int SidecarRemovalCount,
	System.Collections.Generic.IReadOnlyList<string>? TargetRoots = null,
	System.Collections.Generic.IReadOnlyList<string>? SampleFiles = null,
	System.Collections.Generic.IReadOnlyList<string>? RootMappings = null,
	System.Collections.Generic.IReadOnlyList<string>? SampleTargetPaths = null);
