using System;
using System.Linq;

namespace MaxTool.Core.Process;

// One lease belongs to one process incarnation. Each field is owned independently.
public sealed class IsolatedProcessRecord
{
	public int Pid { get; init; }
	public string ProcessName { get; init; } = string.Empty;
	public long CreationTime { get; init; }
	public bool EcoQosApplied { get; private set; }
	public bool CpuSetsApplied { get; private set; }
	public bool HasOwnedFields => EcoQosApplied || CpuSetsApplied;
	private (uint Control, uint State) _originalEco;
	private uint[] _originalCpu = Array.Empty<uint>(), _appliedCpu = Array.Empty<uint>();
	private bool _releasedExternally;

	public enum RestoreOutcome { Pending, Restored, Released }

	// Functions bind to one pinned process handle. Unknown original values are never overwritten.
	public void ApplyFields(uint[] requested, Func<(uint Control, uint State)?> readEco,
		Func<uint, uint, bool> writeEco, Func<uint[]?> readCpu, Func<uint[], bool> writeCpu)
	{
		if (CreationTime <= 0 || HasOwnedFields) return;
		var eco = readEco();
		if (eco is { } old && ((old.Control & old.State & 1u) == 0))
		{
			_originalEco = old;
			EcoQosApplied = writeEco(old.Control | 1u, old.State | 1u);
		}
		if (requested.Length == 0) return;
		var orig = readCpu();
		if (orig == null) return;
		var desired = requested.Distinct().OrderBy(x => x).ToArray();
		if (SameSets(orig, desired)) return;
		_originalCpu = (uint[])orig.Clone();
		_appliedCpu = desired;
		CpuSetsApplied = writeCpu(desired);
	}

	public RestoreOutcome RestoreFields(long observedCreation, Func<(uint Control, uint State)?> readEco,
		Func<uint, uint, bool> writeEco, Func<uint[]?> readCpu, Func<uint[], bool> writeCpu)
	{
		if (observedCreation <= 0) return RestoreOutcome.Pending;
		if (observedCreation != CreationTime) return RestoreOutcome.Released;
		if (EcoQosApplied && readEco() is { } live)
		{
			if (SameEco(live, _originalEco)) EcoQosApplied = false;
			else if ((live.Control & live.State & 1u) == 0)
			{ EcoQosApplied = false; _releasedExternally = true; }
			else if (writeEco((live.Control & ~1u) | (_originalEco.Control & 1u),
				(live.State & ~1u) | (_originalEco.State & 1u)) &&
				readEco() is { } restored && SameEco(restored, _originalEco)) EcoQosApplied = false;
		}
		if (CpuSetsApplied && readCpu() is { } sets)
		{
			if (SameSets(sets, _originalCpu)) CpuSetsApplied = false;
			else if (!SameSets(sets, _appliedCpu)) { CpuSetsApplied = false; _releasedExternally = true; }
			else if (writeCpu(_originalCpu) && readCpu() is { } restored && SameSets(restored, _originalCpu)) CpuSetsApplied = false;
		}
		if (HasOwnedFields) return RestoreOutcome.Pending;
		return _releasedExternally ? RestoreOutcome.Released : RestoreOutcome.Restored;
	}

	private static bool SameSets(uint[] a, uint[] b) => a.Length == b.Length && a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x));
	private static bool SameEco((uint Control, uint State) a, (uint Control, uint State) b) =>
		(a.Control & 1u) == (b.Control & 1u) && ((a.Control & 1u) == 0 || (a.State & 1u) == (b.State & 1u));
}
