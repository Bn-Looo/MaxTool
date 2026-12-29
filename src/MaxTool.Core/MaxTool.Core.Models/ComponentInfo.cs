using System;

namespace MaxTool.Core.Models;

public sealed class ComponentInfo
{
	public ComponentSlot Slot { get; set; }

	public string Id => Slot.ToString();

	public string DisplayName { get; set; } = string.Empty;


	public string RepoSlug { get; set; } = string.Empty;


	public string Description { get; set; } = string.Empty;


	public string License { get; set; } = "MIT";


	public string Author { get; set; } = string.Empty;


	public string HomepageUrl { get; set; } = string.Empty;


	public bool IsInstalled { get; set; }

	public string? InstalledVersion { get; set; }

	public string? InstalledDirectory { get; set; }

	public DateTimeOffset? InstalledAtUtc { get; set; }

	public string? LatestVersion { get; set; }

	public string? ReleaseUrl { get; set; }

	public string? ReleaseNotes { get; set; }

	public ComponentReleaseAsset? LatestAsset { get; set; }

	public bool HasUpdate
	{
		get
		{
			if (IsInstalled && !string.IsNullOrWhiteSpace(LatestVersion))
			{
				return !string.Equals(InstalledVersion, LatestVersion, StringComparison.OrdinalIgnoreCase);
			}
			return false;
		}
	}
}
