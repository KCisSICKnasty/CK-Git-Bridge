// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Drawing;

namespace CKGitBridge;

public sealed class EditorPickerForm : Form
{
    private readonly EditorPreset _preset;
    private readonly string _currentPath;
    private readonly ComboBox _detected = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _folder = new() { Dock = DockStyle.Fill };
    private readonly ListView _files = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
    private readonly TextBox _selection = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Left };
    private readonly Button _useButton = new() { Text = "Use this editor", AutoSize = true, Enabled = false };
    private int _navigationVersion;

    public string SelectedPath { get; private set; } = "";

    public EditorPickerForm(EditorPreset preset, string currentPath)
    {
        _preset = preset;
        _currentPath = currentPath;
        Text = "Choose Bethesda editor";
        Size = new Size(800, 590);
        MinimumSize = new Size(650, 460);
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Mono(9F);
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.White;
        ShowInTaskbar = false;

        BuildUi();
        UiTheme.StyleDialog(this, _useButton);
        _status.ForeColor = UiTheme.Muted;
        _useButton.Width = 136;
        WireEvents();
        Shown += async (_, _) => await InitializeAsync();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 7, BackColor = UiTheme.Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        root.Controls.Add(new Label
        {
            Text = "Detected editors",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 5)
        }, 0, 0);
        root.Controls.Add(_detected, 0, 1);
        root.Controls.Add(new Label
        {
            Text = "Browse local folders",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 9, 0, 4)
        }, 0, 2);

        var navigation = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var up = new Button { Text = "Up", Width = 70, Height = 28 };
        var go = new Button { Text = "Go", Width = 70, Height = 28 };
        navigation.Controls.Add(up, 0, 0);
        navigation.Controls.Add(_folder, 1, 0);
        navigation.Controls.Add(go, 2, 0);
        root.Controls.Add(navigation, 0, 3);

        _files.Columns.Add("Name", 470);
        _files.Columns.Add("Type", 160);
        root.Controls.Add(_files, 0, 4);

        var selected = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        selected.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        selected.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        selected.Controls.Add(new Label { Text = "Editor path", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        selected.Controls.Add(_selection, 1, 0);
        root.Controls.Add(selected, 0, 5);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(cancel, 1, 0);
        footer.Controls.Add(_useButton, 2, 0);
        root.Controls.Add(footer, 0, 6);

        Controls.Add(root);
        CancelButton = cancel;

        up.Click += async (_, _) =>
        {
            try
            {
                var parent = Directory.GetParent(_folder.Text)?.FullName;
                if (parent is not null) await LoadDirectoryAsync(parent);
            }
            catch { }
        };
        go.Click += async (_, _) => await NavigateFromTextAsync();
        _folder.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await NavigateFromTextAsync();
        };
    }

    private void WireEvents()
    {
        _detected.SelectedIndexChanged += async (_, _) =>
        {
            if (_detected.SelectedItem is not string path) return;
            SetSelection(path);
            var directory = Path.GetDirectoryName(path);
            if (directory is not null) await LoadDirectoryAsync(directory);
        };
        _files.ItemActivate += async (_, _) =>
        {
            if (_files.SelectedItems.Count != 1 || _files.SelectedItems[0].Tag is not BrowserItem item) return;
            if (item.IsDirectory) await LoadDirectoryAsync(item.FullPath);
            else SetSelection(item.FullPath);
        };
        _files.SelectedIndexChanged += (_, _) =>
        {
            if (_files.SelectedItems.Count == 1 && _files.SelectedItems[0].Tag is BrowserItem { IsDirectory: false } item)
                SetSelection(item.FullPath);
        };
        _selection.TextChanged += (_, _) => _useButton.Enabled = IsAllowedEditor(_selection.Text);
        _useButton.Click += (_, _) =>
        {
            var path = _selection.Text.Trim().Trim('"');
            if (!IsAllowedEditor(path))
            {
                MessageBox.Show(this, "Select an existing CreationKit.exe, GECK.exe, or another .exe for a custom editor profile.",
                    "Choose editor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SelectedPath = Path.GetFullPath(path);
            DialogResult = DialogResult.OK;
            Close();
        };
    }

    private async Task InitializeAsync()
    {
        _status.Text = "Searching Steam libraries…";
        IReadOnlyList<string> detected;
        try { detected = await Task.Run(() => PresetCatalog.FindEditors(_preset)); }
        catch { detected = []; }

        _detected.Items.Clear();
        foreach (var path in detected) _detected.Items.Add(path);
        _detected.Enabled = detected.Count > 0;

        var initialPath = File.Exists(_currentPath) ? _currentPath : detected.FirstOrDefault();
        if (initialPath is not null)
        {
            SetSelection(initialPath);
            _detected.SelectedItem = initialPath;
        }

        var initialFolder = initialPath is not null ? Path.GetDirectoryName(initialPath) :
            PresetCatalog.GetSteamLibraryRoots().FirstOrDefault() ?? Path.GetPathRoot(Environment.SystemDirectory)!;
        await LoadDirectoryAsync(initialFolder!);
        _status.Text = detected.Count > 0 ? $"Found {detected.Count} matching editor(s)." : "No editor detected; navigate or paste its full path.";
    }

    private async Task NavigateFromTextAsync()
    {
        var value = _folder.Text.Trim().Trim('"');
        if (File.Exists(value))
        {
            SetSelection(value);
            var parent = Path.GetDirectoryName(value);
            if (parent is not null) await LoadDirectoryAsync(parent);
        }
        else if (Directory.Exists(value)) await LoadDirectoryAsync(value);
        else _status.Text = "That local path does not exist.";
    }

    private async Task LoadDirectoryAsync(string path)
    {
        var version = ++_navigationVersion;
        _folder.Text = path;
        _files.Items.Clear();
        _status.Text = "Loading folder…";

        IReadOnlyList<BrowserItem> items;
        try
        {
            items = await Task.Run(() => ReadDirectory(path));
        }
        catch (Exception ex)
        {
            if (version == _navigationVersion) _status.Text = "Could not open this folder: " + ex.Message;
            return;
        }
        if (version != _navigationVersion) return;

        _files.BeginUpdate();
        foreach (var item in items)
        {
            var row = new ListViewItem(item.Name) { Tag = item };
            row.SubItems.Add(item.IsDirectory ? "Folder" : "Application");
            if (!item.IsDirectory && _preset.ExecutableNames.Contains(item.Name, StringComparer.OrdinalIgnoreCase))
            {
                row.Font = new Font(_files.Font, FontStyle.Bold);
                row.BackColor = Color.FromArgb(228, 230, 234);
            }
            _files.Items.Add(row);
        }
        _files.EndUpdate();
        _status.Text = $"{items.Count} item(s). Double-click a folder or application.";
    }

    private IReadOnlyList<BrowserItem> ReadDirectory(string path)
    {
        var results = new List<BrowserItem>();
        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            try
            {
                var attributes = File.GetAttributes(directory);
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                results.Add(new BrowserItem(Path.GetFileName(directory), directory, true));
            }
            catch { }
        }
        foreach (var file in Directory.EnumerateFiles(path, "*.exe"))
            results.Add(new BrowserItem(Path.GetFileName(file), file, false));
        return results.OrderByDescending(x => x.IsDirectory).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void SetSelection(string path)
    {
        _selection.Text = path;
        _selection.SelectionStart = _selection.TextLength;
    }

    private bool IsAllowedEditor(string path)
    {
        var cleaned = path.Trim().Trim('"');
        if (!File.Exists(cleaned) || !Path.GetExtension(cleaned).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        return _preset.Id == "custom" || _preset.ExecutableNames.Contains(Path.GetFileName(cleaned), StringComparer.OrdinalIgnoreCase);
    }

    private sealed record BrowserItem(string Name, string FullPath, bool IsDirectory);
}
