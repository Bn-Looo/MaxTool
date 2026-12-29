namespace MaxTool.Core.Models;

public sealed class GameEntry
{
	public string Id { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public GamePlatform Platform { get; set; }

	public string InstallDirectory { get; set; } = string.Empty;


	public string TargetRenderDirectory { get; set; } = string.Empty;


	public string? MainExecutablePath { get; set; }

	public string? LaunchExecutablePath { get; set; }

	public string? LaunchUri { get; set; }

	public string? CoverImageUrl { get; set; }

	public string? HeroImageUrl { get; set; }

	public string? HeroBlurImageUrl { get; set; }

	public string? LogoImageUrl { get; set; }

	public GameEngine Engine { get; set; }

	public PeArchitecture Architecture { get; set; }

	public UpscalerCapabilities NativeUpscalers { get; set; } = new UpscalerCapabilities();


	public AntiCheatInfo AntiCheat { get; set; } = new AntiCheatInfo();


	public InjectionStatus Injection { get; set; } = new InjectionStatus();


	public bool IsWritable { get; set; } = true;


	public bool AutoInjectExcluded { get; set; }

	public bool IsCurrentlyRunning { get; set; }

	public int? RunningPid { get; set; }
}
