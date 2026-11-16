using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MultiUninstaller;

/// <summary>Enumerates installed programs from the standard uninstall registry locations.</summary>
public static class AppEnumerator
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly Regex GuidRegex = new(@"\{[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\}", RegexOptions.Compiled);

    public static List<InstalledApp> Enumerate(bool includeSystemComponents)
    {
        var results = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ScanScope(RegistryHive.LocalMachine, RegistryView.Registry64, RegScope.LocalMachine64, "HKLM-64", results, seen, includeSystemComponents);
        ScanScope(RegistryHive.LocalMachine, RegistryView.Registry32, RegScope.LocalMachine32, "HKLM-32", results, seen, includeSystemComponents);
        ScanScope(RegistryHive.CurrentUser, RegistryView.Default, RegScope.CurrentUser, "HKCU", results, seen, includeSystemComponents);

        return results.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void ScanScope(
        RegistryHive hive, RegistryView view, RegScope scope, string source,
        List<InstalledApp> results, HashSet<string> seen, bool includeSystemComponents)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallRoot = baseKey.OpenSubKey(UninstallSubKey);
            if (uninstallRoot == null)
                return;

            foreach (var leaf in uninstallRoot.GetSubKeyNames())
            {
                try
                {
                    using var key = uninstallRoot.OpenSubKey(leaf);
                    if (key == null) continue;

                    var app = ReadApp(key, leaf, scope, source, includeSystemComponents);
                    if (app == null) continue;

                    // De-duplicate entries that show up in both registry views.
                    var dedupeKey = DedupeKey(app);
                    if (!seen.Add(dedupeKey)) continue;

                    results.Add(app);
                }
                catch (Exception ex)
                {
                    Log.Write($"  Warning: could not read uninstall entry '{source}\\{leaf}': {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"  Warning: could not open uninstall registry location ({source}): {ex.Message}");
        }
    }

    private static InstalledApp? ReadApp(RegistryKey key, string leaf, RegScope scope, string source, bool includeSystemComponents)
    {
        string? name = GetString(key, "DisplayName")?.Trim();
        if (string.IsNullOrEmpty(name)) return null;

        // Registry expands %ProgramFiles% style variables in some values.
        name = Environment.ExpandEnvironmentVariables(name);

        bool systemComponent = GetDword(key, "SystemComponent") == 1;
        bool hasParentKey = !string.IsNullOrWhiteSpace(GetString(key, "ParentKeyName"));
        if (!includeSystemComponents && (systemComponent || hasParentKey))
            return null;

        var uninstallString = Environment.ExpandEnvironmentVariables(GetString(key, "UninstallString") ?? "").Trim();
        var quietUninstallString = Environment.ExpandEnvironmentVariables(GetString(key, "QuietUninstallString") ?? "").Trim();
        if (uninstallString.Length == 0 && quietUninstallString.Length == 0)
            return null; // Nothing we can run — almost always a system stub.

        var windowsInstallerFlag = GetDword(key, "WindowsInstaller") == 1;
        var isMsi = windowsInstallerFlag
                    || uninstallString.Contains("msiexec", StringComparison.OrdinalIgnoreCase)
                    || GuidRegex.IsMatch(leaf);

        var productCode = "";
        var guidMatch = GuidRegex.Match(uninstallString);
        if (guidMatch.Success) productCode = guidMatch.Value;
        else if (isMsi && GuidRegex.IsMatch(leaf)) productCode = leaf.Trim();

        long sizeKb = GetDword(key, "EstimatedSize");

        var installDateRaw = GetString(key, "InstallDate")?.Trim() ?? "";
        var installDateText = "";
        var sortKey = "";
        if (DateTime.TryParseExact(installDateRaw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            installDateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            sortKey = date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        return new InstalledApp
        {
            Name = name,
            Publisher = GetString(key, "Publisher")?.Trim() ?? "",
            Version = GetString(key, "DisplayVersion")?.Trim() ?? "",
            EstimatedSizeKb = sizeKb,
            SizeText = FormatSize(sizeKb * 1024L),
            InstallDateText = installDateText,
            InstallDateSortKey = sortKey,
            InstallLocation = Environment.ExpandEnvironmentVariables(GetString(key, "InstallLocation") ?? "").Trim().Trim('"'),
            UninstallString = uninstallString,
            QuietUninstallString = quietUninstallString,
            ProductCode = productCode,
            IsMsi = isMsi,
            Source = source,
            Scope = scope,
            UninstallRegPath = $@"{UninstallSubKey}\{leaf}"
        };
    }

    private static string DedupeKey(InstalledApp app) =>
        $"{Norm(app.Name)}|{Norm(app.Version)}|{Norm(app.Publisher)}";

    public static string Norm(string value)
    {
        var chars = new char[value.Length];
        int i = 0;
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c))
                chars[i++] = char.ToLowerInvariant(c);
        }
        return new string(chars, 0, i);
    }

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "—";
        const double kb = 1024, mb = kb * 1024, gb = mb * 1024;
        if (bytes >= gb) return $"{bytes / gb:0.##} GB";
        if (bytes >= mb) return $"{bytes / mb:0.##} MB";
        if (bytes >= kb) return $"{bytes / kb:0.##} KB";
        return $"{bytes} B";
    }

    private static string? GetString(RegistryKey key, string name)
    {
        try
        {
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return value?.ToString();
        }
        catch { return null; }
    }

    private static long GetDword(RegistryKey key, string name)
    {
        try
        {
            var value = key.GetValue(name);
            return value switch
            {
                int i => i,
                long l => l,
                byte[] b when b.Length >= 4 => BitConverter.ToInt32(b, 0),
                string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
                _ => 0
            };
        }
        catch { return 0; }
    }
}
