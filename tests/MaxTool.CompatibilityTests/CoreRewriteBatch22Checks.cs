using System;
using MaxTool.Core.Config;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch22Checks
{
    public static void Run(Action<bool, string> verify)
    {
        var presets = PresetCatalog.GetPresets();
        verify(presets.Count == 4 &&
               presets[0].Id == "strix-halo-quality" &&
               presets[3].Id == "xess-antishimmer",
            "The catalog still exposes the four built-in presets in order.");
        verify(PresetCatalog.GetById("XESS-ANTISHIMMER").Id == "xess-antishimmer" &&
               PresetCatalog.GetById("does-not-exist").Id == presets[0].Id,
            "Preset lookup ignores case and falls back to the first entry.");
        verify(PresetCatalog.NormalizeXeFgMultiplier(1) == 2 &&
               PresetCatalog.NormalizeXeFgMultiplier(2) == 2 &&
               PresetCatalog.NormalizeXeFgMultiplier(3) == 3 &&
               PresetCatalog.NormalizeXeFgMultiplier(4) == 4 && PresetCatalog.NormalizeXeFgMultiplier(5)==5 && PresetCatalog.NormalizeXeFgMultiplier(6)==6 && PresetCatalog.NormalizeXeFgMultiplier(7) == 6,
            "XeFG preserves each supported 2x through 6x value and clamps invalid boundaries.");
        verify(PresetCatalog.NormalizeXeFgDynamicTargetFps(9) == 0 &&
               PresetCatalog.NormalizeXeFgDynamicTargetFps(10) == 10,
            "Dynamic XeFG targets below 10 fps are ignored.");

        foreach (var preset in presets)
        {
            foreach (bool v10 in new[] { true, false })
            {
                var ini = new IniDocument();
                if (v10)
                {
                    ini.Set("FSR", "Fsr4GpuSupport", "0");
                }
                PresetCatalog.ApplyToIni(ini, preset.Config, gameHasNativeDlssG: false);
                var readBack = PresetCatalog.ReadConfigFromIni(ini);
                // Legacy INI has no Fsr4GpuSupport: cannot distinguish Lite or write extended XeFG multiplier, but writes V-Sync.
                string expected = v10
                    ? preset.Id
                    : preset.Id switch
                    {
                        "strix-halo-quality" or "handheld-lite-xefg" => "custom",
                        _ => preset.Id
                    };
                verify(PresetCatalog.MatchPresetId(readBack)==expected && readBack.VsyncMode==preset.Config.VsyncMode,
                    $"Preset {preset.Id} has truthful {(v10 ? "v10" : "legacy")} round-trip identity and V-Sync.");
                if (!v10)
                    verify(ini.Get("XeFG","InterpolationCount")==null && readBack.XeFgMultiplier==2,
                        "Legacy protocol does not emit the newer multiplier field or pretend its 3x setting survived.");
            }
        }

        var custom = new OptiScalerConfig { VsyncMode = "off" };
        verify(PresetCatalog.MatchPresetId(custom) == "custom",
            "A configuration outside the catalog is reported as custom.");

        var mfgIni = new IniDocument();
        mfgIni.Set("FSR", "Fsr4GpuSupport", "0");
        var mfgConfig = new OptiScalerConfig
        {
            FgType = "xefg",
            FgInputMode = "auto",
            XeFgMultiplier = 3,
            XeFgDynamicMfg = true,
            XeFgDynamicTargetFps = 90
        };
        PresetCatalog.ApplyToIni(mfgIni, mfgConfig, gameHasNativeDlssG: true);
        verify(mfgIni.Get("FrameGen", "Enabled") == "true" &&
               mfgIni.Get("FrameGen", "FGInput") == "dlssg" &&
               mfgIni.Get("XeFG", "InterpolationCount") == "2" &&
               mfgIni.Get("XeFG", "DynamicMFG") == "true" &&
               mfgIni.Get("XeFG", "FramerateTargetDMFG") == "90",
            "Multi-frame XeFG forces Enabled=true and writes its multiplier and dynamic target.");

        foreach(int x in new[]{2,3,4,5,6})
        {
            var roundTrip=new IniDocument();roundTrip.Set("FSR","Fsr4GpuSupport","0");
            PresetCatalog.ApplyToIni(roundTrip,new OptiScalerConfig { FgType="xefg",XeFgMultiplier=x });
            verify(roundTrip.Get("XeFG","InterpolationCount")== (x-1).ToString() && PresetCatalog.ReadConfigFromIni(roundTrip).XeFgMultiplier==x, $"XeFG {x}x persists without stale clamp.");
        }

        var plainIni = new IniDocument();
        plainIni.Set("FSR", "Fsr4GpuSupport", "0");
        PresetCatalog.ApplyToIni(plainIni, new OptiScalerConfig { FgType = "xefg", FgInputMode = "auto", XeFgMultiplier = 2 }, gameHasNativeDlssG: true);
        verify(plainIni.Get("FrameGen", "Enabled") == "auto" &&
               plainIni.Get("XeFG", "InterpolationCount") == "1" &&
               plainIni.Get("XeFG", "DynamicMFG") == "false",
            "2x XeFG on a native DLSS-G game leaves frame generation on auto.");

        var legacyIni = new IniDocument();
        PresetCatalog.ApplyToIni(legacyIni, presets[0].Config);
        verify(legacyIni.Get("Upscalers", "Dx12Upscaler") == "fsr31" &&
               legacyIni.Get("FSR", "Fsr4ForceEnableInt8") == "true" &&
               legacyIni.Get("FSR", "Fsr4GpuSupport") is null,
            "Legacy INI output uses fsr31 and the force-enable switch.");

        var v10Ini = new IniDocument();
        v10Ini.Set("FSR", "Fsr4GpuSupport", "0");
        PresetCatalog.ApplyToIni(v10Ini, presets[1].Config);
        verify(v10Ini.Get("Upscalers", "Dx12Upscaler") == "ffx" &&
               v10Ini.Get("FSR", "Fsr4GpuSupport") == "4" &&
               v10Ini.Get("FSR", "Fsr4Model") == "3" &&
               v10Ini.Get("FSR", "FsrAgilitySDKUpgrade") == "true",
            "The Lite preset maps to Fsr4GpuSupport=4 and Fsr4Model=3 on v10.");
    }
}
