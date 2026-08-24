// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Diagnostics;

namespace CKGitBridge;

public static class SelfTest
{
    public static async Task<int> RunAsync()
    {
        using var bodyFont = UiTheme.Mono(9F);
        using var logoFont = UiTheme.Logo(9F);
        Assert(bodyFont.Name.Equals("Inconsolata", StringComparison.OrdinalIgnoreCase), "Bundled Inconsolata did not load.");
        Assert(logoFont.Name.Equals("Roboto", StringComparison.OrdinalIgnoreCase), "Bundled Roboto did not load.");

        var root = Path.Combine(Path.GetTempPath(), "CKGitBridgeSelfTest-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "source");
        var repository = Path.Combine(root, "repository");
        var remote = Path.Combine(root, "remote.git");
        Directory.CreateDirectory(Path.Combine(source, "Scripts", "MyMod"));
        Directory.CreateDirectory(repository);

        try
        {
            var fakeSteam = Path.Combine(root, "fake-steam");
            var fakeGame = Path.Combine(fakeSteam, "steamapps", "common", "Starfield");
            Directory.CreateDirectory(fakeGame);
            await File.WriteAllTextAsync(Path.Combine(fakeSteam, "steamapps", "appmanifest_2722710.acf"),
                "\"AppState\"\n{\n\t\"appid\" \"2722710\"\n\t\"installdir\" \"Starfield\"\n}\n");
            await File.WriteAllBytesAsync(Path.Combine(fakeGame, "CreationKit.exe"), [0x4D, 0x5A]);
            var detected = PresetCatalog.FindEditors(PresetCatalog.Get("starfield"), [fakeSteam]);
            Assert(detected.Count == 1 && detected[0].Equals(Path.Combine(fakeGame, "CreationKit.exe"), StringComparison.OrdinalIgnoreCase),
                "Steam app-manifest editor detection failed.");

            await RunGit(root, ["init", "--bare", remote]);
            await File.WriteAllBytesAsync(Path.Combine(source, "MyMod.esp"), [0x43, 0x4B, 0x47, 0x42]);
            await File.WriteAllTextAsync(Path.Combine(source, "Scripts", "MyMod", "Quest.psc"), "Scriptname Quest extends Quest\n");
            await File.WriteAllTextAsync(Path.Combine(source, "Starfield.esm"), "must never be copied");

            var profile = new ProjectProfile
            {
                Name = "MyMod",
                PresetId = "starfield",
                SourceRoot = source,
                RepositoryPath = repository,
                RemoteUrl = remote,
                BranchName = "ck-backup",
                GitAuthorName = "CK Git Bridge Test",
                GitAuthorEmail = "test@example.invalid",
                AutoPush = true,
                CreateSessionTags = true,
                GeneratePublicHistory = true,
                IncludePatterns = ["MyMod.esp", "Scripts/MyMod/**", "Starfield.esm"],
                ExcludePatterns = ["Starfield.esm"],
                LfsPatterns = []
            };

            var logs = new List<string>();
            var service = new BackupService(message => { logs.Add(message); Console.WriteLine(message); });
            var first = await service.CreateSnapshotAsync(new SnapshotRequest(profile, "self-test first session", "Initial snapshot", DateTimeOffset.Now));
            Assert(first.CreatedCommit && first.Pushed, "First snapshot was not committed and pushed.");
            Assert(File.Exists(Path.Combine(repository, "ProjectFiles", "MyMod.esp")), "Plugin was not copied.");
            Assert(!File.Exists(Path.Combine(repository, "ProjectFiles", "Starfield.esm")), "Excluded base master was copied.");

            await File.AppendAllTextAsync(Path.Combine(source, "Scripts", "MyMod", "Quest.psc"), "; changed\n");
            var second = await service.CreateSnapshotAsync(new SnapshotRequest(profile, "self-test second session", "Changed script", DateTimeOffset.Now));
            Assert(second.CreatedCommit && second.Pushed, "Second snapshot was not committed and pushed.");

            File.Delete(Path.Combine(source, "Scripts", "MyMod", "Quest.psc"));
            var third = await service.CreateSnapshotAsync(new SnapshotRequest(profile, "self-test deletion session", "Deleted script", DateTimeOffset.Now));
            Assert(third.CreatedCommit && third.Pushed, "Deletion snapshot was not committed and pushed.");
            Assert(!File.Exists(Path.Combine(repository, "ProjectFiles", "Scripts", "MyMod", "Quest.psc")), "Deleted source remained in repository mirror.");

            var freestarSource = Path.Combine(root, "freestar-source");
            var vanguardSource = Path.Combine(root, "vanguard-source");
            Directory.CreateDirectory(freestarSource);
            Directory.CreateDirectory(vanguardSource);
            await File.WriteAllBytesAsync(Path.Combine(freestarSource, "FreestarRangers.esm"), [0x46, 0x52]);
            await File.WriteAllTextAsync(Path.Combine(freestarSource, "Notes.txt"), "freestar notes");
            await File.WriteAllBytesAsync(Path.Combine(vanguardSource, "UCVanguard.esm"), [0x55, 0x43]);

            var freestar = SettingsStore.Clone(profile);
            freestar.Id = Guid.NewGuid();
            freestar.Name = "Freestar Rangers";
            freestar.SourceRoot = freestarSource;
            freestar.RepositorySubfolder = "Freestar Rangers";
            freestar.IncludePatterns = ["FreestarRangers.esm", "Notes.txt"];
            freestar.ExcludePatterns = [];
            var vanguard = SettingsStore.Clone(profile);
            vanguard.Id = Guid.NewGuid();
            vanguard.Name = "UC Vanguard";
            vanguard.SourceRoot = vanguardSource;
            vanguard.RepositorySubfolder = "UC Vanguard";
            vanguard.IncludePatterns = ["UCVanguard.esm"];
            vanguard.ExcludePatterns = [];

            var freestarFirst = await service.CreateSnapshotAsync(new SnapshotRequest(freestar, "grouped session", "Freestar child", DateTimeOffset.Now));
            var vanguardFirst = await service.CreateSnapshotAsync(new SnapshotRequest(vanguard, "grouped session", "Vanguard child", DateTimeOffset.Now));
            Assert(freestarFirst.CreatedCommit && vanguardFirst.CreatedCommit, "Grouped child snapshots were not committed.");
            Assert(File.Exists(Path.Combine(repository, "Freestar Rangers", "FreestarRangers.esm")), "Freestar child was not copied to its direct group folder.");
            Assert(File.Exists(Path.Combine(repository, "UC Vanguard", "UCVanguard.esm")), "Vanguard child was not copied to its direct group folder.");

            File.Delete(Path.Combine(freestarSource, "Notes.txt"));
            var freestarDeletion = await service.CreateSnapshotAsync(new SnapshotRequest(freestar, "grouped deletion", "Removed Freestar notes", DateTimeOffset.Now));
            Assert(freestarDeletion.CreatedCommit, "Grouped deletion snapshot was not committed.");
            Assert(!File.Exists(Path.Combine(repository, "Freestar Rangers", "Notes.txt")), "Deleted Freestar file remained in its group folder.");
            Assert(File.Exists(Path.Combine(repository, "UC Vanguard", "UCVanguard.esm")), "Freestar backup altered its Vanguard sibling.");
            Assert(Directory.EnumerateFiles(Path.Combine(repository, ".ckbridge", "projects"), "manifest.json", SearchOption.AllDirectories).Count() == 2,
                "Grouped projects did not receive isolated manifests.");
            var indexText = await File.ReadAllTextAsync(Path.Combine(repository, "CK-PROJECTS.md"));
            Assert(indexText.Contains("Freestar Rangers") && indexText.Contains("UC Vanguard"), "Grouped repository index is incomplete.");
            Assert(File.Exists(BackupService.GetHistoryPath(freestar)) && File.Exists(BackupService.GetHistoryPath(vanguard)),
                "Grouped projects did not receive independent histories.");

            var count = await RunGit(repository, ["rev-list", "--count", "HEAD"]);
            Assert(count.Trim() == "6", "Expected exactly six legacy and grouped session commits.");
            var remoteHead = await RunGit(root, ["--git-dir", remote, "rev-parse", "refs/heads/ck-backup"]);
            Assert(!string.IsNullOrWhiteSpace(remoteHead), "Remote backup branch was not created.");

            Console.WriteLine("SELF-TEST PASSED");
            return 0;
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task<string> RunGit(string workDir, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git did not start.");
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException(error);
        return output;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
