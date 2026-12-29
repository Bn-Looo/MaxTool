namespace MaxTool.Core.Saves;

public sealed class SaveOperationResult
{
	public SaveRestorePreview? Preview { get; set; }

	public bool RestoreAllowed { get; set; }

	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public SaveBackupRecord? Backup { get; set; }

	public string? RestoredTo { get; set; }

	public int RemovedOld { get; set; }

	public bool Warning { get; set; }

	public string? WarningMessage { get; set; }
}
