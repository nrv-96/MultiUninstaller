using System.ComponentModel;
using System.Diagnostics;

namespace MultiUninstaller;

/// <summary>
/// Review dialog shown after an uninstall batch. Lists every leftover candidate with a checkbox;
/// nothing is deleted until the user clicks "Delete selected". File-system items go to the Recycle Bin.
/// </summary>
public sealed class LeftoverReviewForm : Form
{
    private readonly BindingList<LeftoverItem> _items;
    private readonly BindingSource _bindingSource = new();
    private readonly DataGridView _grid = new();
    private Label _totalSizeLabel = new();
    private Label _noteLabel = new();
    private Button _deleteButton = new();
    private Button _openExplorerButton = new();

    public LeftoverReviewForm(IReadOnlyList<LeftoverItem> items)
    {
        if (items.Count == 0)
            throw new ArgumentException("At least one item is required.", nameof(items));

        _items = new BindingList<LeftoverItem>(items.ToList());
        BuildUi();
        Theme.Apply(this);
        Load += (_, _) => Theme.ApplyTitleBar(this, Theme.IsDark);
        Log.Write($"Leftover review opened with {_items.Count} candidate item(s).");
    }

    private void BuildUi()
    {
        Text = "MultiUninstaller — Leftover cleanup";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(S(1020), S(620));
        MinimumSize = new Size(S(820), S(460));

        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = S(86),
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(S(10), S(8), S(10), S(6))
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        topBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new Label
        {
            Text = "Leftover data found — review and uncheck anything you want to keep.",
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, 10f, FontStyle.Bold),
            Margin = new Padding(0, S(4), 0, S(8))
        };
        topBar.Controls.Add(heading, 0, 0);

