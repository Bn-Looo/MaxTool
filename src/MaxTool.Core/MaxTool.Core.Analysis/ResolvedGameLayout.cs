using MaxTool.Core.Models;

namespace MaxTool.Core.Analysis;

public sealed record ResolvedGameLayout(GameEngine Engine, string TargetRenderDirectory, string? MainExecutablePath, PeArchitecture Architecture, UpscalerCapabilities Upscalers, bool IsWritable);
