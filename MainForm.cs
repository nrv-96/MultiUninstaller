using System.Diagnostics;
using System.Text;

namespace MultiUninstaller;

/// <summary>
/// Main window: lists installed programs with checkboxes and runs a one-by-one silent uninstall batch,
/// then offers a review pass over leftover files / registry entries.
/// </summary>
public sealed class MainForm : Form
{
    private readonly List<InstalledApp> _apps = new();
    private string _filter = "";
    private bool _showSystemComponents;
    private string _sortColumn = nameof(InstalledApp.Name);
    private bool _sortAscending = true;

    private bool _busy;
    private UninstallRunner? _runner;

    private DataGridView _grid = null!;
    private TextBox _filterBox = null!;
    private CheckBox _showSystemCheck = null!;
    private CheckBox _killProcessesCheck = null!;
    private CheckBox _scanLeftoversCheck = null!;
    private Button _refreshButton = null!;
    private Button _selectAllButton = null!;
    private Button _deselectAllButton = null!;
    private Button _uninstallButton = null!;
    private Button _stopButton = null!;
    private ProgressBar _progressBar = null!;
    private Label _progressLabel = null!;
    private TextBox _logBox = null!;
    private ToolStripStatusLabel _appsStatus = null!;
    private ToolStripStatusLabel _selectedStatus = null!;
    private ToolStripStatusLabel _adminStatus = null!;
    private SplitContainer _split = null!;
    private StatusStrip _statusStrip = null!;
    private CheckBox _darkModeCheck = null!;

    public MainForm()
    {
        Text = "MultiUninstaller — batch silent uninstaller";
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Width = Math.Min(S(1080), workArea.Width);
        Height = Math.Min(S(700), workArea.Height);
        MinimumSize = new Size(Math.Min(S(960), workArea.Width), Math.Min(S(560), workArea.Height));
        StartPosition = FormStartPosition.CenterScreen;

        Log.Message += OnLogMessage;
        Log.Write("Session started.");

        BuildUi();
        Theme.Apply(this);
        Load += (_, _) =>
        {
            Theme.ApplyTitleBar(this, Theme.IsDark);
            try
            {
                _split.Panel1MinSize = S(160);
                _split.Panel2MinSize = S(130);
                _split.SplitterDistance = Math.Max(_split.Panel1MinSize, _split.Height - S(185));
            }
            catch (Exception ex)
            {
                Log.Write($"Could not size the splitter: {ex.Message}");
            }
            RefreshApps();
        };
        FormClosing += OnFormClosing;
    }

    // ─────────────────────────────────────────────────────────────────────
    // UI construction
    // ─────────────────────────────────────────────────────────────────────

