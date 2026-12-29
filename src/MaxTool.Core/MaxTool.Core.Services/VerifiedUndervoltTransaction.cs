using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

// A pure transaction; real transport is supplied by the daemon. No compensation
// is legal for a missing, different, or externally changed value.
public static class VerifiedUndervoltTransaction
{
    public static (bool Ok,string Message) Apply(IReadOnlyList<(int Domain,int Offset,string Name)> domains,Func<int,int?> read,Func<int,int,bool> write)
    {
        var prior=new Dictionary<int,int>();
        int? Read(int d){try{return read(d);}catch{return null;}}
        bool Write(int d,int value){try{return write(d,value);}catch{return false;}}
        bool Match(int? value,int expected)=>value.HasValue && (expected==0 ? value.Value==0 : Math.Abs((long)value.Value-expected)<=3);
        foreach(var d in domains)
        {
            int? prev=Read(d.Domain);
            if(!prev.HasValue || prev.Value < -150 || prev.Value>0 || !prior.TryAdd(d.Domain,prev.Value))
                return(false,$"Intel {d.Name} 原偏移无法安全确认，未写入");
        }
        var attempted=new List<(int Domain,int Offset,string Name,bool Accepted)>();
        string? failure=null;
        foreach(var d in domains)
        {
            if(!Match(Read(d.Domain),prior[d.Domain])){failure=$"{d.Name} 原值已变动";break;}
            if(Match(prior[d.Domain],d.Offset))continue;
            bool accepted=Write(d.Domain,d.Offset);
            attempted.Add((d.Domain,d.Offset,d.Name,accepted));
            if(!accepted){failure=$"{d.Name} 写入未确认";break;}
            if(!Match(Read(d.Domain),d.Offset)){failure=$"{d.Name} 读回未确认";break;}
        }
        if(failure==null)
        {
            foreach(var d in domains)
                if(!Match(Read(d.Domain),d.Offset)){failure=$"{d.Name} 最终回读未确认";break;}
        }
        if(failure==null)return(true,"全部域写入与回读确认");
        var unresolved=new List<string>();
        foreach(var d in attempted.AsEnumerable().Reverse())
        {
            int? current=Read(d.Domain);
            int original=prior[d.Domain];
            if(Match(current,original))continue;
            // Only a value matching our own request remains ours. Otherwise
            // don't overwrite another process/BIOS, or guess on missing readback.
            if(!d.Accepted || !Match(current,d.Offset) || !Write(d.Domain,original) || !Match(Read(d.Domain),original))
                unresolved.Add(d.Name);
        }
        return(false,unresolved.Count==0 ? $"{failure}；本次已变更域的原值均已确认恢复" :
            $"{failure}；以下域可能未恢复：{string.Join("、",unresolved)}，已停止后续写入，待人工核验");
    }
}
