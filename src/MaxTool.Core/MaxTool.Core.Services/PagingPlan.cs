namespace MaxTool.Core.Services;

public sealed record PagingPlan(string[] Before, string[] After, string Revision, bool CanApply, string Message);
