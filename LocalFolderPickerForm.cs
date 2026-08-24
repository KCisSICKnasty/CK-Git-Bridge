// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Drawing;

namespace CKGitBridge;

public sealed class LocalFolderPickerForm : Form
{
    private readonly bool _allowNewFolder;
    private readonly TextBox _path = new() { Dock = DockStyle.Fill };
    private readonly ListView _folders = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Left };
    private readonly Button _use = new() { Text = "Use this folder", AutoSize = true };
    private int _navigationVersion;

    public string SelectedPath { get; private set; } = "";

    public LocalFolderPickerForm(string title, string initialPath, bool allowNewFolder)
    {
        _allowNewFolder = allowNewFolder;
        Text = title;
        Size = new Size(720, 520);
        MinimumSize = new Size(580, 400);
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Mono(9F);
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.White;
        ShowInTaskbar = false;

        BuildUi();
        UiTheme.StyleDialog(this, _use);
        _status.ForeColor = UiTheme.Muted;
        _use.Width = 136;
        WireEvents();
        Shown += async (_, _) => await InitializeAsync(initialPath);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 4, BackColor = UiTheme.Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.Controls.Add(new Label
        {
            Text = _allowNewFolder
                ? "Navigate to a parent folder or type a new folder path."
                : "Navigate to the folder containing the live mod files.",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 7)
        }, 0, 0);

        var navigation = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var up = new Button { Text = "Up", Width = 70 };
        var go = new Button { Text = "Go", Width = 70 };
        navigation.Controls.Add(up, 0, 0);
        navigation.Controls.Add(_path, 1, 0);
        navigation.Controls.Add(go, 2, 0);
        root.Controls.Add(navigation, 0, 1);

        _folders.Columns.Add("Folder", 620);
        root.Controls.Add(_folders, 0, 2);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(cancel, 1, 0);
        footer.Controls.Add(_use, 2, 0);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        CancelButton = cancel;

        up.Click += async (_, _) =>
        {
            var existing = ExistingDirectoryFor(_path.Text);
            var parent = existing is null ? null : Directory.GetParent(existing)?.FullName;
            if (parent is not null) await LoadDirectoryAsync(parent);
        };
        go.Click += async (_, _) => await NavigateAsync();
        _path.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await NavigateAsync();
        };
    }

    private void WireEvents()
    {
        _folders.ItemActivate += async (_, _) =>
        {
            if (_folders.SelectedItems.Count == 1 && _folders.SelectedItems[0].Tag is string folder)
                await LoadDirectoryAsync(folder);
        };
        _use.Click += (_, _) =>
        {
            var value = _path.Text.Trim().Trim('"');
            if (Directory.Exists(value))
            {
                SelectedPath = Path.GetFullPath(value);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (_allowNewFolder && Path.IsPathFullyQualified(value) && ExistingDirectoryFor(value) is not null)
            {
                SelectedPath = Path.GetFullPath(value);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            MessageBox.Show(this, _allowNewFolder
                    ? "Enter a full local path on an available drive. CK Git Bridge will create the missing folders."
                    : "Select an existing folder.",
                "Choose folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
    }

    private async Task InitializeAsync(string initialPath)
    {
        var existing = ExistingDirectoryFor(initialPath);
        var fallback = PresetCatalog.GetSteamLibraryRoots().FirstOrDefault() ??
                       Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        await LoadDirectoryAsync(existing ?? fallback);
        if (_allowNewFolder && !string.IsNullOrWhiteSpace(initialPath)) _path.Text = initialPath;
    }

    private async Task NavigateAsync()
    {
        var value = _path.Text.Trim().Trim('"');
        var existing = ExistingDirectoryFor(value);
        if (existing is not null)
        {
            await LoadDirectoryAsync(existing);
            if (_allowNewFolder && !Directory.Exists(value)) _path.Text = value;
        }
        else _status.Text = "That folder and its parent do not exist.";
    }

    private async Task LoadDirectoryAsync(string path)
    {
        var version = ++_navigationVersion;
        _path.Text = path;
        _folders.Items.Clear();
        _status.Text = "Loading folders…";
        IReadOnlyList<string> children;
        try
        {
            children = await Task.Run(() => Directory.EnumerateDirectories(path)
                .Where(IsVisibleLocalDirectory)
                .OrderBy(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase)
                .ToList());
        }
        catch (Exception ex)
        {
            if (version == _navigationVersion) _status.Text = "Could not open this folder: " + ex.Message;
            return;
        }
        if (version != _navigationVersion) return;

        _folders.BeginUpdate();
        foreach (var child in children)
        {
            var item = new ListViewItem(Path.GetFileName(child)) { Tag = child };
            _folders.Items.Add(item);
        }
        _folders.EndUpdate();
        _status.Text = $"{children.Count} folder(s). Double-click to open.";
    }

    private static string? ExistingDirectoryFor(string value)
    {
        var cleaned = value.Trim().Trim('"');
        if (Directory.Exists(cleaned)) return Path.GetFullPath(cleaned);
        var parent = Path.GetDirectoryName(cleaned.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        while (!string.IsNullOrWhiteSpace(parent))
        {
            if (Directory.Exists(parent)) return Path.GetFullPath(parent);
            var next = Path.GetDirectoryName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (next is null || next.Equals(parent, StringComparison.OrdinalIgnoreCase)) break;
            parent = next;
        }
        return null;
    }

    private static bool IsVisibleLocalDirectory(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0;
        }
        catch { return false; }
    }
}
