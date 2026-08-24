// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CKGitBridge;

public sealed class MainForm : Form
{
    private const int WindowNcLeftButtonDown = 0x00A1;
    private static readonly IntPtr CaptionHitTarget = (IntPtr)2;
    private readonly SettingsStore _store = new();
    private readonly AppSettings _settings;
    private readonly ListBox _projects = new();
    private readonly TextBox _name = new();
    private readonly ComboBox _preset = new();
    private readonly TextBox _editorPath = new();
    private readonly TextBox _sourceRoot = new();
    private readonly TextBox _repositoryPath = new();
    private readonly TextBox _repositorySubfolder = new();
    private readonly TextBox _remoteUrl = new();
    private readonly TextBox _branch = new();
    private readonly TextBox _authorName = new();
    private readonly TextBox _authorEmail = new();
    private readonly ComboBox _publishMode = new();
    private readonly CheckBox _autoPush = new() { Text = "Push automatically when a session ends", AutoSize = true };
    private readonly CheckBox _sessionTags = new() { Text = "Create a restore tag for each session", AutoSize = true };
    private readonly CheckBox _publicHistory = new() { Text = "Generate a public-readable backup history", AutoSize = true };
    private readonly TextBox _includes = MultilineBox();
    private readonly TextBox _excludes = MultilineBox();
    private readonly TextBox _publicExcludes = MultilineBox();
    private readonly TextBox _lfsPatterns = MultilineBox();
    private readonly TextBox _sessionNote = new() { Multiline = true, Height = 70, ScrollBars = ScrollBars.Vertical };
    private readonly RichTextBox _activity = new() { ReadOnly = true, Dock = DockStyle.Fill, BackColor = Color.FromArgb(249, 250, 252), BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _status = new() { Text = "Ready", AutoSize = true, ForeColor = UiTheme.Muted, Padding = new Padding(0, 8, 0, 0) };
    private readonly Button _saveButton = ActionButton("Save project", Color.FromArgb(61, 96, 152));
    private readonly Button _testButton = ActionButton("Test setup", Color.FromArgb(94, 102, 115));
    private readonly Button _snapshotButton = ActionButton("Snapshot now", Color.FromArgb(87, 117, 76));
    private readonly Button _launchButton = ActionButton("Launch editor", Color.FromArgb(174, 92, 45));
    private readonly Button _pushButton = ActionButton("Retry push", Color.FromArgb(94, 102, 115));
    private readonly NotifyIcon _tray = new();
    private readonly DoubleBufferedPanel _contentHost = new() { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas };
    private readonly List<Control> _sections = [];
    private readonly List<SectionButton> _sectionButtons = [];
    private ProjectProfile? _current;
    private bool _loading;
    private bool _busy;
    private bool _allowExit;

    public MainForm()
    {
        _settings = _store.Load();
        Text = "CK Git Bridge";
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(930, 650);
        Size = new Size(1045, 765);
        StartPosition = FormStartPosition.CenterScreen;
        Font = UiTheme.Mono(9F);
        BackColor = UiTheme.Sidebar;
        DoubleBuffered = true;

        BuildUi();
        ConfigureTray();
        WireEvents();
        RefreshProjectList(_settings.SelectedProjectId);
        Shown += async (_, _) => await RecoverSessionsAsync();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(0), BackColor = UiTheme.Canvas };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(BuildSidebar(), 0, 0);

        var main = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = UiTheme.Canvas };
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        main.Controls.Add(BuildSectionBar(), 0, 0);
        main.Controls.Add(_contentHost, 0, 1);
        main.Controls.Add(BuildActionBar(), 0, 2);
        root.Controls.Add(main, 1, 0);

