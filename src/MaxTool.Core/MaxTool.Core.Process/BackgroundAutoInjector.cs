using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Config;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;

namespace MaxTool.Core.Process;

public sealed class BackgroundAutoInjector
{
	private readonly InjectionEngine _engine;

	public BackgroundAutoInjector(InjectionEngine engine)
	{
		_engine = engine;
	}

	public async Task<IReadOnlyList<AutoInjectionEvent>> RunPassAsync(IReadOnlyList<GameEntry> games, AppSettings options, CancellationToken cancellation = default(CancellationToken))
	{
		return await RunPassAsync(games, options, null, cancellation).ConfigureAwait(continueOnCapturedContext: false);
	}

	public async Task<IReadOnlyList<AutoInjectionEvent>> RunPassAsync(IReadOnlyList<GameEntry> games, AppSettings options, Func<GameEntry, GameDefaultRecommendation>? recommender, CancellationToken cancellation = default(CancellationToken))
	{
		AppSettings options2 = options;
		List<AutoInjectionEvent> outcomes = new List<AutoInjectionEvent>();
		if (!options2.BackgroundAutoInjectEnabled)
		{
			return outcomes;
		}
		InjectionPreset preset = PresetCatalog.GetById(options2.DefaultPresetId);
		foreach (GameEntry game in games)
		{
			cancellation.ThrowIfCancellationRequested();
			if (!IsEligibleForAutoPreInject(game, options2))
			{
				continue;
			}
			if (recommender != null)
			{
				GameDefaultRecommendation gameDefaultRecommendation = recommender(game);
				if (!string.Equals(gameDefaultRecommendation.Mode, "window_fg", StringComparison.OrdinalIgnoreCase))
				{
					List<AutoInjectionEvent> list = outcomes;
					list.Add(await InjectOneAsync(game, gameDefaultRecommendation.Config, gameDefaultRecommendation.PresetId, cancellation).ConfigureAwait(continueOnCapturedContext: false));
				}
			}
			else
			{
				List<AutoInjectionEvent> list = outcomes;
				list.Add(await InjectOneAsync(game, preset.Config, preset.Id, cancellation).ConfigureAwait(continueOnCapturedContext: false));
			}
		}
		return outcomes;
		async Task<AutoInjectionEvent> InjectOneAsync(GameEntry entry, OptiScalerConfig config, string presetId, CancellationToken token)
		{
			InjectionResult injectionResult = await _engine.InjectAsync(entry, config, options2.ActiveOptiScalerSlot, presetId, allowAntiCheatOverride: false, token).ConfigureAwait(continueOnCapturedContext: false);
			return new AutoInjectionEvent(entry.Id, entry.Title, injectionResult.Success, injectionResult.Message);
		}
	}

	public static bool IsEligibleForAutoPreInject(GameEntry entry, AppSettings options)
	{
		if (!IsIdleAndWritable(entry) || IsBlockedHardwareOrAntiCheat(entry) || IsExcluded(entry, options))
		{
			return false;
		}
		UpscalerCapabilities nativeUpscalers = entry.NativeUpscalers;
		if (!nativeUpscalers.HasDlss && !nativeUpscalers.HasXeSs && !nativeUpscalers.HasFsr)
		{
			return nativeUpscalers.HasStreamline;
		}
		return true;
	}

	private static bool IsIdleAndWritable(GameEntry entry)
	{
		if (entry.Injection.IsInjected || entry.IsCurrentlyRunning)
		{
			return false;
		}
		return entry.IsWritable;
	}

	private static bool IsBlockedHardwareOrAntiCheat(GameEntry entry)
	{
		if (entry.Architecture != PeArchitecture.X86)
		{
			return entry.AntiCheat.HasAntiCheat;
		}
		return true;
	}

	private static bool IsExcluded(GameEntry entry, AppSettings options)
	{
		if (!entry.AutoInjectExcluded)
		{
			return options.ExcludedGameIds.Contains<string>(entry.Id, StringComparer.OrdinalIgnoreCase);
		}
		return true;
	}
}
