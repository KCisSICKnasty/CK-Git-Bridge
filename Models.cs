// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Text.Json.Serialization;

namespace CKGitBridge;

public enum PublishMode
{
    FullBackup,
    PublicMirror
}

public sealed class ProjectProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New CK Project";
    public string PresetId { get; set; } = "starfield";
    public string EditorPath { get; set; } = "";
    public string SourceRoot { get; set; } = "";
    public string RepositoryPath { get; set; } = "";
    public string RepositorySubfolder { get; set; } = "";
    public string RemoteUrl { get; set; } = "";
    public string BranchName { get; set; } = "ck-backup";
    public string GitAuthorName { get; set; } = "";
    public string GitAuthorEmail { get; set; } = "";
    public PublishMode PublishMode { get; set; } = PublishMode.FullBackup;
    public bool AutoPush { get; set; } = true;
    public bool CreateSessionTags { get; set; } = true;
    public bool GeneratePublicHistory { get; set; } = true;
    public List<string> IncludePatterns { get; set; } = [];
    public List<string> ExcludePatterns { get; set; } = [];
    public List<string> PublicExcludePatterns { get; set; } = [];
    public List<string> LfsPatterns { get; set; } = [];
    public ActiveSession? ActiveSession { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Unnamed project" : Name;
}

public sealed class ActiveSession
{
    public int ProcessId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public string Note { get; set; } = "";
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public Guid? SelectedProjectId { get; set; }
    public List<ProjectProfile> Projects { get; set; } = [];
}

public sealed record EditorPreset(
    string Id,
    string DisplayName,
    string[] SteamAppIds,
    string[] SteamFolderHints,
    string[] ExecutableNames,
    string[] DefaultExcludes,
    string[] DefaultPublicExcludes,
    string[] DefaultLfsPatterns);

public sealed record SnapshotRequest(
    ProjectProfile Profile,
    string SessionState,
    string Note,
    DateTimeOffset SessionStartedAt,
    bool PushOverride = false);

public sealed record SnapshotResult(
    bool CreatedCommit,
    bool Pushed,
    string? CommitHash,
    int ChangedFileCount,
    string Message);

public sealed class ManagedFileManifest
{
    public int SchemaVersion { get; set; } = 1;
    public List<ManagedFile> Files { get; set; } = [];
}

public sealed record ManagedFile(string RelativePath, long Length, long LastWriteUtcTicks, string Sha256);
