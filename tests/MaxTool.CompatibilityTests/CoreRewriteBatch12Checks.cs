using MaxTool.Core.Components;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch12Checks
{
    public static void Run(Action<bool, string> verify)
    {
        var root = Path.Combine(Path.GetTempPath(), "maxtool-components-" + Guid.NewGuid().ToString("N"));
        var appdata = Path.Combine(root, "appdata");
        try
        {
            ParseChecks(verify);
            CatalogChecks(verify, appdata);
            ImportChecks(verify, root, appdata);
            SyncChecks(verify, root);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void ParseChecks(Action<bool, string> verify)
    {
        const string atom = "<feed xmlns='http://www.w3.org/2005/Atom'>" +
            "<entry><link href='https://github.com/o/r/releases/tag/v2.0.1' /></entry>" +
            "<entry><link href='https://github.com/o/r/releases/tag/v1.9.0' /></entry></feed>";
        verify(ComponentManager.ParseAtomLatestTag(atom) == "v2.0.1",
            "Atom parsing returns the tag of the newest entry.");
        verify(ComponentManager.ParseAtomLatestTag("") is null &&
            ComponentManager.ParseAtomLatestTag("<feed xmlns='http://www.w3.org/2005/Atom'></feed>") is null,
            "Atom parsing returns null for empty input and feeds without entries.");

        const string html = "<a href='/o/r/releases/download/v1/OptiScaler.zip'>z</a>" +
            "<a href='/o/r/releases/download/v1/OptiScaler.zip'>dup</a>" +
            "<a href='/o/r/releases/download/v1/source-code.zip'>s</a>" +
            "<a href='/o/r/releases/download/v1/notes.txt'>t</a>" +
            "<a href='/other/releases/download/v1/x.zip'>x</a>" +
            "<a href='/o/r/releases/download/v1/patch.asi'>a</a>";
        var assets = ComponentManager.ParseExpandedAssetsHtml(html, "/o/r/");
        verify(assets.Count == 2 && assets[0].Name == "OptiScaler.zip" &&
            assets[0].DownloadUrl == "https://github.com/o/r/releases/download/v1/OptiScaler.zip" &&
            assets[1].Name == "patch.asi",
            "Expanded-assets parsing keeps repo downloads, drops source/notes and de-duplicates URLs.");
        verify(ComponentManager.ParseExpandedAssetsHtml("", "o/r").Count == 0 &&
            ComponentManager.ParseExpandedAssetsHtml(html, " ").Count == 0,
            "Expanded-assets parsing returns an empty list for blank inputs.");
    }

    private static void CatalogChecks(Action<bool, string> verify, string appdata)
    {
        var manager = new ComponentManager(appdata);
        var components = manager.GetComponents();
        verify(components.Count == 5 &&
            components.Select(c => (int)c.Slot).SequenceEqual(Enumerable.Range(0, 5)) &&
            components.Select(c => c.License).SequenceEqual(new[] { "GPL-3.0", "GPL-3.0", "MIT", "MIT", "MIT" }),
            "Five exact component slots and separate GPL OptiScaler/MIT adapter license declarations; never label the entire catalog MIT.");
        verify(manager.GetComponent(ComponentSlot.OptiScalerStable).RepoSlug == "optiscaler/OptiScaler" &&
            manager.GetComponent(ComponentSlot.OptiScalerNightly).RepoSlug == "optiscaler/OptiScaler-nightly" &&
            manager.GetComponent(ComponentSlot.OptiPatcher).RepoSlug == "optiscaler/OptiPatcher" &&
            manager.GetComponent(ComponentSlot.Fakenvapi).RepoSlug == "optiscaler/fakenvapi" &&
            manager.GetComponent(ComponentSlot.MfgUnlocker).DisplayName.Contains("dashdogy"),
            "Default catalog entries keep their upstream repository slugs and authors.");
        verify(manager.ComponentsRoot == Path.Combine(appdata, "components") &&
            Directory.Exists(manager.ComponentsRoot),
            "The components root is created under the app-data root.");
        verify(manager.ResolveFakenvapiRoot() is null &&
            manager.ResolveOptiPatcherAsiPath() is null &&
            manager.ResolveMfgUnlockerBinaryPath() is null &&
            manager.ResolveActiveOptiScalerRoot("OptiScalerStable") is null,
            "An empty components root resolves no payload paths.");
    }

    private static void ImportChecks(Action<bool, string> verify, string root, string appdata)
    {
        var manager = new ComponentManager(appdata);
        var patchFile = Path.Combine(root, "OptiPatcher.asi");
        File.WriteAllBytes(patchFile, new byte[] { 1, 2, 3 });
        var imported = manager.ImportLocalPackage(ComponentSlot.OptiPatcher, patchFile, "v9");
        verify(imported.IsInstalled && imported.InstalledVersion == "v9" &&
            imported.InstalledDirectory == Path.Combine(appdata, "components", "OptiPatcher") &&
            manager.ResolveOptiPatcherAsiPath()!.EndsWith("OptiPatcher.asi", StringComparison.Ordinal),
            "Importing a flat .asi file installs it into the slot directory and resolves its path.");

        var mfgFile = Path.Combine(root, "MFGUnlocker.asi");
        File.WriteAllBytes(mfgFile, new byte[] { 4 });
        manager.ImportLocalPackage(ComponentSlot.MfgUnlocker, mfgFile);
        verify(manager.GetComponent(ComponentSlot.MfgUnlocker).InstalledVersion == "local-MFGUnlocker" &&
            manager.ResolveMfgUnlockerBinaryPath()!.EndsWith("MFGUnlocker.asi", StringComparison.Ordinal),
            "Local imports derive their version label from the file name and prefer MFGUnlocker binaries.");

        var fakeDll = Path.Combine(root, "fakenvapi.dll");
        File.WriteAllBytes(fakeDll, new byte[] { 5 });
        manager.ImportLocalPackage(ComponentSlot.Fakenvapi, fakeDll);
        verify(manager.ResolveFakenvapiRoot() == Path.Combine(appdata, "components", "Fakenvapi"),
            "Fakenvapi resolves its installed payload root.");

        var reloaded = new ComponentManager(appdata);
        var persisted = reloaded.GetComponent(ComponentSlot.OptiPatcher);
        verify(persisted.IsInstalled && persisted.InstalledVersion == "v9" &&
            persisted.InstalledDirectory == imported.InstalledDirectory,
            "Installed state is persisted and reloaded by the next manager instance.");

        var dllFile = Path.Combine(root, "OptiPatcher.dll");
        File.WriteAllBytes(dllFile, new byte[] { 6 });
        bool rejectedWrongMain=false;
        try { manager.ImportLocalPackage(ComponentSlot.OptiPatcher,dllFile,"v10"); }
        catch(InvalidDataException) { rejectedWrongMain=true; }
        verify(rejectedWrongMain && manager.GetComponent(ComponentSlot.OptiPatcher).InstalledVersion=="v9" &&
               File.ReadAllBytes(manager.ResolveOptiPatcherAsiPath()!).SequenceEqual(new byte[]{1,2,3}),
               "Wrong main payload type cannot overwrite the last installed OptiPatcher version.");
        var replacement=Path.Combine(root,"OptiPatcher-new.asi"); File.WriteAllBytes(replacement,new byte[]{6});
        manager.ImportLocalPackage(ComponentSlot.OptiPatcher,replacement,"v10");
        verify(Directory.GetFiles(Path.Combine(appdata, "components", "OptiPatcher"), "*", SearchOption.AllDirectories).Length == 1 &&
            manager.GetComponent(ComponentSlot.OptiPatcher).InstalledVersion == "v10",
            "A flat-file import replaces the previous payload directory instead of merging into it.");

        var exeFile = Path.Combine(root, "x.exe");
        File.WriteAllBytes(exeFile, new byte[] { 7 });
        bool rejectedExtension = false;
        try { manager.ImportLocalPackage(ComponentSlot.OptiPatcher, exeFile); }
        catch (NotSupportedException) { rejectedExtension = true; }
        verify(rejectedExtension,
            "Unsupported archive extensions are rejected before touching the installed directory.");

        bool rejectedMissing = false;
        try { manager.ImportLocalPackage(ComponentSlot.OptiPatcher, Path.Combine(root, "missing.zip")); }
        catch (FileNotFoundException) { rejectedMissing = true; }
        verify(rejectedMissing, "A missing import file throws FileNotFoundException.");
    }

    private static void SyncChecks(Action<bool, string> verify, string root)
    {
        var appdata = Path.Combine(root, "appdata2");
        var nightlyDir = Path.Combine(appdata, "components", "OptiScalerNightly");
        Directory.CreateDirectory(nightlyDir);
        File.WriteAllText(Path.Combine(nightlyDir, "OptiScaler.dll"), "payload");
        var manager = new ComponentManager(appdata);

        var nightly = manager.GetComponent(ComponentSlot.OptiScalerNightly);
        verify(nightly.IsInstalled && nightly.InstalledVersion == "local" &&
            nightly.InstalledDirectory == nightlyDir,
            "Existing payload directories are detected on startup and marked with a local version.");
        verify(manager.ResolveActiveOptiScalerRoot("OptiScalerStable") == nightlyDir,
            "OptiScaler resolution falls back to the other channel when the preferred one is missing.");
        verify(manager.ResolveActiveOptiScalerRoot("bogus") == nightlyDir,
            "An unknown active slot falls back to scanning stable then nightly.");
        verify(!manager.GetComponent(ComponentSlot.OptiScalerStable).IsInstalled &&
            manager.GetComponent(ComponentSlot.OptiScalerStable).InstalledDirectory is null,
            "A slot without payload files is reported as not installed.");
    }
}