        var buttonRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty
        };
        buttonRow.Controls.Add(MakeTopButton("Select all", (_, _) => SetAllChecked(true)));
        buttonRow.Controls.Add(MakeTopButton("Select none", (_, _) => SetAllChecked(false)));
        buttonRow.Controls.Add(MakeTopButton("Add folder…", (_, _) => AddCustomPath(folder: true)));
        buttonRow.Controls.Add(MakeTopButton("Add file…", (_, _) => AddCustomPath(folder: false)));
        _openExplorerButton = MakeTopButton("Open in Explorer", (_, _) => OpenSelectedInExplorer());
        buttonRow.Controls.Add(_openExplorerButton);
        topBar.Controls.Add(buttonRow, 0, 1);

        _grid.Dock = DockStyle.Fill;
        _grid.AutoGenerateColumns = false;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = true;
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 250);
        _grid.GridColor = Color.Gainsboro;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(233, 237, 241);
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.RowTemplate.Height = S(28);
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;

        _bindingSource.DataSource = _items;

        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            DataPropertyName = nameof(LeftoverItem.Checked),
            HeaderText = "",
            Width = S(40),
            MinimumWidth = S(40),
            ReadOnly = false
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(LeftoverItem.AppName),
            HeaderText = "App",
            Width = S(190),
            ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(LeftoverItem.KindText),
            HeaderText = "Kind",
            Width = S(110),
            ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(LeftoverItem.Path),
            HeaderText = "Location",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            ReadOnly = true
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(LeftoverItem.SizeText),
            HeaderText = "Size",
            Width = S(90),
            ReadOnly = true
        });
        _grid.Columns[^1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        _grid.DataSource = _bindingSource;

        // Commit checkbox edits immediately so clicks register without leaving the cell.
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.ColumnIndex == 0) UpdateFooter();
        };
        _grid.SelectionChanged += (_, _) => UpdateExplorerButton();

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = S(74),
            ColumnCount = 4,
            RowCount = 2,
            Padding = new Padding(S(10), S(4), S(10), S(8))
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 55));

        _totalSizeLabel = new Label
        {
            Text = "0 items selected",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font, FontStyle.Bold)
        };
        footer.Controls.Add(_totalSizeLabel, 0, 0);
        footer.SetColumnSpan(_totalSizeLabel, 4);

        _noteLabel = new Label
        {
            Text = "Folders and files are moved to the Recycle Bin. Registry keys are deleted permanently.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray
        };
        footer.Controls.Add(_noteLabel, 0, 1);

        var skipButton = new Button
        {
            Text = "Skip — keep everything",
            AutoSize = false,
            Height = S(30),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(S(6), 0, S(6), 0),
            FlatStyle = FlatStyle.System,
            DialogResult = DialogResult.Cancel
        };
        skipButton.Width = MeasureWidth(skipButton.Text, skipButton.Font, S(26));
        footer.Controls.Add(skipButton, 1, 1);

        _deleteButton = new Button
        {
            Text = "Delete selected",
            AutoSize = false,
            Height = S(30),
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            Tag = "accent",
            Font = new Font(Font, FontStyle.Bold)
        };
        _deleteButton.Width = MeasureWidth(_deleteButton.Text, _deleteButton.Font, S(34));
        _deleteButton.Click += (_, _) => DeleteSelected();
        footer.Controls.Add(_deleteButton, 2, 1);

        CancelButton = skipButton;

        Controls.Add(_grid);      // Fill first so it docks last into the leftover space
        Controls.Add(topBar);     // Top
        Controls.Add(footer);     // Bottom

        UpdateFooter();
        UpdateExplorerButton();
    }

    private Button MakeTopButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Height = S(28),
            FlatStyle = FlatStyle.System,
            Margin = new Padding(0, S(2), S(6), S(2))
        };
        button.Width = MeasureWidth(text, button.Font, S(24));
        button.Click += onClick;
        return button;
    }

    private static int MeasureWidth(string text, Font font, int extraPadding) =>
        TextRenderer.MeasureText(text, font).Width + extraPadding;

    /// <summary>Scales a 96-DPI design pixel to the current DPI (150% → ×1.5, based on font metrics).</summary>
    private int S(int value) => (int)Math.Round(value * Math.Max(1f, Font.Height / 15f));

    private void SetAllChecked(bool value)
    {
        foreach (var item in _items) item.Checked = value;
        _bindingSource.ResetBindings(false);
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        var checkedItems = _items.Where(i => i.Checked).ToList();
        long bytes = checkedItems.Sum(i => Math.Max(0, i.SizeBytes));
        long unknownCount = checkedItems.Count(i => i.SizeBytes < 0);

        _totalSizeLabel.Text = checkedItems.Count == 0
            ? "No items selected"
            : $"{checkedItems.Count} item(s) selected  ·  {AppEnumerator.FormatSize(bytes)}" +
              (unknownCount > 0 ? $"  (+{unknownCount} without size info)" : "");

        _deleteButton.Text = $"Delete selected ({checkedItems.Count})";
        _deleteButton.Width = MeasureWidth(_deleteButton.Text, _deleteButton.Font, S(34));
        _deleteButton.Enabled = checkedItems.Count > 0;
    }

    private void UpdateExplorerButton()
    {
        var selected = _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.DataBoundItem as LeftoverItem).Where(i => i != null).Cast<LeftoverItem>().ToList();
        _openExplorerButton.Enabled = selected.Count == 1 && selected[0].CanOpenInExplorer;
    }

    private void OpenSelectedInExplorer()
    {
        var item = _grid.SelectedRows.Cast<DataGridViewRow>().FirstOrDefault()?.DataBoundItem as LeftoverItem;
        if (item?.CanOpenInExplorer != true) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write($"  Could not open Explorer for '{item.Path}': {ex.Message}");
        }
    }

    private void AddCustomPath(bool folder)
    {
        string? path = null;
        if (folder)
        {
            using var dialog = new FolderBrowserDialog { Description = "Add a leftover folder to delete" };
            if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.SelectedPath;
        }
        else
        {
            using var dialog = new OpenFileDialog { Title = "Add a leftover file to delete", CheckFileExists = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.FileName;
        }

        if (path == null) return;

        long size = -1;
        try
        {
            size = folder ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
                          : new FileInfo(path).Length;
        }
        catch { /* size stays unknown */ }

        _items.Add(new LeftoverItem
        {
            AppName = "(added manually)",
            Kind = folder ? LeftoverKind.Folder : LeftoverKind.File,
            Path = path,
            SizeBytes = size,
            Checked = true
        });
        _bindingSource.ResetBindings(false);
        UpdateFooter();
        Log.Write($"  Added manually: {path}");
    }

    private void DeleteSelected()
    {
        var targets = _items.Where(i => i.Checked).ToList();
        if (targets.Count == 0) return;

        var registryCount = targets.Count(i => i.Kind == LeftoverKind.RegistryKey);
        var preview = string.Join("\n", targets.Take(10).Select(i => $"  • {i.KindText}: {i.Path}"));
        if (targets.Count > 10) preview += $"\n  … and {targets.Count - 10} more";

        var answer = MessageBox.Show(this,
            $"Delete {targets.Count} item(s)?\n\n{preview}\n\n" +
            (registryCount > 0
                ? $"{registryCount} registry key(s) will be deleted permanently.\nFile-system items go to the Recycle Bin.\n\n"
                : "File-system items go to the Recycle Bin.\n\n") +
            "This cannot be fully undone. Continue?",
            "Confirm deletion",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (answer != DialogResult.Yes) return;

        Log.Write($"Deleting {targets.Count} leftover item(s)…");

        var succeeded = new List<LeftoverItem>();
        var failures = 0;

        foreach (var item in targets)
        {
            var outcome = LeftoverDeleter.Delete(item);
            if (outcome.Success)
            {
                succeeded.Add(item);
                Log.Write($"  ✓ [{item.KindText}] {outcome.Path} — {outcome.Detail}");
            }
            else
            {
                failures++;
                Log.Write($"  ✗ [{item.KindText}] {outcome.Path} — {outcome.Detail}");
            }
        }

        foreach (var item in succeeded)
            _items.Remove(item); // BindingList removes from the grid automatically

        _bindingSource.ResetBindings(false);
        UpdateFooter();

        var summary = $"Deleted: {succeeded.Count}   Failed: {failures}";
        Log.Write($"Cleanup finished. {summary}");
        MessageBox.Show(this, summary, "Leftover cleanup",
            failures == 0 ? MessageBoxButtons.OK : MessageBoxButtons.OK,
            failures == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }
}
