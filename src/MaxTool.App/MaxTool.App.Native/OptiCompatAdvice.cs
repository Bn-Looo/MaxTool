using System.Collections.Generic;

namespace MaxTool.App.Native;

public sealed record OptiCompatAdvice(string Status, string ProxyDll, string FgInput, string Note, IReadOnlyList<OptiEvidenceItem> Checks, string NextStep);
