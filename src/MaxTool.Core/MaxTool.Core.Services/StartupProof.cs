namespace MaxTool.Core.Services;

public sealed record StartupProof(bool Requested, bool? Registered, bool Verified, string Method, string Message);