        _sections.AddRange([BuildSettingsTab(), BuildRulesTab(), BuildActivityTab()]);
        foreach (var section in _sections)
        {
            section.Visible = false;
            _contentHost.Controls.Add(section);
        }
        ShowSection(0);
    }

    private Control BuildSidebar()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Sidebar,
            Padding = new Padding(15, 15, 15, 14),
            ColumnCount = 1,
            RowCount = 3
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = new Label
        {
            Text = "C K   G I T   B R I D G E",
            ForeColor = UiTheme.White,
            Font = UiTheme.Logo(8F),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        title.MouseDown += BeginWindowDrag;
        _projects.Dock = DockStyle.Fill;
        _projects.BorderStyle = BorderStyle.None;
        _projects.BackColor = UiTheme.Slate;
        _projects.ForeColor = UiTheme.White;
        _projects.Font = UiTheme.Mono(9F);
        _projects.DisplayMember = nameof(ProjectProfile.DisplayName);
        _projects.IntegralHeight = false;
        _projects.DrawMode = DrawMode.OwnerDrawFixed;
        _projects.ItemHeight = 25;
        _projects.DrawItem += DrawProjectItem;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        var add = SidebarButton("New", primary: true);
        var addToGroup = SidebarButton("Add to group");
        var duplicate = SidebarButton("Duplicate");
        var import = SidebarButton("Import");
        var export = SidebarButton("Export");
        var delete = SidebarButton("Delete");
        add.Click += (_, _) => AddProject();
        addToGroup.Click += (_, _) => AddProjectToGroup();
        duplicate.Click += (_, _) => DuplicateProject();
        import.Click += (_, _) => ImportProfile();
        export.Click += (_, _) => ExportProfile();
        delete.Click += (_, _) => DeleteProject();
        buttons.Controls.AddRange([add, addToGroup, duplicate, import, export, delete]);

        panel.Controls.Add(title, 0, 0);
        panel.Controls.Add(buttons, 0, 1);
        panel.Controls.Add(_projects, 0, 2);
        return panel;
    }

    private Control BuildSectionBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Canvas,
            ColumnCount = 6,
            Padding = new Padding(12, 4, 8, 0)
        };
        bar.MouseDown += BeginWindowDrag;
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        foreach (var (label, index) in new[] { ("Project", 0), ("Files", 1), ("Activity", 2) })
        {
            var button = new SectionButton(label);
            var capturedIndex = index;
            button.Click += (_, _) => ShowSection(capturedIndex);
            _sectionButtons.Add(button);
            bar.Controls.Add(button, index, 0);
        }

        var minimize = WindowButton("—");
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        var close = WindowButton("×");
        close.Click += (_, _) => Close();
        bar.Controls.Add(minimize, 4, 0);
        bar.Controls.Add(close, 5, 0);
        return bar;
    }

    private Control BuildSettingsTab()
    {
        var page = NewPage();
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(19, 10, 20, 22), BackColor = UiTheme.Canvas };
        var content = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = UiTheme.Canvas };
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 15, BackColor = UiTheme.Canvas };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        foreach (var height in new[] { 58, 58, 58, 32, 58, 32, 58, 58, 32, 58, 32, 58, 58, 58, 58 })
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

        _name.PlaceholderText = "Name your project...";
        AddRow(grid, 0, "Project Name", _name);
        _preset.DropDownStyle = ComboBoxStyle.DropDownList;
        _preset.DataSource = PresetCatalog.All.ToList();
        _preset.DisplayMember = nameof(EditorPreset.DisplayName);
        AddRow(grid, 1, "Editor Preset", _preset);

        var browseEditor = SmallButton("Browse…");
        browseEditor.Click += (_, _) => BrowseEditor();
        _editorPath.PlaceholderText = "Path to CreationKit.exe...";
        AddRow(grid, 2, "Editor Program", _editorPath, browseEditor);
        var detect = SmallButton("Auto-detect");
        detect.Click += (_, _) => AutoDetectEditor();
        grid.Controls.Add(HelpLabel("Searches common Steam library locations."), 1, 3);
        grid.Controls.Add(detect, 2, 3);

        var browseSource = SmallButton("Browse…");
        browseSource.Click += (_, _) => BrowseFolder(_sourceRoot, "Choose the mod source folder", allowNewFolder: false);
        _sourceRoot.PlaceholderText = "Folder containing your mod files...";
        AddRow(grid, 4, "Mod Source", _sourceRoot, browseSource);
        AddHelp(grid, 5, "This can be a game Data folder, but the inclusion rules must name only files owned by the mod.");

        var browseRepo = SmallButton("Browse…");
        browseRepo.Click += (_, _) => BrowseFolder(_repositoryPath, "Choose the repository folder", allowNewFolder: true);
        _repositoryPath.PlaceholderText = "Local folder for the Git repository...";
        AddRow(grid, 6, "Repository", _repositoryPath, browseRepo);
        var useProjectName = SmallButton("Use name");
        useProjectName.Click += (_, _) => _repositorySubfolder.Text = _name.Text.Trim();
        _repositorySubfolder.PlaceholderText = "Optional folder inside a grouped repository...";
        AddRow(grid, 7, "Repo Subfolder", _repositorySubfolder, useProjectName);
        AddHelp(grid, 8, "Optional group folder. Files are copied directly here; sibling projects remain isolated.");
        _remoteUrl.PlaceholderText = "https://github.com/you/repository.git";
        AddRow(grid, 9, "Git Remote URL", _remoteUrl);
        AddHelp(grid, 10, "Optional. HTTPS and SSH remotes are supported. Credentials remain in Git Credential Manager.");
        _branch.PlaceholderText = "ck-backup";
        AddRow(grid, 11, "Backup Branch", _branch);
        _authorName.PlaceholderText = "Name shown in backup history...";
        AddRow(grid, 12, "Git Display Name", _authorName);
        _authorEmail.PlaceholderText = "Email shown in backup history...";
        AddRow(grid, 13, "Git Email", _authorEmail);

        _publishMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _publishMode.Items.AddRange(["Full selected-file backup", "Public mirror with extra exclusions"]);
        AddRow(grid, 14, "Publishing Mode", _publishMode);

        var options = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(149, 14, 0, 16), BackColor = UiTheme.Canvas };
        foreach (var option in new[] { _autoPush, _sessionTags, _publicHistory })
        {
            option.ForeColor = UiTheme.White;
            option.BackColor = UiTheme.Canvas;
            option.Font = UiTheme.Mono(8.5F);
            option.Margin = new Padding(0, 5, 0, 5);
        }
        options.Controls.Add(_autoPush, 0, 0);
        options.Controls.Add(_sessionTags, 0, 1);
        options.Controls.Add(_publicHistory, 0, 2);
        content.Controls.Add(grid, 0, 0);
        content.Controls.Add(options, 0, 1);
        scroll.Controls.Add(content);
        page.Controls.Add(scroll);
        return page;
    }

    private Control BuildRulesTab()
    {
        var page = NewPage();
        var container = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 10, 18, 8), ColumnCount = 2, RowCount = 2, BackColor = UiTheme.Canvas };
        container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        container.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        container.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        container.Controls.Add(RuleGroup("Included mod paths", "One relative path or wildcard per line. Broad include-all rules are blocked.", _includes), 0, 0);
        container.Controls.Add(RuleGroup("Always excluded", "Base-game masters, logs, caches, and other files that should never be copied.", _excludes), 1, 0);
        container.Controls.Add(RuleGroup("Extra public exclusions", "Applied only in Public Mirror mode; useful for private source and licensed assets.", _publicExcludes), 0, 1);
        container.Controls.Add(RuleGroup("Git LFS patterns", "Large binary asset types stored through Git LFS.", _lfsPatterns), 1, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(20, 7, 0, 8), BackColor = UiTheme.Canvas };
        var safeRules = SmallButton("Generate safe project rules", 190);
        safeRules.Click += (_, _) => GenerateSafeRules();
        var resetSafety = SmallButton("Reset safety defaults", 165);
        resetSafety.Click += (_, _) => ResetSafetyRules();
        actions.Controls.AddRange([safeRules, resetSafety]);
        page.Controls.Add(container);
        page.Controls.Add(actions);
        return page;
    }

    private Control BuildActivityTab()
    {
        var page = NewPage();
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(23, 14, 23, 20), RowCount = 5, ColumnCount = 1, BackColor = UiTheme.Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(SectionLabel("SESSION NOTE (OPTIONAL)"), 0, 0);
        _sessionNote.Dock = DockStyle.Fill;
        UiTheme.StyleInput(_sessionNote);
        layout.Controls.Add(_sessionNote, 0, 1);
        var links = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 7, 0, 0), BackColor = UiTheme.Canvas };
        var openLocal = SmallButton("Open repository", 130);
        var openRemote = SmallButton("View remote", 110);
        var openHistory = SmallButton("Open history", 110);
        openLocal.Click += (_, _) => OpenLocalRepository();
        openRemote.Click += (_, _) => OpenRemoteRepository();
        openHistory.Click += (_, _) => OpenHistory();
        links.Controls.AddRange([openLocal, openRemote, openHistory]);
        layout.Controls.Add(links, 0, 2);
        layout.Controls.Add(SectionLabel("RECENT ACTIVITY", new Padding(0, 12, 0, 6)), 0, 3);
        _activity.BackColor = UiTheme.Sidebar;
        _activity.ForeColor = UiTheme.White;
        _activity.BorderStyle = BorderStyle.None;
        _activity.Font = UiTheme.Mono(8.5F);
        layout.Controls.Add(_activity, 0, 4);
        page.Controls.Add(layout);
        return page;
    }

    private Control BuildActionBar()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas, Padding = new Padding(17, 8, 14, 9), ColumnCount = 6 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 5; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.Controls.Add(_status, 0, 0);
        panel.Controls.Add(_saveButton, 1, 0);
        panel.Controls.Add(_testButton, 2, 0);
        panel.Controls.Add(_snapshotButton, 3, 0);
        panel.Controls.Add(_pushButton, 4, 0);
        panel.Controls.Add(_launchButton, 5, 0);
        return panel;
    }

    private void WireEvents()
    {
        _projects.SelectedIndexChanged += (_, _) => ProjectSelectionChanged();
        _saveButton.Click += (_, _) => SaveCurrent(showConfirmation: true);
        _testButton.Click += async (_, _) => await TestSetupAsync();
        _snapshotButton.Click += async (_, _) => await SnapshotAsync(pushOverride: false, "manual snapshot", DateTimeOffset.Now);
        _pushButton.Click += async (_, _) => await SnapshotAsync(pushOverride: true, "manual push retry", DateTimeOffset.Now);
        _launchButton.Click += async (_, _) => await LaunchEditorAsync();
        FormClosing += MainFormClosing;
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
                _tray.ShowBalloonTip(1500, "CK Git Bridge", "Still running in the notification area.", ToolTipIcon.Info);
            }
        };
    }

    private void BeginWindowDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || WindowState != FormWindowState.Normal) return;
        ReleaseCapture();
        SendMessage(Handle, WindowNcLeftButtonDown, CaptionHitTarget, IntPtr.Zero);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, IntPtr data);

    private void ConfigureTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show", null, (_, _) => ShowFromTray());
        menu.Items.Add("Exit", null, (_, _) => ExitFromTray());
        _tray.Icon = SystemIcons.Application;
        _tray.Text = "CK Git Bridge";
        _tray.Visible = true;
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    private void RefreshProjectList(Guid? selectId)
    {
        _loading = true;
        _projects.DataSource = null;
        _projects.DataSource = _settings.Projects;
        _projects.DisplayMember = nameof(ProjectProfile.DisplayName);
        var index = Math.Max(0, _settings.Projects.FindIndex(x => x.Id == selectId));
        if (_settings.Projects.Count > 0) _projects.SelectedIndex = index;
        _loading = false;
        ProjectSelectionChanged();
    }

    private void ProjectSelectionChanged()
    {
        if (_loading) return;
        if (_current is not null) SaveFieldsTo(_current);
        _current = _projects.SelectedItem as ProjectProfile;
        if (_current is null) return;
        _settings.SelectedProjectId = _current.Id;
        LoadFieldsFrom(_current);
        _store.Save(_settings);
    }

    private void LoadFieldsFrom(ProjectProfile p)
    {
        _loading = true;
        _name.Text = p.Name;
        _preset.SelectedItem = PresetCatalog.Get(p.PresetId);
        _editorPath.Text = p.EditorPath;
        _sourceRoot.Text = p.SourceRoot;
        _repositoryPath.Text = p.RepositoryPath;
        _repositorySubfolder.Text = p.RepositorySubfolder;
        _remoteUrl.Text = p.RemoteUrl;
        _branch.Text = p.BranchName;
        _authorName.Text = p.GitAuthorName;
        _authorEmail.Text = p.GitAuthorEmail;
        _publishMode.SelectedIndex = p.PublishMode == PublishMode.PublicMirror ? 1 : 0;
        _autoPush.Checked = p.AutoPush;
        _sessionTags.Checked = p.CreateSessionTags;
        _publicHistory.Checked = p.GeneratePublicHistory;
        _includes.Lines = p.IncludePatterns.ToArray();
        _excludes.Lines = p.ExcludePatterns.ToArray();
        _publicExcludes.Lines = p.PublicExcludePatterns.ToArray();
        _lfsPatterns.Lines = p.LfsPatterns.ToArray();
        _sessionNote.Text = "";
        _loading = false;
    }

    private void SaveFieldsTo(ProjectProfile p)
    {
        if (_loading) return;
        p.Name = _name.Text.Trim();
        if (_preset.SelectedItem is EditorPreset preset) p.PresetId = preset.Id;
        p.EditorPath = _editorPath.Text.Trim();
        p.SourceRoot = _sourceRoot.Text.Trim();
        p.RepositoryPath = _repositoryPath.Text.Trim();
        p.RepositorySubfolder = _repositorySubfolder.Text.Trim();
        p.RemoteUrl = _remoteUrl.Text.Trim();
        p.BranchName = string.IsNullOrWhiteSpace(_branch.Text) ? "ck-backup" : _branch.Text.Trim();
        p.GitAuthorName = _authorName.Text.Trim();
        p.GitAuthorEmail = _authorEmail.Text.Trim();
        p.PublishMode = _publishMode.SelectedIndex == 1 ? PublishMode.PublicMirror : PublishMode.FullBackup;
        p.AutoPush = _autoPush.Checked;
        p.CreateSessionTags = _sessionTags.Checked;
        p.GeneratePublicHistory = _publicHistory.Checked;
        p.IncludePatterns = CleanLines(_includes);
        p.ExcludePatterns = CleanLines(_excludes);
        p.PublicExcludePatterns = CleanLines(_publicExcludes);
        p.LfsPatterns = CleanLines(_lfsPatterns);
    }

    private void SaveCurrent(bool showConfirmation)
    {
        if (_current is null) return;
        SaveFieldsTo(_current);
        _store.Save(_settings);
        RefreshProjectList(_current.Id);
        SetStatus(showConfirmation ? "Project settings saved." : "Ready", false);
    }

    private async Task TestSetupAsync()
    {
        if (!TryBeginWork()) return;
        try
        {
            SaveCurrent(false);
            var profile = CurrentOrThrow();
            ValidateSiblingConfiguration(profile);
            var service = new BackupService(Log);
            await service.ValidateProfileAsync(profile, requireEditor: true);
            await new GitClient(Log).EnsureRepositoryAsync(profile);
            SetStatus("Setup is valid and the repository is ready.", false);
            Log("Setup test passed.");
        }
        catch (Exception ex) { ShowError(ex); }
        finally { EndWork(); }
    }

    private async Task SnapshotAsync(bool pushOverride, string state, DateTimeOffset started)
    {
        if (!TryBeginWork()) return;
        try
        {
            SaveCurrent(false);
            var profile = CurrentOrThrow();
            ValidateSiblingConfiguration(profile);
            var result = await new BackupService(Log).CreateSnapshotAsync(
                new SnapshotRequest(profile, state, _sessionNote.Text, started, pushOverride));
            SetStatus(result.Message, !result.Pushed && !string.IsNullOrWhiteSpace(profile.RemoteUrl));
            Log(result.Message);
            if (result.CreatedCommit) _sessionNote.Clear();
        }
        catch (Exception ex) { ShowError(ex); }
        finally { EndWork(); }
    }

    private async Task LaunchEditorAsync()
    {
        if (!TryBeginWork()) return;
        Process? process = null;
        var started = DateTimeOffset.Now;
        try
        {
            SaveCurrent(false);
            var profile = CurrentOrThrow();
            ValidateSiblingConfiguration(profile);
            await new BackupService(Log).ValidateProfileAsync(profile, requireEditor: true);

            process = Process.Start(new ProcessStartInfo(profile.EditorPath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(profile.EditorPath)!
            }) ?? throw new InvalidOperationException("The editor could not be started.");

            profile.ActiveSession = new ActiveSession { ProcessId = process.Id, StartedAt = started, Note = _sessionNote.Text };
            _store.Save(_settings);
            SetStatus("Editor session active. The backup will run when it closes.", false);
            Log($"Started {PresetCatalog.Get(profile.PresetId).DisplayName} (process {process.Id}).");
            await process.WaitForExitAsync();
            var state = process.ExitCode == 0 ? "normal editor exit" : $"editor exit code {process.ExitCode}";
            Log("The editor closed; waiting for files to settle.");
            var result = await new BackupService(Log).CreateSnapshotAsync(
                new SnapshotRequest(profile, state, profile.ActiveSession.Note, started));
            profile.ActiveSession = null;
            _store.Save(_settings);
            SetStatus(result.Message, !result.Pushed && !string.IsNullOrWhiteSpace(profile.RemoteUrl));
            Log(result.Message);
            _sessionNote.Clear();
            if (!Visible) _tray.ShowBalloonTip(3000, "CK Git Bridge", result.Message, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            if (process is null && _current is not null) _current.ActiveSession = null;
            _store.Save(_settings);
            ShowError(ex);
        }
        finally
        {
            process?.Dispose();
            EndWork();
        }
    }

    private async Task RecoverSessionsAsync()
    {
        foreach (var profile in _settings.Projects.Where(x => x.ActiveSession is not null).ToList())
        {
            var session = profile.ActiveSession!;
            try
            {
                Process? process = null;
                try { process = Process.GetProcessById(session.ProcessId); } catch { }
                if (process is not null && !process.HasExited)
                {
                    Log($"Reattached to the active {profile.Name} editor session.");
                    await process.WaitForExitAsync();
                    process.Dispose();
                }
                Log($"Recovering the unfinished {profile.Name} session…");
                var result = await new BackupService(Log).CreateSnapshotAsync(
                    new SnapshotRequest(profile, "recovered after CK Git Bridge restart", session.Note, session.StartedAt));
                profile.ActiveSession = null;
                _store.Save(_settings);
                Log(result.Message);
                SetStatus(result.Message, !result.Pushed && !string.IsNullOrWhiteSpace(profile.RemoteUrl));
            }
            catch (Exception ex)
            {
                Log($"Recovery for {profile.Name} is still pending: {ex.Message}");
                SetStatus("A previous session still needs recovery. See Activity.", true);
            }
        }
    }

    private void AddProject()
    {
        if (_current is not null) SaveFieldsTo(_current);
        var profile = PresetCatalog.CreateDefault();
        profile.Name = "New CK Project";
        _settings.Projects.Add(profile);
        _store.Save(_settings);
        RefreshProjectList(profile.Id);
    }

    private void AddProjectToGroup()
    {
        if (_current is null)
        {
            AddProject();
            return;
        }

        SaveFieldsTo(_current);
        var child = SettingsStore.Clone(_current);
        child.Id = Guid.NewGuid();
        child.Name = "New child project";
        child.RepositorySubfolder = "New child project";
        child.IncludePatterns = [];
        child.ActiveSession = null;
        _settings.Projects.Add(child);
        _store.Save(_settings);
        RefreshProjectList(child.Id);
        SetStatus("Group child created. Rename it, set its subfolder, and generate its file rules.", false);
    }

    private void DuplicateProject()
    {
        if (_current is null) return;
        SaveFieldsTo(_current);
        var copy = SettingsStore.Clone(_current);
        copy.Id = Guid.NewGuid();
        copy.Name += " Copy";
        copy.RepositoryPath = "";
        copy.RepositorySubfolder = "";
        copy.RemoteUrl = "";
        copy.ActiveSession = null;
        _settings.Projects.Add(copy);
        _store.Save(_settings);
        RefreshProjectList(copy.Id);
    }

    private void DeleteProject()
    {
        if (_current is null || _settings.Projects.Count <= 1)
        {
            MessageBox.Show(this, "At least one project must remain.", "CK Git Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, $"Remove the project profile “{_current.Name}”?\n\nNo mod or repository files will be deleted.",
                "Remove project", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _settings.Projects.Remove(_current);
        _current = null;
        _store.Save(_settings);
        RefreshProjectList(_settings.Projects[0].Id);
    }

    private void ImportProfile()
    {
        using var dialog = new OpenFileDialog { Filter = "CK Git Bridge profile|*.ckgb.json|JSON files|*.json", Title = "Import project profile" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var profile = _store.ImportProfile(dialog.FileName);
            _settings.Projects.Add(profile);
            _store.Save(_settings);
            RefreshProjectList(profile.Id);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ExportProfile()
    {
        if (_current is null) return;
        SaveFieldsTo(_current);
        using var dialog = new SaveFileDialog
        {
            Filter = "CK Git Bridge profile|*.ckgb.json",
            FileName = SafeFileName(_current.Name) + ".ckgb.json",
            Title = "Export shareable project profile"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _store.ExportProfile(_current, dialog.FileName);
            SetStatus("Shareable profile exported without paths, credentials, or remote details.", false);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void GenerateSafeRules()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            MessageBox.Show(this, "Enter the mod's file stem as the project name first, then adjust the generated paths if needed.",
                "Generate rules", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_includes.Lines.Any(x => !string.IsNullOrWhiteSpace(x)) &&
            MessageBox.Show(this, "Replace the current inclusion rules with safe rules based on the project name?",
                "Generate rules", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _includes.Lines = PresetCatalog.CreateSafeIncludes(_name.Text).ToArray();
    }

    private void ResetSafetyRules()
    {
        var preset = _preset.SelectedItem as EditorPreset ?? PresetCatalog.All[0];
        _excludes.Lines = preset.DefaultExcludes;
        _publicExcludes.Lines = preset.DefaultPublicExcludes;
        _lfsPatterns.Lines = preset.DefaultLfsPatterns;
        SetStatus("Safety exclusions and Git LFS defaults restored.", false);
    }

    private void AutoDetectEditor()
    {
        var preset = _preset.SelectedItem as EditorPreset ?? PresetCatalog.All[0];
        var detected = PresetCatalog.TryFindEditor(preset);
        if (detected is null)
            MessageBox.Show(this, "No matching Steam installation was found. Use Browse to select the editor manually.",
                "Auto-detect", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
        {
            _editorPath.Text = detected;
            if (string.IsNullOrWhiteSpace(_sourceRoot.Text)) _sourceRoot.Text = Path.Combine(Path.GetDirectoryName(detected)!, "Data");
            SetStatus("Editor installation detected.", false);
        }
    }

    private void BrowseEditor()
    {
        var preset = _preset.SelectedItem as EditorPreset ?? PresetCatalog.All[0];
        using var dialog = new EditorPickerForm(preset, _editorPath.Text);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _editorPath.Text = dialog.SelectedPath;
        if (string.IsNullOrWhiteSpace(_sourceRoot.Text))
            _sourceRoot.Text = Path.Combine(Path.GetDirectoryName(dialog.SelectedPath)!, "Data");
        SetStatus("Editor selected.", false);
    }

    private void OpenLocalRepository()
    {
        SaveCurrent(false);
        if (_current is null || !Directory.Exists(_current.RepositoryPath))
        {
            MessageBox.Show(this, "The repository folder does not exist yet. Test the setup or create a snapshot first.",
                "Open repository", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Process.Start(new ProcessStartInfo(_current.RepositoryPath) { UseShellExecute = true });
    }

    private void OpenHistory()
    {
        SaveCurrent(false);
        if (_current is null) return;
        var history = BackupService.GetHistoryPath(_current);
        if (!File.Exists(history))
        {
            MessageBox.Show(this, "A readable history will appear after the first changed-file snapshot.",
                "Open history", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Process.Start(new ProcessStartInfo(history) { UseShellExecute = true });
    }

    private void OpenRemoteRepository()
    {
        SaveCurrent(false);
        if (_current is null || string.IsNullOrWhiteSpace(_current.RemoteUrl))
        {
            MessageBox.Show(this, "Add a Git remote URL first.", "View remote", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var url = ToBrowsableRemoteUrl(_current.RemoteUrl);
        if (url is null)
        {
            MessageBox.Show(this, "This remote is not a browser-viewable GitHub, GitLab, Bitbucket, or HTTPS address.",
                "View remote", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private bool TryBeginWork()
    {
        if (_busy) return false;
        _busy = true;
        SetButtonsEnabled(false);
        Cursor = Cursors.WaitCursor;
        return true;
    }

    private void EndWork()
    {
        _busy = false;
        SetButtonsEnabled(true);
        Cursor = Cursors.Default;
    }

    private void SetButtonsEnabled(bool enabled)
    {
        _saveButton.Enabled = enabled;
        _testButton.Enabled = enabled;
        _snapshotButton.Enabled = enabled;
        _pushButton.Enabled = enabled;
        _launchButton.Enabled = enabled;
    }

    private ProjectProfile CurrentOrThrow() => _current ?? throw new InvalidOperationException("Select a project first.");

    private void ValidateSiblingConfiguration(ProjectProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.RepositoryPath)) return;
        var repository = Path.GetFullPath(profile.RepositoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var destination = BackupService.NormalizeRepositorySubfolder(profile.RepositorySubfolder);
        foreach (var sibling in _settings.Projects.Where(x => x.Id != profile.Id && !string.IsNullOrWhiteSpace(x.RepositoryPath)))
        {
            var siblingRepository = Path.GetFullPath(sibling.RepositoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!repository.Equals(siblingRepository, StringComparison.OrdinalIgnoreCase)) continue;

            var siblingDestination = BackupService.NormalizeRepositorySubfolder(sibling.RepositorySubfolder);
            if (destination.Equals(siblingDestination, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"“{sibling.Name}” already uses this repository subfolder. Every grouped project needs a unique destination.");
            if (!profile.BranchName.Equals(sibling.BranchName, StringComparison.Ordinal))
                throw new InvalidOperationException($"Grouped project “{sibling.Name}” uses a different branch. Projects sharing a local repository must use the same backup branch.");
            if (!string.IsNullOrWhiteSpace(profile.RemoteUrl) && !string.IsNullOrWhiteSpace(sibling.RemoteUrl) &&
                !profile.RemoteUrl.Equals(sibling.RemoteUrl, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Grouped project “{sibling.Name}” uses a different remote URL. Projects sharing a local repository must use the same remote.");
        }
    }

    private void Log(string message)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(message)); return; }
        _activity.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        _activity.SelectionStart = _activity.TextLength;
        _activity.ScrollToCaret();
    }

    private void SetStatus(string message, bool warning)
    {
        if (InvokeRequired) { BeginInvoke(() => SetStatus(message, warning)); return; }
        _status.Text = message;
        _status.ForeColor = warning ? UiTheme.Warning : UiTheme.Muted;
    }

    private void ShowError(Exception ex)
    {
        Log("Error: " + ex.Message);
        SetStatus(ex.Message, true);
        MessageBox.Show(this, ex.Message, "CK Git Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void MainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_current is not null) SaveFieldsTo(_current);
        _store.Save(_settings);
        if (!_allowExit && _settings.Projects.Any(x => x.ActiveSession is not null) && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(2000, "CK Git Bridge", "An editor session is still being watched.", ToolTipIcon.Info);
            return;
        }
        _tray.Visible = false;
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitFromTray()
    {
        if (_settings.Projects.Any(x => x.ActiveSession is not null) &&
            MessageBox.Show(this, "An editor session is still active. Exit anyway? The session will be recovered the next time CK Git Bridge opens.",
                "Exit CK Git Bridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _allowExit = true;
        Close();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int dropShadow = 0x00020000;
            var parameters = base.CreateParams;
            parameters.ClassStyle |= dropShadow;
            return parameters;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var oldRegion = Region;
        Region = WindowState == FormWindowState.Maximized
            ? new Region(ClientRectangle)
            : UiTheme.RoundedRegion(ClientRectangle, 11);
        oldRegion?.Dispose();
    }

    protected override void WndProc(ref Message message)
    {
        const int wmNcHitTest = 0x0084;
        const int htClient = 1;
        const int htCaption = 2;
        const int htLeft = 10;
        const int htRight = 11;
        const int htTop = 12;
        const int htTopLeft = 13;
        const int htTopRight = 14;
        const int htBottom = 15;
        const int htBottomLeft = 16;
        const int htBottomRight = 17;

        base.WndProc(ref message);
        if (message.Msg != wmNcHitTest || message.Result.ToInt32() != htClient || WindowState == FormWindowState.Maximized) return;

        var packed = message.LParam.ToInt64();
        var point = PointToClient(new Point(unchecked((short)(packed & 0xffff)), unchecked((short)((packed >> 16) & 0xffff))));
        const int grip = 7;
        var left = point.X <= grip;
        var right = point.X >= ClientSize.Width - grip;
        var top = point.Y <= grip;
        var bottom = point.Y >= ClientSize.Height - grip;
        if (left && top) message.Result = (IntPtr)htTopLeft;
        else if (right && top) message.Result = (IntPtr)htTopRight;
        else if (left && bottom) message.Result = (IntPtr)htBottomLeft;
        else if (right && bottom) message.Result = (IntPtr)htBottomRight;
        else if (left) message.Result = (IntPtr)htLeft;
        else if (right) message.Result = (IntPtr)htRight;
        else if (top) message.Result = (IntPtr)htTop;
        else if (bottom) message.Result = (IntPtr)htBottom;
        else if (point.Y < 45) message.Result = (IntPtr)htCaption;
    }

    private void ShowSection(int index)
    {
        if (index < 0 || index >= _sections.Count) return;
        for (var i = 0; i < _sections.Count; i++)
        {
            _sections[i].Visible = i == index;
            _sectionButtons[i].Active = i == index;
        }
        _sections[index].BringToFront();
    }

    private void DrawProjectItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _projects.Items.Count) return;
        var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        using var background = new SolidBrush(selected ? UiTheme.SlateHover : UiTheme.Slate);
        e.Graphics.FillRectangle(background, e.Bounds);
        var profile = (ProjectProfile)_projects.Items[e.Index];
        var prefix = string.IsNullOrWhiteSpace(profile.RepositorySubfolder) ? "> " : "  > ";
        var color = selected ? UiTheme.White : Color.FromArgb(205, 207, 211);
        var textBounds = new Rectangle(e.Bounds.X + 7, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 10), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, prefix + profile.DisplayName, _projects.Font, textBounds, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private static Control NewPage() => new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas };

    private static TextBox MultilineBox() => new()
    {
        Multiline = true,
        Dock = DockStyle.Fill,
        ScrollBars = ScrollBars.Both,
        AcceptsReturn = true,
        AcceptsTab = true,
        WordWrap = false,
        Font = UiTheme.Mono(8.5F),
        BackColor = Color.White,
        ForeColor = UiTheme.Ink,
        BorderStyle = BorderStyle.None
    };

    private static Control RuleGroup(string title, string help, Control content)
    {
        var group = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(7), BackColor = UiTheme.Divider };
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = UiTheme.Divider };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(SectionLabel(title.ToUpperInvariant()), 0, 0);
        panel.Controls.Add(new Label { Text = help, Dock = DockStyle.Fill, ForeColor = UiTheme.Muted, Font = UiTheme.Mono(8F) }, 0, 1);
        content.Margin = new Padding(0);
        panel.Controls.Add(content, 0, 2);
        group.Controls.Add(panel);
        return group;
    }

    private static void AddRow(TableLayoutPanel grid, int row, string label, Control control, Control? third = null)
    {
        grid.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = UiTheme.White,
            Font = UiTheme.Mono(9.5F),
            Margin = new Padding(0, 0, 6, 0)
        }, 0, row);
        UiTheme.StyleInput(control);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(4, 9, 8, 9);
        grid.Controls.Add(control, 1, row);
        if (third is not null)
        {
            third.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            grid.Controls.Add(third, 2, row);
        }
    }

    private static void AddHelp(TableLayoutPanel grid, int row, string text)
    {
        grid.Controls.Add(HelpLabel(text), 1, row);
        grid.SetColumnSpan(grid.GetControlFromPosition(1, row)!, 2);
    }

    private static Label HelpLabel(string text) => new()
    {
        Text = text,
        ForeColor = UiTheme.Muted,
        Font = UiTheme.Mono(7.8F),
        AutoSize = true,
        Anchor = AnchorStyles.Left
    };

    private static Label SectionLabel(string text, Padding? margin = null) => new()
    {
        Text = text,
        ForeColor = UiTheme.White,
        Font = UiTheme.Mono(8.5F),
        AutoSize = true,
        Margin = margin ?? new Padding(0, 0, 0, 6)
    };

    private static Button ActionButton(string text, Color color)
    {
        var button = new Button { Text = text, Width = Math.Max(90, text.Length * 8 + 24), Margin = new Padding(5, 0, 0, 0) };
        UiTheme.StyleButton(button, primary: text.Equals("Launch editor", StringComparison.OrdinalIgnoreCase), height: 34);
        return button;
    }

    private static Button SmallButton(string text, int width = 112)
    {
        var button = new Button { Text = text, Width = width, Margin = new Padding(5, 5, 0, 5) };
        UiTheme.StyleButton(button, height: 36);
        return button;
    }

    private static Button SidebarButton(string text, bool primary = false)
    {
        var button = new Button { Text = text, Width = 160, Margin = new Padding(0, 0, 0, 2), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(11, 0, 0, 0) };
        UiTheme.StyleButton(button, primary, 30);
        button.BackColor = primary ? UiTheme.White : UiTheme.Slate;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.White : UiTheme.SlateHover;
        return button;
    }

    private static Button WindowButton(string text)
    {
        var button = new Button { Text = text, Dock = DockStyle.Fill, Margin = new Padding(0), Font = UiTheme.Mono(10F) };
        UiTheme.StyleButton(button, height: 36);
        button.BackColor = UiTheme.Canvas;
        button.FlatAppearance.MouseOverBackColor = text == "×" ? Color.FromArgb(160, 70, 70) : UiTheme.Divider;
        return button;
    }

    private static List<string> CleanLines(TextBox box) => box.Lines
        .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private void BrowseFolder(TextBox target, string title, bool allowNewFolder)
    {
        var initial = target.Text;
        if (string.IsNullOrWhiteSpace(initial) && !allowNewFolder && File.Exists(_editorPath.Text))
            initial = Path.Combine(Path.GetDirectoryName(_editorPath.Text)!, "Data");
        if (string.IsNullOrWhiteSpace(initial) && allowNewFolder)
            initial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CK Git Backups", SafeFileName(_name.Text));
        using var dialog = new LocalFolderPickerForm(title, initial, allowNewFolder);
        if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.SelectedPath;
    }

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static string? ToBrowsableRemoteUrl(string remote)
    {
        var value = remote.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return value.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? value[..^4] : value;

        var match = System.Text.RegularExpressions.Regex.Match(value,
            "^(?:ssh://)?git@(?<host>[^:/]+)[:/](?<path>.+?)(?:\\.git)?$");
        return match.Success ? $"https://{match.Groups["host"].Value}/{match.Groups["path"].Value}" : null;
    }
}
