using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace MultiUninstaller;

/// <summary>
/// Central dark/light theme. Colors are applied by walking the control tree (works for the
/// code-built forms), is persisted to %LocalAppData%\MultiUninstaller\settings.json, and falls
/// back to the Windows "Apps use light theme" setting when never chosen explicitly.
/// </summary>
public static class Theme
{
    public static bool IsDark { get; private set; }

    // ── Palette ────────────────────────────────────────────────────────────
    // Light
    private static readonly Color LAppBack = Color.FromArgb(242, 242, 242);
    private static readonly Color LSurface = Color.White;
    private static readonly Color LSurfaceAlt = Color.FromArgb(247, 249, 251);
    private static readonly Color LElevated = Color.FromArgb(233, 237, 241);
    private static readonly Color LText = Color.FromArgb(30, 30, 30);
    private static readonly Color LMuted = Color.FromArgb(90, 90, 90);
    private static readonly Color LGrid = Color.Gainsboro;
    private static readonly Color LButton = Color.FromArgb(237, 237, 237);
    private static readonly Color LButtonHover = Color.FromArgb(216, 226, 234);
    private static readonly Color LButtonBorder = Color.FromArgb(173, 173, 173);
    private static readonly Color LSelection = Color.FromArgb(204, 228, 247);
    private static readonly Color LSelectionText = Color.FromArgb(17, 17, 17);
    private static readonly Color LStatus = Color.FromArgb(240, 240, 240);
    private static readonly Color LSplitter = Color.FromArgb(228, 228, 228);

    // Dark
    private static readonly Color DAppBack = Color.FromArgb(30, 30, 30);
    private static readonly Color DSurface = Color.FromArgb(37, 37, 38);
    private static readonly Color DSurfaceAlt = Color.FromArgb(45, 45, 46);
    private static readonly Color DElevated = Color.FromArgb(51, 51, 51);
    private static readonly Color DText = Color.FromArgb(232, 232, 232);
    private static readonly Color DMuted = Color.FromArgb(157, 157, 157);
    private static readonly Color DGrid = Color.FromArgb(60, 60, 60);
    private static readonly Color DButton = Color.FromArgb(62, 62, 66);
    private static readonly Color DButtonHover = Color.FromArgb(75, 75, 80);
    private static readonly Color DButtonBorder = Color.FromArgb(85, 85, 89);
    private static readonly Color DSelection = Color.FromArgb(9, 71, 113);
    private static readonly Color DSelectionText = Color.White;
    private static readonly Color DStatus = Color.FromArgb(45, 45, 48);
    private static readonly Color DSplitter = Color.FromArgb(45, 45, 48);

    public static Color AppBack => IsDark ? DAppBack : LAppBack;
    public static Color Surface => IsDark ? DSurface : LSurface;
    public static Color SurfaceAlt => IsDark ? DSurfaceAlt : LSurfaceAlt;
    public static Color Elevated => IsDark ? DElevated : LElevated;
    public static Color Text => IsDark ? DText : LText;
    public static Color Muted => IsDark ? DMuted : LMuted;
    public static Color GridLine => IsDark ? DGrid : LGrid;
    public static Color ButtonBack => IsDark ? DButton : LButton;
    public static Color ButtonHover => IsDark ? DButtonHover : LButtonHover;
    public static Color ButtonBorder => IsDark ? DButtonBorder : LButtonBorder;
    public static Color Selection => IsDark ? DSelection : LSelection;
    public static Color SelectionText => IsDark ? DSelectionText : LSelectionText;
    public static Color StatusBar => IsDark ? DStatus : LStatus;
    public static Color Splitter => IsDark ? DSplitter : LSplitter;

    public static readonly Color Accent = Color.FromArgb(176, 58, 46);
    public static readonly Color AccentHover = Color.FromArgb(192, 75, 63);
    public static readonly Color LogBack = Color.FromArgb(30, 30, 30);       // console log stays dark in both themes
    public static readonly Color LogText = Color.FromArgb(212, 212, 212);

    static Theme()
    {
        IsDark = ThemeStore.Load() ?? WindowsDefaultsToDark();
    }

    public static void Set(bool dark)
    {
        if (IsDark == dark) return;
        IsDark = dark;
        ThemeStore.Save(dark);
    }

