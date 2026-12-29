using System;

namespace MaxTool.Core.Services;

public static class AmdSmuFamilyRouter
{
	public static AmdCpuCodeName ParseCodeName(long rawCodeName)
	{
		if (rawCodeName >= 0 && rawCodeName <= 38 && Enum.IsDefined(typeof(AmdCpuCodeName), (int)rawCodeName))
		{
			return (AmdCpuCodeName)rawCodeName;
		}
		return AmdCpuCodeName.Unknown;
	}

	public static AmdSmuFamily ResolveFamily(AmdCpuCodeName codeName)
	{
		switch (codeName)
		{
		case AmdCpuCodeName.Colfax:
		case AmdCpuCodeName.Threadripper:
		case AmdCpuCodeName.SummitRidge:
		case AmdCpuCodeName.PinnacleRidge:
		case AmdCpuCodeName.Naples:
			return AmdSmuFamily.Zen1Desktop;
		case AmdCpuCodeName.Picasso:
		case AmdCpuCodeName.RavenRidge:
		case AmdCpuCodeName.RavenRidge2:
		case AmdCpuCodeName.Dali:
		case AmdCpuCodeName.FireFlight:
			return AmdSmuFamily.Raven;
		case AmdCpuCodeName.Renoir:
		case AmdCpuCodeName.Cezanne:
		case AmdCpuCodeName.Lucienne:
			return AmdSmuFamily.Renoir;
		case AmdCpuCodeName.Matisse:
		case AmdCpuCodeName.CastlePeak:
		case AmdCpuCodeName.Vermeer:
		case AmdCpuCodeName.Milan:
		case AmdCpuCodeName.Rome:
		case AmdCpuCodeName.Chagall:
			return AmdSmuFamily.Matisse;
		case AmdCpuCodeName.Rembrandt:
		case AmdCpuCodeName.Vangogh:
		case AmdCpuCodeName.Phoenix:
		case AmdCpuCodeName.Phoenix2:
		case AmdCpuCodeName.Mendocino:
		case AmdCpuCodeName.Mero:
		case AmdCpuCodeName.HawkPoint:
			return AmdSmuFamily.Mobile;
		case AmdCpuCodeName.Raphael:
		case AmdCpuCodeName.GraniteRidge:
		case AmdCpuCodeName.Genoa:
		case AmdCpuCodeName.StormPeak:
		case AmdCpuCodeName.DragonRange:
		case AmdCpuCodeName.Turin:
		case AmdCpuCodeName.TurinD:
		case AmdCpuCodeName.Bergamo:
			return AmdSmuFamily.Raphael;
		case AmdCpuCodeName.StrixPoint:
		case AmdCpuCodeName.KrackanPoint:
		case AmdCpuCodeName.KrackanPoint2:
			return AmdSmuFamily.StrixPoint;
		case AmdCpuCodeName.ShimadaPeak:
			return AmdSmuFamily.ShimadaPeak;
		case AmdCpuCodeName.StrixHalo:
			return AmdSmuFamily.StrixHalo;
		default:
			return AmdSmuFamily.Unknown;
		}
	}

