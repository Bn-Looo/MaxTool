namespace MaxTool.Core.Scheduling;

public sealed record HybridCoreStatus(
	string Mode,
	bool HasSmallProcessorMaskOverride,
	string SmallProcessorMaskHex,
	int LogicalProcessorCount,
	string Note,
	string TopologyKind = "hybrid",
	bool Supported = true,
	int ClusterCount = 1,
	string OptionAutoLabel = "自动",
	string OptionPrimaryLabel = "优先大核",
	string OptionSecondaryLabel = "优先小核",
	string ActiveGameFallback = "");
