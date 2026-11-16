namespace MultiUninstaller;

/// <summary>Which uninstall registry hive the entry came from (needed for accurate registry cleanup).</summary>
public enum RegScope
{
    LocalMachine64,
    LocalMachine32,
    CurrentUser
}

/// <summary>A program registered in the Windows "Installed programs" registry locations.</summary>
public sealed class InstalledApp
{
    public bool Selected { get; set; }

    public string Name { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Version { get; set; } = "";
    public string SizeText { get; set; } = "";
    public long EstimatedSizeKb { get; set; }
    public string InstallDateText { get; set; } = "";
    public string InstallDateSortKey { get; set; } = "";
    public string InstallLocation { get; set; } = "";
    public string UninstallString { get; set; } = "";
    public string QuietUninstallString { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public bool IsMsi { get; set; }

    public string Source { get; set; } = "";      // "HKLM 64-bit", "HKLM 32-bit", "HKCU"
    public RegScope Scope { get; set; }
    /// <summary>Full sub-key path of the app's own uninstall entry, e.g. SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{GUID}.</summary>
    public string UninstallRegPath { get; set; } = "";
}
