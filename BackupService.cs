// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CKGitBridge;

public sealed class BackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Action<string> _log;
    private readonly GitClient _git;

    public BackupService(Action<string>? log = null)
    {
        _log = log ?? (_ => { });
        _git = new GitClient(_log);
    }

    public static string GetHistoryPath(ProjectProfile profile) => GetLayout(profile).HistoryPath;

    public static string NormalizeRepositorySubfolder(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var normalized = value.Trim().Replace('\\', '/').Trim('/');
        if (normalized.Length == 0) return "";
        if (Path.IsPathRooted(value) || normalized.Contains(':'))
            throw new InvalidOperationException("The repository subfolder must be a relative path, such as Freestar Rangers.");

        var invalid = Path.GetInvalidFileNameChars();
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".ckbridge", "CK-BACKUP-HISTORY", "CK-PROJECTS.md"
        };
        if (segments.Length == 0 || segments.Any(x => x is "." or ".." || x.IndexOfAny(invalid) >= 0 ||
                                                       x.EndsWith(' ') || x.EndsWith('.')) || reserved.Contains(segments[0]))
            throw new InvalidOperationException("The repository subfolder contains a reserved or invalid path segment.");
        return string.Join('/', segments);
    }

    public async Task ValidateProfileAsync(ProjectProfile profile, bool requireEditor,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(profile.Name)) throw new InvalidOperationException("Enter a project name.");
        if (requireEditor && !File.Exists(profile.EditorPath)) throw new InvalidOperationException("Select the Creation Kit or GECK executable.");
        if (!Directory.Exists(profile.SourceRoot)) throw new InvalidOperationException("Select the folder containing the mod files.");
        if (string.IsNullOrWhiteSpace(profile.RepositoryPath)) throw new InvalidOperationException("Select a separate repository folder.");
        if (profile.IncludePatterns.Count == 0) throw new InvalidOperationException("Add at least one included file or folder pattern.");
        if (profile.IncludePatterns.Any(x => x.Trim() is "*" or "**" or "**/*"))
            throw new InvalidOperationException("A rule that includes every file is unsafe. Add rules specific to the mod instead.");
        if (!Regex.IsMatch(profile.BranchName, "^[A-Za-z0-9][A-Za-z0-9._/-]*$") ||
            profile.BranchName.Contains("..") || profile.BranchName.EndsWith('/') || profile.BranchName.EndsWith('.'))
            throw new InvalidOperationException("Enter a valid Git branch name, such as ck-backup.");

        var repositorySubfolder = NormalizeRepositorySubfolder(profile.RepositorySubfolder);

        var source = NormalizeDirectory(profile.SourceRoot);
        var repository = NormalizeDirectory(profile.RepositoryPath);
        if (IsInside(source, repository) || IsInside(repository, source))
            throw new InvalidOperationException("The repository and mod source folders must be separate and must not contain one another.");
        var protectedRoot = SicknastyConfig.GetProtectedRootMatch(repository);
        if (protectedRoot is not null)
            throw new InvalidOperationException($"The repository folder cannot be inside protected read-only path: {protectedRoot}");
        if (Path.GetPathRoot(source)?.TrimEnd('\\')?.Equals(source.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("A whole drive cannot be used as the mod source folder.");
        if (repositorySubfolder.Length > 0)
        {
            var destination = Path.GetFullPath(Path.Combine(repository, repositorySubfolder.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsInside(repository, destination) || destination.Equals(repository, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The repository subfolder must remain inside the selected repository.");
        }

        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task<SnapshotResult> CreateSnapshotAsync(SnapshotRequest request,
        CancellationToken cancellationToken = default)
    {
        var profile = request.Profile;
        await ValidateProfileAsync(profile, requireEditor: false, cancellationToken);
        await _git.EnsureRepositoryAsync(profile, cancellationToken);

        _log("Finding the files owned by this mod…");
        var selected = EnumerateSelectedFiles(profile).ToList();
        if (selected.Count == 0)
            throw new InvalidOperationException("No files match the inclusion rules. Review the source folder and included paths before trying again.");

        var layout = GetLayout(profile);
        Directory.CreateDirectory(layout.FilesRoot);
        Directory.CreateDirectory(layout.BridgeRoot);

        var previous = LoadManifest(layout.ManifestPath);
        var current = new ManagedFileManifest();
        var largeFiles = new List<string>();

        _log($"Copying {selected.Count} selected file(s) into the isolated repository…");
        foreach (var item in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = SafeTargetPath(layout.FilesRoot, item.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await CopyStableAsync(item.FullPath, target, cancellationToken);
            var info = new FileInfo(target);
            var hash = await Sha256Async(target, cancellationToken);
            current.Files.Add(new ManagedFile(item.RelativePath, info.Length, info.LastWriteTimeUtc.Ticks, hash));
            if (info.Length > 50L * 1024 * 1024) largeFiles.Add(layout.RelativeRoot + "/" + item.RelativePath.Replace('\\', '/'));
        }

        if (largeFiles.Count > 0 && !await _git.IsLfsAvailableAsync(profile, cancellationToken))
            throw new InvalidOperationException("One or more selected files exceed 50 MiB, but Git LFS is not installed. Install Git LFS before backing up these files.");

        var selectedPaths = current.Files.Select(x => x.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in previous.Files.Where(x => !selectedPaths.Contains(x.RelativePath)))
        {
            var obsolete = SafeTargetPath(layout.FilesRoot, old.RelativePath);
            if (File.Exists(obsolete)) File.Delete(obsolete);
        }
        DeleteEmptyDirectories(layout.FilesRoot);

        File.WriteAllText(layout.ManifestPath, JsonSerializer.Serialize(current, JsonOptions));
        WriteManagedAttributes(profile, layout, largeFiles);
        WriteProjectMetadata(profile, layout);
        EnsureReadme(profile, layout);
        WriteProjectIndex(profile);

        var projectStatus = await _git.RunInRepositoryAsync(profile,
            ["status", "--porcelain", "--", layout.RelativeRoot], cancellationToken);
        if (!projectStatus.Success) throw new InvalidOperationException("Git could not inspect the copied project files.");
        var changed = projectStatus.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        if (changed.Length > 0 && profile.GeneratePublicHistory)
            AppendHistory(profile, layout, request, changed);

        var add = await _git.RunInRepositoryAsync(profile, ["add", "-A"], cancellationToken);
        if (!add.Success) throw new InvalidOperationException("Git could not stage the backup: " + add.Combined);

        var diff = await _git.RunInRepositoryAsync(profile, ["diff", "--cached", "--quiet"], cancellationToken);
        if (diff.ExitCode == 0)
        {
            var pushedExisting = await TryPushAsync(profile, request.PushOverride || profile.AutoPush, cancellationToken);
            return new SnapshotResult(false, pushedExisting, null, 0,
                pushedExisting ? "No file changes; any pending commits were pushed." : "No mod files changed since the previous backup.");
        }
        if (diff.ExitCode != 1) throw new InvalidOperationException("Git could not compare the backup: " + diff.Combined);

        var started = request.SessionStartedAt.ToLocalTime();
        var note = CleanNote(request.Note);
        var subject = $"CK session {started:yyyy-MM-dd HH:mm} — {profile.Name}";
        var body = $"Session state: {request.SessionState}\nChanged project files: {changed.Length}" +
                   (note.Length > 0 ? $"\n\n{note}" : "");
        var commit = await _git.RunInRepositoryAsync(profile, ["commit", "-m", subject, "-m", body], cancellationToken);
        if (!commit.Success) throw new InvalidOperationException("Git could not create the session commit: " + commit.Combined);

        var hashResult = await _git.RunInRepositoryAsync(profile, ["rev-parse", "--short", "HEAD"], cancellationToken);
        var hashText = hashResult.Success ? hashResult.StandardOutput.Trim() : null;
        if (profile.CreateSessionTags)
        {
            var tagPrefix = layout.IsGrouped ? $"ck-{Slug(profile.Name)}-session-" : "ck-session-";
            var tag = tagPrefix + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff");
            var tagResult = await _git.RunInRepositoryAsync(profile, ["tag", tag], cancellationToken);
            if (!tagResult.Success) _log("The commit was created, but its session tag could not be added.");
        }

        var pushed = await TryPushAsync(profile, request.PushOverride || profile.AutoPush, cancellationToken);
        var message = pushed
            ? $"Backup {hashText} was created and pushed."
            : string.IsNullOrWhiteSpace(profile.RemoteUrl)
                ? $"Local backup {hashText} was created. Add a remote URL to publish it."
                : $"Local backup {hashText} was created. Its push is pending and can be retried later.";
        return new SnapshotResult(true, pushed, hashText, changed.Length, message);
    }

    private IEnumerable<(string FullPath, string RelativePath, long SourceLastWriteUtcTicks)> EnumerateSelectedFiles(ProjectProfile profile)
    {
        var excludes = profile.ExcludePatterns.AsEnumerable();
        if (profile.PublishMode == PublishMode.PublicMirror)
            excludes = excludes.Concat(profile.PublicExcludePatterns);

        foreach (var file in EnumerateFilesSafely(profile.SourceRoot))
        {
            var relative = Path.GetRelativePath(profile.SourceRoot, file).Replace('\\', '/');
            if (!GlobMatcher.IsMatch(relative, profile.IncludePatterns)) continue;
            if (GlobMatcher.IsMatch(relative, excludes)) continue;
            var info = new FileInfo(file);
            yield return (file, relative, info.LastWriteTimeUtc.Ticks);
        }
    }

    private static IEnumerable<string> EnumerateFilesSafely(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            IEnumerable<string> files;
            IEnumerable<string> directories;
            try
            {
                files = Directory.EnumerateFiles(current).ToArray();
                directories = Directory.EnumerateDirectories(current).ToArray();
            }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }

            foreach (var file in files) yield return file;
            foreach (var directory in directories)
            {
                try
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0) pending.Push(directory);
                }
                catch { }
            }
        }
    }

    private async Task<bool> TryPushAsync(ProjectProfile profile, bool shouldPush, CancellationToken cancellationToken)
    {
        if (!shouldPush || string.IsNullOrWhiteSpace(profile.RemoteUrl)) return false;
        _log("Publishing the backup… Sign in through the browser if Git asks.");
        var push = await _git.RunInRepositoryAsync(profile,
            ["push", "--set-upstream", "origin", profile.BranchName, "--follow-tags"], cancellationToken);
        if (push.Success) return true;
        _log("Push pending: " + FirstLine(push.Combined));
        return false;
    }

    private void WriteManagedAttributes(ProjectProfile profile, ProjectLayout layout, IEnumerable<string> largeFiles)
    {
        var path = Path.Combine(profile.RepositoryPath, ".gitattributes");
        var start = layout.IsGrouped
            ? $"# CK Git Bridge managed LFS rules [{layout.StorageKey}]"
            : "# CK Git Bridge managed LFS rules";
        var end = layout.IsGrouped
            ? $"# End CK Git Bridge managed LFS rules [{layout.StorageKey}]"
            : "# End CK Git Bridge managed LFS rules";
        var existing = File.Exists(path) ? File.ReadAllText(path) : "";
        var startIndex = existing.IndexOf(start, StringComparison.Ordinal);
        if (startIndex >= 0)
        {
            var endIndex = existing.IndexOf(end, startIndex, StringComparison.Ordinal);
            existing = endIndex >= 0 ? (existing[..startIndex] + existing[(endIndex + end.Length)..]).Trim() : existing[..startIndex].Trim();
        }

        var patterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in profile.LfsPatterns.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var pattern = raw.Trim().Replace('\\', '/');
            var fullPattern = pattern.Contains('/') ? $"{layout.RelativeRoot}/{pattern}" : $"{layout.RelativeRoot}/**/{pattern}";
            patterns.Add(EscapeGitAttributePattern(fullPattern));
        }
        foreach (var file in largeFiles) patterns.Add(EscapeGitAttributePattern(file));

        var block = new StringBuilder().AppendLine(start);
        foreach (var pattern in patterns.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            block.AppendLine($"{pattern} filter=lfs diff=lfs merge=lfs -text");
        block.Append(end);
        var combined = string.IsNullOrWhiteSpace(existing) ? block.ToString() + Environment.NewLine
            : existing.TrimEnd() + Environment.NewLine + Environment.NewLine + block + Environment.NewLine;
        File.WriteAllText(path, combined);
    }

    private void WriteProjectMetadata(ProjectProfile profile, ProjectLayout layout)
    {
        var metadata = new
        {
            schemaVersion = 2,
            projectName = profile.Name,
            editorPreset = profile.PresetId,
            publishMode = profile.PublishMode.ToString(),
            branch = profile.BranchName,
            repositorySubfolder = layout.RepositorySubfolder,
            repositoryFilesRoot = layout.RelativeRoot,
            historyFile = Path.GetRelativePath(profile.RepositoryPath, layout.HistoryPath).Replace('\\', '/'),
            includePatterns = profile.IncludePatterns,
            excludePatterns = profile.ExcludePatterns,
            publicExcludePatterns = profile.PublishMode == PublishMode.PublicMirror ? profile.PublicExcludePatterns : [],
            lfsPatterns = profile.LfsPatterns
        };
        Directory.CreateDirectory(layout.BridgeRoot);
        File.WriteAllText(layout.MetadataPath, JsonSerializer.Serialize(metadata, JsonOptions));
    }

    private void EnsureReadme(ProjectProfile profile, ProjectLayout layout)
    {
        var path = Path.Combine(profile.RepositoryPath, "README.md");
        if (File.Exists(path)) return;
        if (layout.IsGrouped)
        {
            File.WriteAllText(path, "# Creation Kit Project Collection\n\n" +
                "This grouped repository is maintained by CK Git Bridge. Each configured child project writes only to its own repository folder.\n\n" +
                "See [CK-PROJECTS.md](CK-PROJECTS.md) for the generated project index and backup histories.\n");
            return;
        }
        var mode = profile.PublishMode == PublishMode.PublicMirror ? "public mirror" : "full selected-file backup";
        File.WriteAllText(path, $"# {EscapeMarkdown(profile.Name)}\n\n" +
            $"This repository is a {mode} created by CK Git Bridge. Each commit represents a Creation Kit editing session or a manual snapshot.\n\n" +
            "Project files are stored under `ProjectFiles/`. Binary plugin and asset files can be restored from Git history, while source scripts remain directly reviewable.\n");
    }

    private void AppendHistory(ProjectProfile profile, ProjectLayout layout, SnapshotRequest request, IReadOnlyCollection<string> changed)
    {
        var path = layout.HistoryPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
            File.WriteAllText(path, $"# {EscapeMarkdown(profile.Name)} Backup History\n\n| Session | State | Files | Note |\n|---|---|---:|---|\n");
        var note = EscapeMarkdown(CleanNote(request.Note).Replace("\r", " ").Replace("\n", " "));
        File.AppendAllText(path,
            $"| {request.SessionStartedAt.ToLocalTime():yyyy-MM-dd HH:mm} | {EscapeMarkdown(request.SessionState)} | {changed.Count} | {note} |{Environment.NewLine}");
    }

    private void WriteProjectIndex(ProjectProfile profile)
    {
        var bridgeRoot = Path.Combine(profile.RepositoryPath, ".ckbridge");
        var metadataFiles = new List<string>();
        var rootMetadata = Path.Combine(bridgeRoot, "project.json");
        if (File.Exists(rootMetadata)) metadataFiles.Add(rootMetadata);
        var groupedMetadata = Path.Combine(bridgeRoot, "projects");
        if (Directory.Exists(groupedMetadata))
            metadataFiles.AddRange(Directory.EnumerateFiles(groupedMetadata, "project.json", SearchOption.AllDirectories));

        var projects = new List<IndexedProject>();
        foreach (var file in metadataFiles)
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var root = document.RootElement;
                var name = GetJsonString(root, "projectName") ?? "Unnamed project";
                var destination = GetJsonString(root, "repositorySubfolder") ?? "";
                var filesRoot = GetJsonString(root, "repositoryFilesRoot") ??
                                (destination.Length > 0 ? destination : "ProjectFiles");
                var historyFile = GetJsonString(root, "historyFile") ?? "CK-BACKUP-HISTORY.md";
                projects.Add(new IndexedProject(name, destination, filesRoot, historyFile));
            }
            catch { }
        }

        if (!projects.Any(x => x.Destination.Length > 0)) return;
        var path = Path.Combine(profile.RepositoryPath, "CK-PROJECTS.md");
        var output = new StringBuilder("# Creation Kit Projects\n\n")
            .AppendLine("This index is maintained automatically by CK Git Bridge.\n")
            .AppendLine("| Project | Repository folder | Backup history |")
            .AppendLine("|---|---|---|");
        foreach (var project in projects.DistinctBy(x => x.FilesRoot, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            output.Append("| ").Append(EscapeMarkdown(project.Name))
                .Append(" | [Open](<").Append(EscapeMarkdown(project.FilesRoot)).Append("/>)")
                .Append(" | [History](<").Append(EscapeMarkdown(project.HistoryFile)).Append(">) |")
                .AppendLine();
        }
        File.WriteAllText(path, output.ToString());
    }

    private static string? GetJsonString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static ManagedFileManifest LoadManifest(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<ManagedFileManifest>(File.ReadAllText(path), JsonOptions) ?? new ManagedFileManifest()
                : new ManagedFileManifest();
        }
        catch { return new ManagedFileManifest(); }
    }

    private static async Task CopyStableAsync(string source, string target, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var before = new FileInfo(source);
                var length = before.Length;
                var write = before.LastWriteTimeUtc;
                await Task.Delay(250, cancellationToken);
                before.Refresh();
                if (before.Length != length || before.LastWriteTimeUtc != write) continue;
                File.Copy(source, target, overwrite: true);
                File.SetLastWriteTimeUtc(target, write);
                return;
            }
            catch (IOException) when (attempt < 7) { await Task.Delay(350, cancellationToken); }
            catch (UnauthorizedAccessException) when (attempt < 7) { await Task.Delay(350, cancellationToken); }
        }
        throw new IOException($"The file remained busy and could not be copied: {source}");
    }

    private static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 128, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string SafeTargetPath(string root, string relative)
    {
        var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var normalizedRoot = NormalizeDirectory(root) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A selected path would escape the isolated repository.");
        return target;
    }

    private static void DeleteEmptyDirectories(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(x => x.Length))
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
    }

    private static bool IsInside(string parent, string child)
    {
        if (parent.Equals(child, StringComparison.OrdinalIgnoreCase)) return true;
        return child.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeDirectory(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string CleanNote(string value) => value.Trim().Length > 1000 ? value.Trim()[..1000] : value.Trim();
    private static string EscapeMarkdown(string value) => value.Replace("|", "\\|");
    private static string EscapeGitAttributePattern(string value) => value.Replace(" ", "[ ]");
    private static string FirstLine(string value) => value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Unknown Git error";

    private static ProjectLayout GetLayout(ProjectProfile profile)
    {
        var destination = NormalizeRepositorySubfolder(profile.RepositorySubfolder);
        if (destination.Length == 0)
        {
            var bridge = Path.Combine(profile.RepositoryPath, ".ckbridge");
            return new ProjectLayout(false, "root", "", "ProjectFiles",
                Path.Combine(profile.RepositoryPath, "ProjectFiles"), bridge,
                Path.Combine(bridge, "manifest.json"), Path.Combine(bridge, "project.json"),
                Path.Combine(profile.RepositoryPath, "CK-BACKUP-HISTORY.md"));
        }

        var storageKey = StorageKey(destination);
        var bridgeRoot = Path.Combine(profile.RepositoryPath, ".ckbridge", "projects", storageKey);
        return new ProjectLayout(true, storageKey, destination, destination,
            Path.Combine(profile.RepositoryPath, destination.Replace('/', Path.DirectorySeparatorChar)), bridgeRoot,
            Path.Combine(bridgeRoot, "manifest.json"), Path.Combine(bridgeRoot, "project.json"),
            Path.Combine(profile.RepositoryPath, "CK-BACKUP-HISTORY", storageKey + ".md"));
    }

    private static string StorageKey(string destination)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(destination.ToLowerInvariant())))
            .ToLowerInvariant()[..10];
        return Slug(destination) + "-" + hash;
    }

    private static string Slug(string value)
    {
        var slug = Regex.Replace(value.ToLowerInvariant().Replace('\\', '-').Replace('/', '-'), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) slug = "project";
        return slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    private sealed record ProjectLayout(bool IsGrouped, string StorageKey, string RepositorySubfolder,
        string RelativeRoot, string FilesRoot, string BridgeRoot, string ManifestPath, string MetadataPath,
        string HistoryPath);

    private sealed record IndexedProject(string Name, string Destination, string FilesRoot, string HistoryFile);
}