	public static AmdSmuMailboxProfile ResolveProfile(AmdCpuCodeName codeName)
	{
		AmdSmuFamily amdSmuFamily = ResolveFamily(codeName);
		return amdSmuFamily switch
		{
			AmdSmuFamily.Zen1Desktop => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932840u, 61932900u, 61932952u, 61932828u, 61932904u, 61932944u, 26u, 27u, 28u, 29u, 0u, 0u, SupportsGfxClockLock: false), 
			AmdSmuFamily.Raven => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932840u, 61932900u, 61933976u, 61934112u, 61934208u, 61934216u, 26u, 27u, 28u, 29u, 0u, 0u, SupportsGfxClockLock: false), 
			AmdSmuFamily.Renoir => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932840u, 61932900u, 61933976u, 61934112u, 61934208u, 61934216u, 20u, 21u, 22u, 23u, (codeName == AmdCpuCodeName.Cezanne) ? 33u : 35u, 137u, SupportsGfxClockLock: true), 
			AmdSmuFamily.Matisse => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932848u, 61932924u, 61934020u, 61932836u, 61932912u, 61934144u, 83u, 62u, 95u, 0u, 0u, 0u, SupportsGfxClockLock: false), 
			AmdSmuFamily.Mobile => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932840u, 61932920u, 61933976u, 61934112u, 61934208u, 61934216u, 20u, 21u, 22u, 23u, 35u, 137u, SupportsGfxClockLock: true), 
			AmdSmuFamily.Raphael => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932848u, 61932924u, 61934020u, 61932836u, 61932912u, 61934144u, 79u, 62u, 95u, 96u, 0u, 0u, SupportsGfxClockLock: false), 
			AmdSmuFamily.StrixPoint => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61933864u, 61933944u, 61933976u, 61934112u, 61934208u, 61934216u, 20u, 21u, 22u, 23u, 35u, 137u, SupportsGfxClockLock: true), 
			AmdSmuFamily.ShimadaPeak => new AmdSmuMailboxProfile(codeName, amdSmuFamily, 61932848u, 61932924u, 61934020u, 61933860u, 61933936u, 61934144u, 79u, 62u, 95u, 96u, 0u, 0u, SupportsGfxClockLock: false), 
			AmdSmuFamily.StrixHalo => new AmdSmuMailboxProfile(codeName, AmdSmuFamily.StrixHalo, 61933864u, 61933944u, 61933976u, 61934112u, 61934208u, 61934216u, 20u, 21u, 22u, 23u, 35u, 0u, SupportsGfxClockLock: false),
			_ => new AmdSmuMailboxProfile(AmdCpuCodeName.Unknown, AmdSmuFamily.Unknown, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, SupportsGfxClockLock: false),
		};
	}

	public static string FormatFamilyLabel(AmdSmuMailboxProfile profile)
	{
		return $"{profile.Family} ({profile.CodeName})";
	}

	public static AmdCoMailboxSpec ResolveCoSpec(AmdCpuCodeName codeName)
	{
		switch (codeName)
		{
		case AmdCpuCodeName.StrixHalo:
			return new AmdCoMailboxSpec(SupportsCo: true, UseMp1: true, 76u, 75u, 0u, 20, 28, 1048575u, "Strix Halo MP1 CO");
		case AmdCpuCodeName.Rembrandt:
		case AmdCpuCodeName.Phoenix:
		case AmdCpuCodeName.Phoenix2:
		case AmdCpuCodeName.HawkPoint:
		case AmdCpuCodeName.StrixPoint:
		case AmdCpuCodeName.KrackanPoint:
		case AmdCpuCodeName.KrackanPoint2:
			return new AmdCoMailboxSpec(SupportsCo: true, UseMp1: true, 76u, 75u, 0u, 20, 0, 1048575u, "APU MP1 CO");
		case AmdCpuCodeName.Cezanne:
			return new AmdCoMailboxSpec(SupportsCo: true, UseMp1: true, 85u, 84u, 0u, 20, 0, 1048575u, "Cezanne MP1 CO");
		case AmdCpuCodeName.Vermeer:
			return new AmdCoMailboxSpec(SupportsCo: true, UseMp1: false, 11u, 7u, 0u, 20, 0, 65535u, "Vermeer PSMU CO");
		case AmdCpuCodeName.Raphael:
		case AmdCpuCodeName.GraniteRidge:
		case AmdCpuCodeName.DragonRange:
		case AmdCpuCodeName.ShimadaPeak:
			return new AmdCoMailboxSpec(SupportsCo: true, UseMp1: false, 7u, 6u, 0u, 20, 0, 65535u, "Zen4/5 PSMU CO");
		default:
			return new AmdCoMailboxSpec(SupportsCo: false, UseMp1: true, 0u, 0u, 0u, 20, 0, 65535u, "当前代号未开放 CO 映射");
		}
	}

	public static uint EncodeAmdAllCoreCoArg(AmdCoMailboxSpec spec, int offset)
	{
		return (uint)Math.Clamp(offset, -50, 0) & spec.ValueMask;
	}

	public static uint EncodeAmdPerCoreCoArg(AmdCoMailboxSpec spec, int coreIndex, int offset)
	{
		int num = Math.Clamp(offset, -50, 0);
		int num2 = (Math.Clamp(coreIndex, 0, 63) & 0x3F) << spec.CoreIndexShift;
		uint num3 = (uint)num & spec.ValueMask;
		return (uint)num2 | num3;
	}

	public static ulong EncodeIntelMsr150Read(int plane)
	{
		ulong num = (ulong)(int)((uint)plane & 0xFFu);
		return 0x8000000000000000uL | (num << 40) | 0x1000000000uL;
	}

	public static ulong EncodeIntelMsr150Write(int plane, int mv)
	{
		int num = (int)Math.Round((double)Math.Clamp(mv, -150, 0) * 1.024, MidpointRounding.AwayFromZero) & 0x7FF;
		ulong num2 = (ulong)(int)((uint)plane & 0xFFu);
		ulong num3 = (uint)(num << 21);
		return 0x8000000000000000uL | (num2 << 40) | 0x1100000000uL | num3;
	}

	public static int DecodeIntelMsr150Mv(ulong raw)
	{
		uint num = (uint)((raw >> 21) & 0x7FF);
		return (int)Math.Round((double)(((num & 0x400u) != 0) ? ((int)num | -2048) : ((int)num)) / 1.024, MidpointRounding.AwayFromZero);
	}
}