    /// <summary>Re-apply the palette to every control in the tree (and swap the title bar).</summary>
    public static void Apply(Control? root)
    {
        if (root is null) return;

        if (root is Form form)
        {
            form.BackColor = AppBack;
            form.ForeColor = Text;
            ApplyTitleBar(form, IsDark);
        }

        foreach (Control child in root.Controls)
            ApplyToControl(child);
    }

    // ── Per-control painting ───────────────────────────────────────────────

    private static void ApplyToControl(Control control)
    {
        if (control.Tag is "fixed") // console log box: intentionally stays dark
        {
            // Still recurse so nothing inside breaks in the future.
        }
        else
        {
            switch (control)
            {
                case Panel or FlowLayoutPanel or TableLayoutPanel:
                    control.BackColor = Surface;
                    control.ForeColor = Text;
                    break;

                case SplitContainer split:
                    split.BackColor = Splitter;
                    split.Panel1.BackColor = Surface;
                    split.Panel2.BackColor = Surface;
                    break;

                case DataGridView grid:
                    ApplyToGrid(grid);
                    break;

                case TextBox textBox:
                    textBox.BackColor = SurfaceAlt;
                    textBox.ForeColor = Text;
                    break;

                case CheckBox or Label or RadioButton:
                    control.BackColor = Surface;
                    control.ForeColor = Text;
                    break;

                case Button button:
                    ApplyToButton(button);
                    break;

                case StatusStrip status:
                    status.BackColor = StatusBar;
                    status.RenderMode = ToolStripRenderMode.System;
                    status.ForeColor = Text;
                    foreach (ToolStripItem item in status.Items)
                    {
                        if (item.Tag is not "fixed") // keeps semantic colors (e.g. admin indicator)
                            item.ForeColor = Text;
                    }
                    break;

                case ToolStrip toolStrip:
                    toolStrip.BackColor = Surface;
                    toolStrip.ForeColor = Text;
                    break;
            }
        }

        foreach (Control child in control.Controls)
            ApplyToControl(child);
    }

    private static void ApplyToButton(Button button)
    {
        if (button.Tag is "accent")
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Accent;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(140, 46, 36);
            button.FlatAppearance.MouseOverBackColor = AccentHover;
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(160, 48, 38);
            return;
        }

        button.ForeColor = Text;
        if (IsDark)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = ButtonBack;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = ButtonBorder;
            button.FlatAppearance.MouseOverBackColor = ButtonHover;
            button.FlatAppearance.MouseDownBackColor = DButtonHover;
        }
        else
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = LButton;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = LButtonBorder;
            button.FlatAppearance.MouseOverBackColor = LButtonHover;
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(200, 213, 224);
        }
    }

    private static void ApplyToGrid(DataGridView grid)
    {
        grid.GridColor = GridLine;
        grid.BackgroundColor = Surface;
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Selection;
        grid.DefaultCellStyle.SelectionForeColor = SelectionText;
        grid.AlternatingRowsDefaultCellStyle.BackColor = SurfaceAlt;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = Text;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Selection;
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = SelectionText;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Elevated;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Elevated;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Text;

        if (grid.ContextMenuStrip is { } menu)
            ApplyToMenu(menu);
    }

    private static void ApplyToMenu(ToolStripDropDown menu)
    {
        menu.BackColor = SurfaceAlt;
        menu.ForeColor = Text;
        menu.RenderMode = ToolStripRenderMode.System;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = SurfaceAlt;
            item.ForeColor = Text;
        }
    }

    // ── Dark title bar (Windows 10 1809+ / Windows 11) ─────────────────────

    public static void ApplyTitleBar(Form form, bool dark)
    {
        try
        {
            if (!form.IsHandleCreated) return;
            var value = dark ? 1 : 0;
            if (DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref value, sizeof(int)); // older Win10 builds
        }
        catch
        {
            // Cosmetic — ignore on platforms without DWM.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static bool WindowsDefaultsToDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Persists the theme choice in %LocalAppData%\MultiUninstaller\settings.json.</summary>
public static class ThemeStore
{
    private sealed class Settings
    {
        public bool DarkMode { get; set; }
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MultiUninstaller", "settings.json");

    public static bool? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
            return settings?.DarkMode;
        }
        catch
        {
            return null; // corrupted settings — fall back to OS default
        }
    }

    public static void Save(bool dark)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Settings { DarkMode = dark },
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Theme preference is not worth crashing over.
        }
    }
}
