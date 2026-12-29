using System;
using System.Runtime.InteropServices;

namespace MaxTool.Core.Services;

public sealed class Win32PowerSchemeBackend : IPowerSchemeBackend
{
	public Guid GetActiveScheme()
	{
		nint activeGuid;
		uint num = QueryActivePlan(0, out activeGuid);
		if (num != 0 || activeGuid == 0)
		{
			throw new InvalidOperationException($"无法读取当前 Windows 电源方案 (错误码 {num})。");
		}
		try
		{
			return Marshal.PtrToStructure<Guid>(activeGuid);
		}
		finally
		{
			FreeNativeBlock(activeGuid);
		}
	}

	public bool TryReadAcDcValues(Guid scheme, Guid subGroup, Guid setting, out uint acValue, out uint dcValue)
	{
		uint num = QueryAcIndex(0, ref scheme, ref subGroup, ref setting, out acValue);
		uint num2 = QueryDcIndex(0, ref scheme, ref subGroup, ref setting, out dcValue);
		if (num == 0 && num2 == 0)
		{
			return true;
		}
		acValue = 0u;
		dcValue = 0u;
		return false;
	}

	public bool TryWriteAcDcValues(Guid scheme, Guid subGroup, Guid setting, uint acValue, uint dcValue)
	{
		// Read both slots first. Do not rewrite the untouched AC or DC slot.
		if (!TryReadAcDcValues(scheme, subGroup, setting, out uint actualAc, out uint actualDc))
		{
			return false;
		}
		bool acOk = actualAc == acValue || SetAcIndex(0, ref scheme, ref subGroup, ref setting, acValue) == 0;
		bool dcOk = actualDc == dcValue || SetDcIndex(0, ref scheme, ref subGroup, ref setting, dcValue) == 0;
		return acOk && dcOk;
	}

	public bool ActivateScheme(Guid scheme)
	{
		return ActivatePlanHandle(0, ref scheme) == 0;
	}

	public bool TryGetOverlayScheme(out Guid overlayScheme)
	{
		try
		{
			return QueryOverlayPlan(out overlayScheme) == 0;
		}
		catch
		{
			overlayScheme = Guid.Empty;
			return false;
		}
	}

	public bool TrySetOverlayScheme(Guid overlayScheme)
	{
		try
		{
			return SetOverlayPlan(ref overlayScheme) == 0;
		}
		catch
		{
			return false;
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "LocalFree")]
	private static extern nint FreeNativeBlock(nint handle);

	[DllImport("powrprof.dll", EntryPoint = "PowerGetActiveScheme")]
	private static extern uint QueryActivePlan(nint rootKey, out nint activeGuid);

	[DllImport("powrprof.dll", EntryPoint = "PowerGetEffectiveOverlayScheme")]
	private static extern uint QueryOverlayPlan(out Guid overlayGuid);

	[DllImport("powrprof.dll", EntryPoint = "PowerSetActiveOverlayScheme")]
	private static extern uint SetOverlayPlan([In] ref Guid overlayGuid);

	[DllImport("powrprof.dll", EntryPoint = "PowerReadACValueIndex")]
	private static extern uint QueryAcIndex(nint rootKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint value);

	[DllImport("powrprof.dll", EntryPoint = "PowerReadDCValueIndex")]
	private static extern uint QueryDcIndex(nint rootKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint value);

	[DllImport("powrprof.dll", EntryPoint = "PowerWriteACValueIndex")]
	private static extern uint SetAcIndex(nint rootKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, uint value);

	[DllImport("powrprof.dll", EntryPoint = "PowerWriteDCValueIndex")]
	private static extern uint SetDcIndex(nint rootKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, uint value);

	[DllImport("powrprof.dll", EntryPoint = "PowerSetActiveScheme")]
	private static extern uint ActivatePlanHandle(nint rootKey, ref Guid schemeGuid);
}
