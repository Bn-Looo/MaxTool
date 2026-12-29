using System;
using System.Linq;
using System.Runtime.InteropServices;
using MaxTool.TaskMgr.Core.Native;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

// Native Windows DXCore IsIntegrated by the same PCI-to-LUID identity; no
// graphics device/context creation. APIs and ABI from Windows SDK dxcore_interface.h.
internal static class FanIntegratedGpuProof
{
    [DllImport("dxcore.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DXCoreCreateAdapterFactory(ref Guid iid,out nint factory);
    internal static string? CaptureOtherTopology()
    {
        var pnp=NvidiaDriverControl.ReadOtherFanDisplayTargets();
        if(!pnp.Complete || pnp.Targets.Any(t=>!OemHardwareSafety.HasKnownRemovalPolicy(t.RemovalPolicy))) return null;
        var onboard=pnp.Targets.Where(t=>OemHardwareSafety.IsInternalDisplay(t.RemovalPolicy)).ToArray();
        if(onboard.Length!=0)
        {
            var dxgi=Win32Native.QueryDxgiAdapters().Where(x=>!x.IsSoftware && x.LuidKey!=0).ToArray();
            foreach(var t in onboard)
            {
                if(!t.Ready || t.Bus is not uint bus || t.Address is not uint address) return null;
                var expected=new DgpuPciAddress(bus,address>>16,address&0xffffu);
                if(!expected.IsValid) return null;
                var matches=dxgi.Where(x=>x.VendorId==t.Vendor && DgpuPciAdapterResolver.TryRead(x.LuidKey)==expected).ToArray();
                if(!OemHardwareSafety.OtherDisplayScopeSafe(t.RemovalPolicy,matches.Length==1 && IsIntegrated(matches[0].LuidKey))) return null;
            }
        }
        return string.Join(";",pnp.Targets.Select(x=>$"{x.DevInst}:{x.Vendor}:{x.RemovalPolicy}:{x.Bus}:{x.Address}:{x.Ready}").OrderBy(x=>x,StringComparer.Ordinal));
    }

    private static unsafe bool IsIntegrated(ulong luid)
    {
        if(luid==0) return false;
        nint factory=0,adapter=0;
        try
        {
            Guid fid=new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06");
            Guid aid=new Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
            if(DXCoreCreateAdapterFactory(ref fid,out factory)<0 || factory==0) return false;
            nint* vf=*(nint**)factory;
            var get=(delegate* unmanaged[Stdcall]<nint,ulong*,Guid*,nint*,int>)vf[4];
            if(get(factory,&luid,&aid,&adapter)<0 || adapter==0) return false;
            nint* va=*(nint**)adapter;
            var valid=(delegate* unmanaged[Stdcall]<nint,byte>)va[3];
            var supports=(delegate* unmanaged[Stdcall]<nint,int,byte>)va[5];
            var property=(delegate* unmanaged[Stdcall]<nint,int,nuint,byte*,int>)va[6];
            byte integrated=0,hardware=0;
            // DXCoreAdapterProperty.IsHardware=11; IsIntegrated=12
            return valid(adapter)!=0 && supports(adapter,11)!=0 && supports(adapter,12)!=0 &&
                property(adapter,11,1,&hardware)>=0 && hardware!=0 &&
                property(adapter,12,1,&integrated)>=0 && integrated!=0;
        }
        catch {return false;}
        finally {if(adapter!=0)Marshal.Release(adapter);if(factory!=0)Marshal.Release(factory);}
    }
}
