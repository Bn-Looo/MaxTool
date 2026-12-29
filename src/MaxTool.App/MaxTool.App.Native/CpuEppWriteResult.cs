namespace MaxTool.App.Native;

public sealed record CpuEppWriteResult(bool Ok, int Epp, int AcReadBack, int DcReadBack, bool Applied, string? Message);
