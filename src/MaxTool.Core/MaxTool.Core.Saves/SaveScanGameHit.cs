using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveScanGameHit
{
	public string GameId { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public string InstallDirectory { get; set; } = string.Empty;


	public List<SavePathCandidate> Candidates { get; set; } = new List<SavePathCandidate>();


	public string BestSource { get; set; } = string.Empty;

}
