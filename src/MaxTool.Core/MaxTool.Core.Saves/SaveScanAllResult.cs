using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveScanAllResult
{
	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public int ScannedGames { get; set; }

	public int AlreadyConfigured { get; set; }

	public int HitGames { get; set; }

	public int HitPaths { get; set; }

	public int ReverseHits { get; set; }

	public long ElapsedMs { get; set; }

	public List<SaveScanGameHit> Games { get; set; } = new List<SaveScanGameHit>();

}
