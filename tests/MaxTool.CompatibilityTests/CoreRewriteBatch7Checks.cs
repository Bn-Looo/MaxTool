using System.IO.Compression;
using System.Text.Json;
using MaxTool.Core.Components;
using MaxTool.Core.Discovery;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch7Checks
{
    public static void Run(Action<bool, string> verify)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "MaxTool-rewrite7-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            SteamChecks(scratch, verify);
            EpicChecks(scratch, verify);
            XboxChecks(scratch, verify);
            ArchiveChecks(scratch, verify);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    private static void WriteFile(string path, string text)
    {
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }
        File.WriteAllText(path, text);
    }

    private static string VdfEscape(string value) => value.Replace("\\", "\\\\");

    private static void WriteManifest(string steamApps, int appId, string title, string folder)
    {
        WriteFile(Path.Combine(steamApps, $"appmanifest_{appId}.acf"),
            "\"AppState\"\r\n{\r\n" +
            "    \"appid\" \"" + appId + "\"\r\n" +
            "    \"name\" \"" + title + "\"\r\n" +
            "    \"installdir\" \"" + folder + "\"\r\n}\r\n");
        Directory.CreateDirectory(Path.Combine(steamApps, "common", folder));
    }

    private static void SteamChecks(string scratch, Action<bool, string> verify)
    {
        var main = Path.Combine(scratch, "steam-main");
        var lib2 = Path.Combine(scratch, "steam-lib2");
        var mainApps = Path.Combine(main, "steamapps");
        var lib2Apps = Path.Combine(lib2, "steamapps");
        Directory.CreateDirectory(mainApps);
        Directory.CreateDirectory(lib2Apps);

        WriteFile(Path.Combine(mainApps, "libraryfolders.vdf"),
            "\"libraryfolders\"\r\n{\r\n" +
            "    \"0\" { \"path\" \"" + VdfEscape(main) + "\" }\r\n" +
            "    \"1\" { \"path\" \"" + VdfEscape(lib2) + "\" }\r\n" +
            "    \"2\" { \"path\" \"" + VdfEscape(Path.Combine(scratch, "no-such-lib")) + "\" }\r\n}\r\n");

        WriteManifest(mainApps, 100, "Game One", "GameOne");
        WriteManifest(mainApps, 228980, "Redistributable", "Redist");
        WriteManifest(mainApps, 400, "Missing Folder", "Absent");
        Directory.Delete(Path.Combine(mainApps, "common", "Absent"));
        WriteFile(Path.Combine(mainApps, "appmanifest_500.acf"),
            "\"AppState\" { \"appid\" \"500\" \"name\" \"\" \"installdir\" \"X\" }");
        WriteFile(Path.Combine(mainApps, "appmanifest_600.acf"), "{ this is not a manifest");
        WriteManifest(lib2Apps, 100, "Game One Copy", "GameOne");
        WriteManifest(lib2Apps, 300, "Game Two", "GameTwo");

        var cache = Path.Combine(main, "appcache", "librarycache", "100");
        Directory.CreateDirectory(cache);
        File.WriteAllBytes(Path.Combine(cache, "library_600x900.jpg"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(cache, "library_hero.jpg"), new byte[] { 4, 5 });
        File.WriteAllBytes(Path.Combine(cache, "library_hero_blur.jpg"), new byte[] { 6 });
        File.WriteAllBytes(Path.Combine(cache, "logo.png"), new byte[] { 7 });
        File.WriteAllBytes(Path.Combine(cache, "unrelated.bin"), new byte[] { 8 });

        var scanner = new SteamLibraryScanner();
        var games = scanner.Scan(main);
        verify(games.Count == 2, "Steam scan keeps two valid unique apps across libraries.");
        var first = games.Single(g => g.Id == "steam:100");
        verify(first.Platform == GamePlatform.Steam && first.Title == "Game One" &&
            first.InstallDirectory == Path.Combine(mainApps, "common", "GameOne") &&
            first.TargetRenderDirectory == first.InstallDirectory &&
            first.LaunchUri == "steam://rungameid/100" &&
            first.CoverImageUrl == "https://steamcache.maxtool.local/100/library_600x900.jpg" &&
            first.HeroImageUrl == "https://steamcache.maxtool.local/100/library_hero.jpg" &&
            first.HeroBlurImageUrl == "https://steamcache.maxtool.local/100/library_hero_blur.jpg" &&
            first.LogoImageUrl == "https://steamcache.maxtool.local/100/logo.png",
            "Steam entry maps custom cache artwork to cache URLs and builds launch/metadata fields.");
        var second = games.Single(g => g.Id == "steam:300");
        verify(second.CoverImageUrl == "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/300/library_600x900.jpg" &&
            second.HeroImageUrl is null && second.HeroBlurImageUrl is null && second.LogoImageUrl is null,
            "Steam entry without cached art falls back to the store cover and null other art.");
        verify(scanner.Scan(Path.Combine(scratch, "absent-steam")).Count == 0,
            "Steam scan returns empty for a missing client root.");
    }

    private static void EpicChecks(string scratch, Action<bool, string> verify)
    {
        var manifests = Path.Combine(scratch, "epic-manifests");
        var install = Path.Combine(scratch, "epic-game");
        Directory.CreateDirectory(manifests);
        Directory.CreateDirectory(install);

        var payload = new Dictionary<string, object?>
        {
            ["InstallLocation"] = install,
            ["DisplayName"] = "Epic Game",
            ["AppName"] = "App 1",
            ["CatalogNamespace"] = "ns:1",
            ["CatalogItemId"] = "cat/id",
        };
        WriteFile(Path.Combine(manifests, "one.item"), JsonSerializer.Serialize(payload));
        payload["bIsIncompleteInstall"] = true;
        WriteFile(Path.Combine(manifests, "two.item"), JsonSerializer.Serialize(payload));
        WriteFile(Path.Combine(manifests, "broken.item"), "{ not json");
        WriteFile(Path.Combine(manifests, "notes.txt"), "ignored");

        var scanner = new EpicGogXboxScanner();
        var games = scanner.ScanEpic(manifests);
        verify(games.Count == 1, "Epic scan skips incomplete, malformed and non-.item files.");
        var game = games[0];
        verify(game.Id == "epic:App 1" && game.Title == "Epic Game" && game.Platform == GamePlatform.Epic &&
            game.InstallDirectory == install && game.TargetRenderDirectory == install &&
            game.LaunchUri == "com.epicgames.launcher://apps/ns%3A1%3Acat%2Fid%3AApp%201?action=launch&silent=true",
            "Epic entry builds the escaped triple launch URI.");
        verify(scanner.ScanEpic(Path.Combine(scratch, "absent-manifests")).Count == 0,
            "Epic scan returns empty when the manifest folder is missing.");
    }

    private static void XboxChecks(string scratch, Action<bool, string> verify)
    {
        var root = Path.Combine(scratch, "xboxgames");
        var content = Path.Combine(root, "GameOne", "Content");
        WriteFile(Path.Combine(content, "MicrosoftGame.config"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
            "<Game>\r\n" +
            "  <ShellVisuals DefaultDisplayName=\"Xbox Game\" />\r\n" +
            "  <Executable Name=\"game.exe\" />\r\n" +
            "  <Identity Name=\"Identity.One\" />\r\n" +
            "</Game>\r\n");
        File.WriteAllBytes(Path.Combine(content, "game.exe"), new byte[] { 1 });
        Directory.CreateDirectory(Path.Combine(root, "GameTwo"));
        WriteFile(Path.Combine(root, "GameThree", "MicrosoftGame.config"), "<not xml");

        var scanner = new EpicGogXboxScanner();
        var games = scanner.ScanXbox(new[] { root });
        verify(games.Count == 1, "Xbox scan keeps only folders with a valid descriptor.");
        var game = games[0];
        verify(game.Id == "xbox:Identity.One" && game.Title == "Xbox Game" && game.Platform == GamePlatform.Xbox &&
            game.InstallDirectory == content && game.TargetRenderDirectory == content &&
            game.MainExecutablePath == Path.Combine(content, "game.exe"),
            "Xbox entry reads title/identity/executable from MicrosoftGame.config.");
    }

    private static void ArchiveChecks(string scratch, Action<bool, string> verify)
    {
        var zipPath = Path.Combine(scratch, "payload.zip");
        using (var stream = File.Create(zipPath))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteEntry(zip, "OptiScaler_v1/OptiScaler.dll", "binary");
            WriteEntry(zip, "OptiScaler_v1/sub/readme.txt", "text");
            WriteEntry(zip, "OptiScaler_v2/nvngx.dll", "binary");
        }

        var dest = Path.Combine(scratch, "extract");
        Directory.CreateDirectory(dest);
        File.WriteAllText(Path.Combine(dest, "stale.txt"), "stale");
        var root = ArchiveExtractor.ExtractToCleanDirectory(zipPath, dest);
        verify(root == Path.Combine(dest, "OptiScaler_v1") &&
            File.Exists(Path.Combine(root, "OptiScaler.dll")) &&
            File.Exists(Path.Combine(root, "sub", "readme.txt")) &&
            !File.Exists(Path.Combine(dest, "stale.txt")),
            "Archive extraction clears the target, unpacks both payloads and unwraps the single marker folder.");

        var twoDirs = Path.Combine(scratch, "two-dirs");
        Directory.CreateDirectory(Path.Combine(twoDirs, "a"));
        Directory.CreateDirectory(Path.Combine(twoDirs, "b"));
        File.WriteAllText(Path.Combine(twoDirs, "a", "OptiPatcher.asi"), "x");
        verify(ArchiveExtractor.ResolvePayloadRoot(twoDirs) == Path.Combine(twoDirs, "a"),
            "Payload root finds the marker directory even when siblings exist.");

        var slipZip = Path.Combine(scratch, "slip.zip");
        using (var stream = File.Create(slipZip))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteEntry(zip, "../escape.txt", "evil");
        }

        var slipDest = Path.Combine(scratch, "slip", "dest");
        var escapedFile = Path.Combine(scratch, "slip", "escape.txt");
        var blocked = false;
        try
        {
            ArchiveExtractor.ExtractToCleanDirectory(slipZip, slipDest);
        }
        catch (InvalidOperationException)
        {
            blocked = true;
        }
        verify(blocked && !File.Exists(escapedFile),
            "Archive extraction rejects a path-traversal entry and leaves no escaped file.");
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }
}