    private void BuildUi()
    {
        // Status strip (dock bottom) — added first so it claims its edge.
        _statusStrip = new StatusStrip { LayoutStyle = ToolStripLayoutStyle.Table };
        _appsStatus = new ToolStripStatusLabel("Apps: …");
        _selectedStatus = new ToolStripStatusLabel("Selected: 0");
        _adminStatus = new ToolStripStatusLabel(Environment.IsPrivilegedProcess ? "Administrator" : "Not elevated — some uninstallers may fail")
        {
            ForeColor = Environment.IsPrivilegedProcess ? Color.FromArgb(0, 128, 0) : Color.FromArgb(180, 80, 0),
            Tag = "fixed"
        };
        _statusStrip.Items.AddRange(new ToolStripItem[] { _appsStatus, new ToolStripSeparator(), _selectedStatus, new ToolStripSeparator(), _adminStatus });

        // ── Top bar: three rows hosted in a TableLayoutPanel so items align to
        //    their cell centers, never overlap, and never crush each other. ──
        var topPanel = new Panel { Dock = DockStyle.Top, Height = S(148), Padding = new Padding(S(10), S(8), S(10), S(8)) };

        var topLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1
        };
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 34));
        topLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        topLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 33));

        // Row 0: filter + options
        var row0 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row0.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row0.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        row0.Controls.Add(new Label
        {
            Text = "Filter:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, S(8), 0)
        }, 0, 0);

        _filterBox = new TextBox
        {
            Width = S(320),
            Anchor = AnchorStyles.Left,
            PlaceholderText = "Type to filter by name or publisher…",
            Margin = new Padding(0, 0, S(10), 0)
        };
        _filterBox.TextChanged += (_, _) => { _filter = _filterBox.Text ?? ""; ReloadGrid(); };
        row0.Controls.Add(_filterBox, 1, 0);

        _showSystemCheck = new CheckBox
        {
            Text = "Show system components",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, S(12), 0)
        };
        _showSystemCheck.CheckedChanged += (_, _) => { _showSystemComponents = _showSystemCheck.Checked; ReloadGrid(); };
        row0.Controls.Add(_showSystemCheck, 2, 0);

        _refreshButton = MakeButton("⟳ Refresh", (_, _) => RefreshApps());
        row0.Controls.Add(_refreshButton, 3, 0);

        _darkModeCheck = new CheckBox
        {
            Text = "Dark mode",
            AutoSize = true,
            Checked = Theme.IsDark,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty
        };
        _darkModeCheck.CheckedChanged += (_, _) =>
        {
            Theme.Set(_darkModeCheck.Checked);
            Theme.Apply(this); // re-themes everything, including the title bar
        };
        row0.Controls.Add(_darkModeCheck, 5, 0);

        // Row 1: selection helpers + the main action button
        var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _selectAllButton = MakeButton("Select shown", (_, _) => SetVisibleSelection(true));
        _deselectAllButton = MakeButton("Deselect shown", (_, _) => SetVisibleSelection(false));
        row1.Controls.Add(_selectAllButton, 0, 0);
        row1.Controls.Add(_deselectAllButton, 1, 0);
        row1.Controls.Add(new Label
        {
            Text = "│",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.Silver,
            Margin = new Padding(S(6), 0, S(12), 0)
        }, 2, 0);

        _uninstallButton = new Button
        {
            Text = "Uninstall selected (0)…",
            AutoSize = false,
            Height = S(32),
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            Tag = "accent",
            Enabled = false,
            Font = new Font(Font, FontStyle.Bold)
        };
        _uninstallButton.Width = MeasureButtonWidth(_uninstallButton.Text, _uninstallButton.Font, S(44));
        _uninstallButton.Click += OnUninstallClick;
        row1.Controls.Add(_uninstallButton, 4, 0);

        // Row 2: batch options
        var row2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row2.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _killProcessesCheck = new CheckBox
        {
            Text = "Stop running processes of selected apps first",
            AutoSize = true,
            Checked = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, S(14), 0)
        };
        row2.Controls.Add(_killProcessesCheck, 0, 0);

        _scanLeftoversCheck = new CheckBox
        {
            Text = "Scan leftovers afterwards",
            AutoSize = true,
            Checked = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, S(14), 0)
        };
        row2.Controls.Add(_scanLeftoversCheck, 1, 0);

        topLayout.Controls.Add(row0, 0, 0);
        topLayout.Controls.Add(row1, 0, 1);
        topLayout.Controls.Add(row2, 0, 2);
        topPanel.Controls.Add(topLayout);

        // Splitter: grid on top, log + progress at the bottom.
        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            FixedPanel = FixedPanel.Panel2,
            SplitterWidth = S(6)
        };

        _grid = MakeAppsGrid();
        _split.Panel1.Controls.Add(_grid);

        // Panel 2: log header row, log box, progress row.
        var logHeader = new Panel { Dock = DockStyle.Top, Height = S(34), Padding = new Padding(S(6), S(3), S(6), S(1)) };
        var logHeaderLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        logHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logHeaderLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        logHeaderLayout.Controls.Add(new Label
        {
            Text = "Activity log",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font(Font, FontStyle.Bold),
            Margin = Padding.Empty
        }, 0, 0);

        var openLogButton = MakeSmallButton("Open log file", (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.LogFilePath}\"") { UseShellExecute = true }); } catch { /* ignore */ }
        });
        logHeaderLayout.Controls.Add(openLogButton, 2, 0);

        var clearLogButton = MakeSmallButton("Clear", (_, _) => _logBox.Clear());
        clearLogButton.Margin = new Padding(6, 0, 0, 0);
        logHeaderLayout.Controls.Add(clearLogButton, 3, 0);

        logHeader.Controls.Add(logHeaderLayout);

        _logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.FromArgb(212, 212, 212),
            Font = new Font("Consolas", 9f),
            BorderStyle = BorderStyle.None,
            Tag = "fixed" // console look in both themes
        };

        var progressRow = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = S(44), ColumnCount = 3, RowCount = 1, Padding = new Padding(S(6), S(2), S(6), S(2)) };
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _progressLabel = new Label { Text = "Ready.", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, S(8), 0), ForeColor = Color.DimGray };
        _progressBar = new ProgressBar
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Height = S(14),
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous,
            Margin = new Padding(0, 0, S(8), 0)
        };
        _stopButton = MakeButton("Stop after current app", (_, _) => OnStopRequested());
        _stopButton.Enabled = false;
        progressRow.Controls.Add(_progressLabel, 0, 0);
        progressRow.Controls.Add(_progressBar, 1, 0);
        progressRow.Controls.Add(_stopButton, 2, 0);

        _split.Panel2.Controls.Add(_logBox);
        _split.Panel2.Controls.Add(logHeader);
        _split.Panel2.Controls.Add(progressRow);

        // WinForms docks in reverse z-order (last added docks first), so the Fill control
        // must be added FIRST, then the docked edge strips — never the other way around.
        Controls.Add(_split);       // Fill — added first so it docks LAST into the remaining space
        Controls.Add(topPanel);     // Top
        Controls.Add(_statusStrip); // Bottom
    }

    private Button MakeButton(string text, EventHandler handler)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Height = S(32),
            FlatStyle = FlatStyle.System,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, S(6), 0)
        };
        button.Width = MeasureButtonWidth(text, button.Font, S(28));
        button.Click += handler;
        return button;
    }

    private Button MakeSmallButton(string text, EventHandler handler)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Height = S(24),
            FlatStyle = FlatStyle.System,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty
        };
        button.Width = MeasureButtonWidth(text, button.Font, S(20));
        button.Click += handler;
        return button;
    }

    private static int MeasureButtonWidth(string text, Font font, int extraPadding) =>
        TextRenderer.MeasureText(text, font).Width + extraPadding;

    /// <summary>Scales a 96-DPI design pixel to the current DPI (150% → ×1.5, based on font metrics).</summary>
    private int S(int value) => (int)Math.Round(value * Math.Max(1f, Font.Height / 15f));

    private DataGridView MakeAppsGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AlternatingRowsDefaultCellStyle = { BackColor = Color.FromArgb(247, 249, 251) },
            GridColor = Color.Gainsboro,
            EnableHeadersVisualStyles = false,
            EditMode = DataGridViewEditMode.EditOnEnter,
            ShowCellToolTips = true
        };
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(233, 237, 241);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.EnableResizing;
        grid.ColumnHeadersHeight = S(32);
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ScrollBars = ScrollBars.Vertical;
        grid.RowTemplate.Height = S(30);

        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = nameof(InstalledApp.Selected), HeaderText = "", Width = S(40), MinimumWidth = S(40) });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.Name), HeaderText = "App", MinimumWidth = S(160), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.Publisher), HeaderText = "Publisher", Width = S(165), ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.Version), HeaderText = "Version", Width = S(110), ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.SizeText), HeaderText = "Size", Width = S(100), ReadOnly = true });
        grid.Columns[^1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.InstallDateText), HeaderText = "Installed", Width = S(115), ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(InstalledApp.Source), HeaderText = "Source", Width = S(115), ReadOnly = true });

        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += (_, e) => { if (e.ColumnIndex == 0) UpdateSelectionUi(); };
        grid.ColumnHeaderMouseClick += OnColumnHeaderMouseClick;
        grid.CellDoubleClick += OnCellDoubleClick;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open install folder", null, (_, _) => OpenInstallFolder());
        menu.Items.Add("Copy silent uninstall command", null, (_, _) => CopySilentCommand());
        grid.ContextMenuStrip = menu;
        menu.Opening += (_, e) =>
        {
            var app = CurrentRowApp();
            menu.Items[0].Enabled = app != null && Directory.Exists(app.InstallLocation);
            menu.Items[1].Enabled = app != null;
        };

        return grid;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Data loading & grid behavior
    // ─────────────────────────────────────────────────────────────────────

    private void RefreshApps()
    {
        if (_busy) return;
        _appsStatus.Text = "Scanning…";
        Cursor = Cursors.WaitCursor;
        try
        {
            _apps.Clear();
            _apps.AddRange(AppEnumerator.Enumerate(_showSystemComponents));
            Log.Write($"Found {_apps.Count} installed program(s).");
            ReloadGrid();
        }
        catch (Exception ex)
        {
            Log.Write($"✗ Failed to enumerate installed programs: {ex.Message}");
            MessageBox.Show(this, "Could not enumerate installed programs:\n\n" + ex.Message, "MultiUninstaller", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private IEnumerable<InstalledApp> VisibleApps()
    {
        IEnumerable<InstalledApp> query = _apps;
        if (!string.IsNullOrWhiteSpace(_filter))
        {
            var f = _filter.Trim();
            query = query.Where(a =>
                a.Name.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                a.Publisher.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                a.Version.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        return (_sortColumn, _sortAscending) switch
        {
            (nameof(InstalledApp.Publisher), true) => query.OrderBy(a => a.Publisher, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.Publisher), false) => query.OrderByDescending(a => a.Publisher, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.Version), true) => query.OrderBy(a => a.Version, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.Version), false) => query.OrderByDescending(a => a.Version, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.EstimatedSizeKb), true) => query.OrderBy(a => a.EstimatedSizeKb),
            (nameof(InstalledApp.EstimatedSizeKb), false) => query.OrderByDescending(a => a.EstimatedSizeKb),
            (nameof(InstalledApp.SizeText), true) => query.OrderBy(a => a.EstimatedSizeKb),
            (nameof(InstalledApp.SizeText), false) => query.OrderByDescending(a => a.EstimatedSizeKb),
            (nameof(InstalledApp.InstallDateSortKey), true) => query.OrderBy(a => a.InstallDateSortKey, StringComparer.Ordinal),
            (nameof(InstalledApp.InstallDateSortKey), false) => query.OrderByDescending(a => a.InstallDateSortKey, StringComparer.Ordinal),
            (nameof(InstalledApp.Source), true) => query.OrderBy(a => a.Source, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.Source), false) => query.OrderByDescending(a => a.Source, StringComparer.OrdinalIgnoreCase),
            (nameof(InstalledApp.Selected), true) => query.OrderBy(a => a.Selected),
            (nameof(InstalledApp.Selected), false) => query.OrderByDescending(a => a.Selected),
            (_, true) => query.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            (_, false) => query.OrderByDescending(a => a.Name, StringComparer.OrdinalIgnoreCase)
        };
    }

    private void ReloadGrid()
    {
        var list = VisibleApps().ToList();
        // Keep selection objects stable: DataSource holds the same references, so Selected survives rebinding.
        _grid.DataSource = list;
        _appsStatus.Text = $"Apps: {list.Count} shown / {_apps.Count} total";
        UpdateSelectionUi();
    }

    private void SetVisibleSelection(bool value)
    {
        if (_busy) return;
        foreach (var app in VisibleApps())
            app.Selected = value;
        ReloadGrid();
    }

    private void UpdateSelectionUi()
    {
        var selected = _apps.Count(a => a.Selected);
        _selectedStatus.Text = $"Selected: {selected}";
        _uninstallButton.Text = $"Uninstall selected ({selected})…";
        _uninstallButton.Width = MeasureButtonWidth(_uninstallButton.Text, _uninstallButton.Font, S(44));
        _uninstallButton.Enabled = selected > 0 && !_busy;
    }

    private void OnColumnHeaderMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        var column = _grid.Columns[e.ColumnIndex];
        var property = column.DataPropertyName;
        if (string.IsNullOrEmpty(property)) return;

        if (_sortColumn == property)
            _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = property;
            _sortAscending = true;
        }
        ReloadGrid();
    }

    private void OnCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (_busy || e.RowIndex < 0 || e.ColumnIndex == 0) return;
        if (e.RowIndex < _grid.Rows.Count && _grid.Rows[e.RowIndex].DataBoundItem is InstalledApp app)
        {
            app.Selected = !app.Selected;
            _grid.InvalidateRow(e.RowIndex);
            _grid.RefreshEdit();
            UpdateSelectionUi();
        }
    }

    private InstalledApp? CurrentRowApp() =>
        _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].DataBoundItem as InstalledApp : null;

    private void OpenInstallFolder()
    {
        var app = CurrentRowApp();
        if (app == null || !Directory.Exists(app.InstallLocation)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{app.InstallLocation}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Could not open install folder: {ex.Message}"); }
    }

    private void CopySilentCommand()
    {
        var app = CurrentRowApp();
        if (app == null) return;
        try
        {
            var command = SilentCommandBuilder.Build(app);
            Clipboard.SetText($"\"{command.FileName}\" {command.Arguments}");
            Log.Write($"Copied silent uninstall command for {app.Name} to the clipboard.");
        }
        catch (Exception ex) { Log.Write($"Could not copy command: {ex.Message}"); }
    }

    // ─────────────────────────────────────────────────────────────────────
    // Uninstall batch
    // ─────────────────────────────────────────────────────────────────────

    private async void OnUninstallClick(object? sender, EventArgs e)
    {
        var targets = _apps.Where(a => a.Selected).ToList();
        if (targets.Count == 0 || _busy) return;

        var preview = string.Join("\n", targets.Take(12).Select(a => "  • " + a.Name));
        if (targets.Count > 12) preview += $"\n  … and {targets.Count - 12} more";

        var answer = MessageBox.Show(this,
            $"About to silently uninstall {targets.Count} app(s), one by one:\n\n{preview}\n\n" +
            "Each app's own uninstaller will be run with silent switches.\n" +
            "There is no undo — make sure you have no unsaved work in those apps.\n\n" +
            "Continue?",
            "Confirm batch uninstall",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (answer != DialogResult.Yes) return;

        SetBusyState(true);
        _runner = new UninstallRunner();
        _stopButton.Enabled = true;
        _progressBar.Maximum = targets.Count;
        _progressBar.Value = 0;
        _progressLabel.Text = $"Starting {targets.Count} uninstall(s)…";

        var killProcesses = _killProcessesCheck.Checked;
        var scanAfterwards = _scanLeftoversCheck.Checked;
        List<UninstallResult> results;

        try
        {
            results = await Task.Run(() => _runner.RunAsync(targets, killProcesses, Log.Write, OnBatchProgress)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Write($"✗ Batch failed unexpectedly: {ex.Message}");
            results = new List<UninstallResult>();
        }

        SetBusyState(false);
        _runner = null;
        _stopButton.Enabled = false;

        var succeeded = results.Where(r => r.Success).ToList();
        var failed = results.Where(r => !r.Success && !r.Skipped).ToList();
        var skipped = results.Count(r => r.Skipped);

        // Drop succeeded apps from the list; keep failures so the user can inspect/retry.
        foreach (var result in succeeded)
        {
            result.App.Selected = false;
            _apps.Remove(result.App);
        }
        ReloadGrid();

        var summary = new StringBuilder();
        summary.AppendLine("Batch uninstall finished.");
        summary.AppendLine();
        summary.AppendLine($"Succeeded: {succeeded.Count}");
        summary.AppendLine($"Failed:    {failed.Count}");
        summary.AppendLine($"Skipped:   {skipped}");
        if (failed.Count > 0)
        {
            summary.AppendLine();
            summary.AppendLine("Failed apps:");
            foreach (var f in failed.Take(12))
                summary.AppendLine($"  • {f.App.Name} — {f.Note}");
            if (failed.Count > 12) summary.AppendLine($"  … and {failed.Count - 12} more");
        }

        Log.Write(summary.ToString().Replace(Environment.NewLine, " "));
        MessageBox.Show(this, summary.ToString(), "MultiUninstaller — summary",
            MessageBoxButtons.OK,
            failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

        if (scanAfterwards && succeeded.Count > 0)
            await ScanAndOfferCleanup(succeeded.Select(r => r.App).ToList());
    }

    private void OnBatchProgress(int done, int total, string name)
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() =>
        {
            _progressBar.Maximum = Math.Max(1, total);
            _progressBar.Value = Math.Min(done, _progressBar.Maximum);
            _progressLabel.Text = done >= total ? "Batch finished." : $"({done + 1}/{total}) {name}…";
        });
    }

    private async Task ScanAndOfferCleanup(List<InstalledApp> succeededApps)
    {
        _progressLabel.Text = "Scanning for leftover data…";
        Cursor = Cursors.WaitCursor;
        List<LeftoverItem> items;
        try
        {
            items = await Task.Run(() => LeftoverScanner.Scan(succeededApps, Log.Write)).ConfigureAwait(true);
        }
        finally
        {
            Cursor = Cursors.Default;
            _progressLabel.Text = "Ready.";
        }

        Log.Write($"Leftover scan found {items.Count} candidate item(s).");
        if (items.Count == 0)
        {
            MessageBox.Show(this,
                "No leftover data was found for the uninstalled apps.\n\n(Checked: Roaming, Local, LocalLow, ProgramData, Temp, Start Menu, install folders, and registry.)",
                "MultiUninstaller — cleanup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var review = new LeftoverReviewForm(items);
        review.ShowDialog(this);
    }

    private void OnStopRequested()
    {
        if (_runner == null || !_busy) return;
        _runner.RequestCancel();
        _stopButton.Enabled = false;
        Log.Write("Stop requested — the current app will finish, then the batch will stop.");
    }

    private void SetBusyState(bool busy)
    {
        _busy = busy;
        _refreshButton.Enabled = !busy;
        _filterBox.Enabled = !busy;
        _showSystemCheck.Enabled = !busy;
        _selectAllButton.Enabled = !busy;
        _deselectAllButton.Enabled = !busy;
        _killProcessesCheck.Enabled = !busy;
        _scanLeftoversCheck.Enabled = !busy;
        _grid.Enabled = !busy;
        _uninstallButton.Enabled = !busy && _apps.Any(a => a.Selected);
        if (!busy)
        {
            _progressBar.Value = _progressBar.Maximum;
            _progressLabel.Text = "Ready.";
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_busy) return;
        e.Cancel = true;
        MessageBox.Show(this,
            "An uninstall batch is currently running.\n\nClick \"Stop after current app\" and wait for it to finish, then close the window.",
            "MultiUninstaller", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnLogMessage(string message)
    {
        if (IsHandleCreated)
            BeginInvoke(() =>
            {
                _logBox.AppendText(message + Environment.NewLine);
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.ScrollToCaret();
            });
    }
}
