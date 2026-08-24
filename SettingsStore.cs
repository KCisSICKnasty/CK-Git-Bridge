// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Text.Json;

namespace CKGitBridge;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CK Git Bridge");

    public string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return NewSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions);
            return settings is null || settings.Projects.Count == 0 ? NewSettings() : settings;
        }
        catch
        {
            if (File.Exists(SettingsPath))
            {
                var backup = SettingsPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(SettingsPath, backup, overwrite: false);
            }
            return NewSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, SettingsPath, overwrite: true);
    }

    public void ExportProfile(ProjectProfile profile, string path)
    {
        var export = Clone(profile);
        export.Id = Guid.NewGuid();
        export.EditorPath = "";
        export.SourceRoot = "";
        export.RepositoryPath = "";
        export.RemoteUrl = "";
        export.GitAuthorName = "";
        export.GitAuthorEmail = "";
        export.ActiveSession = null;
        File.WriteAllText(path, JsonSerializer.Serialize(export, JsonOptions));
    }

    public ProjectProfile ImportProfile(string path)
    {
        var profile = JsonSerializer.Deserialize<ProjectProfile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidOperationException("The selected file is not a CK Git Bridge profile.");
        profile.Id = Guid.NewGuid();
        profile.ActiveSession = null;
        return profile;
    }

    public static ProjectProfile Clone(ProjectProfile profile) =>
        JsonSerializer.Deserialize<ProjectProfile>(JsonSerializer.Serialize(profile, JsonOptions), JsonOptions)!;

    private static AppSettings NewSettings()
    {
        var profile = PresetCatalog.CreateDefault();
        return new AppSettings { SelectedProjectId = profile.Id, Projects = [profile] };
    }
}
