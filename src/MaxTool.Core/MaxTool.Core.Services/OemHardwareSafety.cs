using System;

namespace MaxTool.Core.Services;

public static class OemHardwareSafety
{
    public static bool VerifyFanChannels(ushort enableA,ushort enableB,ushort pwmA,ushort pwmB,byte enableValue,byte target,
        Func<ushort,(bool Ok,byte Value)> read)
    {
        bool Match(ushort address,byte expected)
        {
            var result=read(address);
            return result.Ok && result.Value==expected;
        }
        return Match(enableA,enableValue) && (enableB==0 || Match(enableB,enableValue)) &&
            Match(pwmA,target) && (pwmB==0 || Match(pwmB,target));
    }
    public static bool AsusDevsAcknowledged(byte[]? response)=>response is {Length:>=4} && BitConverter.ToInt32(response,0)==1;
    public static bool AsusModeReadback(int raw,int presenceBit,int expected)=>raw>=0 && (raw&presenceBit)!=0 && (raw&0xffff)==expected;
    public static bool LenovoAcknowledged(bool instanceExists,bool hasReturnValue,object? value)
    {
        if(!instanceExists)return false;
        if(!hasReturnValue)return true; // provider void method: transport acknowledgment only
        try{return value!=null && Convert.ToInt64(value)==0;}catch{return false;}
    }
    public static bool ShouldReprobeAsus(bool disposed,bool available,bool probed,long now,long lastProbe)
        =>!disposed && !available && (!probed || now<lastProbe || now-lastProbe>=10000);
    public static int? ActualDuty(bool oemAcknowledgement,int? measured)=>oemAcknowledgement?null:measured;

    public static bool ReachTemporaryServiceState<T>(Func<T> read,T desired,Action request,Action wait) where T:struct
    {
        try
        {
            if(read().Equals(desired))return true;
            request();wait();return read().Equals(desired);
        }
        catch{return false;}
    }

    // A bounded fan temperature sample may only target an internal PCI device.
    public static bool HasKnownRemovalPolicy(uint? policy)=>policy is 1u or 2u or 3u;
    public static bool IsInternalDisplay(uint? policy)=>policy==1u;
    public static bool OtherDisplayScopeSafe(uint? policy,bool integratedProven)=>
        HasKnownRemovalPolicy(policy) && (!IsInternalDisplay(policy) || integratedProven);
    public static bool ResetVerified(bool accepted,bool verified)=>accepted && verified;
}
