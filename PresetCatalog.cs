// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace CKGitBridge;

public static class PresetCatalog
{
    private static readonly string[] CommonExcludes =
    [
        "**/*.tmp", "**/*.bak", "**/*.log", "**/*.dmp", "**/Temp/**", "**/Cache/**",
        "Starfield.esm", "BlueprintShips-Starfield.esm", "Skyrim.esm", "Update.esm",
        "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm", "Fallout4.esm",
        "DLCRobot.esm", "DLCworkshop*.esm", "DLCCoast.esm", "DLCNukaWorld.esm"
    ];

    private static readonly string[] PublicExcludes =
    [
        "**/*.psd", "**/*.blend", "**/*.kra", "**/*.xcf", "**/*.max", "**/*.fbx",
        "**/Private/**", "**/Licenses-Private/**", "**/*.pdb"
    ];

    private static readonly string[] LfsPatterns =
    [
        "*.ba2", "*.bsa", "*.dds", "*.nif", "*.wav", "*.xwm", "*.fuz", "*.lip",
        "*.hkx", "*.bk2", "*.blend", "*.psd", "*.fbx"
    ];

    public static IReadOnlyList<EditorPreset> All { get; } =
    [
        new("starfield", "Starfield Creation Kit",
            ["2722710"], ["Starfield Creation Kit", "Starfield"], ["CreationKit.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns),
        new("skyrim-se", "Skyrim SE / Anniversary Creation Kit",
            ["1946180"], ["Skyrim Special Edition"], ["CreationKit.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns),
        new("fallout-4", "Fallout 4 Creation Kit",
            ["1946160"], ["Fallout 4"], ["CreationKit.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns),
        new("fallout-4-sicknasty", "Fallout 4 Creation Kit (SICKnasty Suite)",
            ["1946160"], ["Fallout 4"], ["CreationKit.exe"],
            [.. CommonExcludes, "**/Private Account Files/**", "**/_lightbox/**"],
            PublicExcludes, LfsPatterns),
        new("skyrim-le", "Skyrim Legendary Edition Creation Kit (legacy)",
            ["202480"], ["Skyrim"], ["CreationKit.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns),
        new("geck", "Fallout 3 / New Vegas GECK (legacy)",
            [], ["Fallout 3 goty", "Fallout New Vegas"], ["GECK.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns),
        new("custom", "Custom Bethesda editor",
            [], [], ["CreationKit.exe", "GECK.exe"],
            CommonExcludes, PublicExcludes, LfsPatterns)
    ];

    public static EditorPreset Get(string id) =>
        All.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static ProjectProfile CreateDefault()
    {
        var preset = All[0];
        return new ProjectProfile
        {
            Name = "My Starfield Mod",
            PresetId = preset.Id,
            BranchName = "ck-backup",
            ExcludePatterns = [.. preset.DefaultExcludes],
            PublicExcludePatterns = [.. preset.DefaultPublicExcludes],
            LfsPatterns = [.. preset.DefaultLfsPatterns]
        };
    }

    public static List<string> CreateSafeIncludes(string projectName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(projectName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(stem)) stem = "MyMod";

        return
        [
            $"{stem}.esp", $"{stem}.esm", $"{stem}.esl",
            $"Scripts/Source/{stem}/**", $"Scripts/{stem}/**",
            $"Meshes/{stem}/**", $"Textures/{stem}/**", $"Materials/{stem}/**",
            $"Sound/{stem}/**", $"Interface/{stem}/**", $"Strings/{stem}_*",
            $"Seq/{stem}.seq"
        ];
    }

    public static string? TryFindEditor(EditorPreset preset) => FindEditors(preset).FirstOrDefault();

    public static IReadOnlyList<string> FindEditors(EditorPreset preset, IEnumerable<string>? steamRoots = null)
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in ExpandSteamLibraryRoots(steamRoots ?? GetConfiguredSteamRoots()))
        {
            foreach (var appId in preset.SteamAppIds)
            {
                var manifest = Path.Combine(root, "steamapps", $"appmanifest_{appId}.acf");
                var installDirectory = ReadInstallDirectory(manifest);
                if (installDirectory is null) continue;
                foreach (var exe in preset.ExecutableNames)
                {
                    var candidate = Path.Combine(root, "steamapps", "common", installDirectory, exe);
                    if (File.Exists(candidate)) results.Add(Path.GetFullPath(candidate));
                }
            }

            foreach (var folder in preset.SteamFolderHints)
            {
                foreach (var exe in preset.ExecutableNames)
                {
                    var candidate = Path.Combine(root, "steamapps", "common", folder, exe);
                    if (File.Exists(candidate)) results.Add(Path.GetFullPath(candidate));
                }
            }
        }

        return results.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<string> GetSteamLibraryRoots() =>
        ExpandSteamLibraryRoots(GetConfiguredSteamRoots()).ToList();

    private static IEnumerable<string> GetConfiguredSteamRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam")
        })
        {
            if (Directory.Exists(candidate)) roots.Add(Path.GetFullPath(candidate));
        }

        foreach (var (hive, subKey, valueName) in new[]
        {
            (RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath")
        })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue(valueName) is string path && Directory.Exists(path))
                    roots.Add(Path.GetFullPath(path));
            }
            catch { }
        }

        return roots;
    }

    private static IEnumerable<string> ExpandSteamLibraryRoots(IEnumerable<string> initialRoots)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(initialRoots.Where(Directory.Exists).Select(Path.GetFullPath));
        while (pending.Count > 0)
        {
            var root = pending.Dequeue();
            if (!roots.Add(root)) continue;
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                var contents = File.ReadAllText(vdf);
                foreach (Match match in Regex.Matches(contents, "\"path\"\\s+\"(?<path>[^\"]+)\"",
                             RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    var path = match.Groups["path"].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(path) && !roots.Contains(path)) pending.Enqueue(Path.GetFullPath(path));
                }
            }
            catch { }
        }
        return roots;
    }

    private static string? ReadInstallDirectory(string manifest)
    {
        if (!File.Exists(manifest)) return null;
        try
        {
            var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"(?<dir>[^\"]+)\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return match.Success ? match.Groups["dir"].Value.Replace("\\\\", "\\") : null;
        }
        catch { return null; }
    }
}
