using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MultiUninstaller;

public enum LeftoverKind
{
    Folder,
    File,
    Shortcut,
    RegistryKey
}

/// <summary>A candidate leftover item found on disk or in the registry. Deletion goes through the review dialog.</summary>
public sealed class LeftoverItem
{
    public bool Checked { get; set; } = true;
    public string AppName { get; init; } = "";
    public LeftoverKind Kind { get; init; }
    public string KindText => Kind switch
    {
        LeftoverKind.Folder => "Folder",
        LeftoverKind.File => "File",
        LeftoverKind.Shortcut => "Shortcut",
        LeftoverKind.RegistryKey => "Registry key",
        _ => "?"
    };

    /// <summary>Absolute path on disk (or pseudo-path like HKCU\Software\Foo for the grid).</summary>
    public string Path { get; init; } = "";
    public long SizeBytes { get; init; } = -1;   // -1 = not applicable
    public string SizeText => SizeBytes >= 0 ? AppEnumerator.FormatSize(SizeBytes) : "—";

    // Registry deletion coordinates (root = hive); null for file-system items.
    public RegScope? Scope { get; init; }
    public string? RegistrySubPath { get; init; }   // e.g. Software\Valve\Steam

    public bool CanOpenInExplorer => Kind is LeftoverKind.Folder or LeftoverKind.File or LeftoverKind.Shortcut && !string.IsNullOrEmpty(Path);
}

/// <summary>
/// Finds folders, files, shortcuts and registry keys that very likely belong to already-uninstalled apps.
/// Matching is deliberately conservative (exact normalized name equality) and everything is reviewed by the user before deletion.
/// </summary>
public static class LeftoverScanner
{
    private const int MaxItems = 500;

    // Top-level vendor/system folders we never flag for deletion — too risky for shared locations.
    private static readonly HashSet<string> SharedFolderBlocklist = new(StringComparer.Ordinal)
    {
        "microsoft", "google", "adobe", "apple", "intel", "nvidia", "amd", "realtek",
        "oracle", "mozilla", "sun", "amazon", "hp", "dell", "lenovo", "asus", "acer",
        "samsung", "synaptics", "packages", "programs", "windows", "windowsapps",
        "commonfiles", "shared", "system", "packagecache"
    };

    private static readonly string[] CorporateSuffixes =
    {
        "inc", "llc", "ltd", "limited", "gmbh", "corp", "corporation", "co", "company",
        "technologies", "technology", "software", "systems", "studios", "group",
        "labs", "lab", "ag", "sa", "plc", "bv", "spa", "ab", "oy", "international"
    };

    public static List<LeftoverItem> Scan(IReadOnlyList<InstalledApp> uninstalledApps, Action<string>? progress = null)
    {
        var items = new List<LeftoverItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(LeftoverItem item)
        {
            var key = item.Kind + "|" + (string.IsNullOrEmpty(item.RegistrySubPath) ? item.Path : item.Scope + ":" + item.RegistrySubPath);
            if (seen.Add(key) && items.Count < MaxItems)
                items.Add(item);
        }

        foreach (var app in uninstalledApps)
        {
            progress?.Invoke($"Scanning leftovers for {app.Name}…");

            var appTokens = AppNameTokens(app.Name);
            if (appTokens.Count == 0)
                continue;

            var pubTokens = PublisherTokens(app.Publisher);

            // ── File-system roots ──────────────────────────────────────────
            foreach (var (root, label) in DataRoots())
                ScanDataRoot(root, label, app, appTokens, pubTokens, Add);

            ScanInstallLocation(app, Add);
            ScanStartMenu(app, appTokens, Add);

            // ── Registry roots ─────────────────────────────────────────────
            ScanRegistryRoot(RegistryHive.CurrentUser, RegistryView.Default, RegScope.CurrentUser,
                @"HKCU\Software", app, appTokens, pubTokens, Add);
            ScanRegistryRoot(RegistryHive.LocalMachine, RegistryView.Registry64, RegScope.LocalMachine64,
                @"HKLM\Software", app, appTokens, pubTokens, Add);
            ScanRegistryRoot(RegistryHive.LocalMachine, RegistryView.Registry32, RegScope.LocalMachine32,
                @"HKLM\Software (32-bit)", app, appTokens, pubTokens, Add);

            // ── Orphaned uninstall entry for a successfully-removed app ─────
            AddOrphanedUninstallEntry(app, Add);
        }

        return items
            .OrderBy(i => i.AppName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.KindText, StringComparer.Ordinal)
            .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ── Roots ─────────────────────────────────────────────────────────────

    private static IEnumerable<(string Root, string Label)> DataRoots()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var parent = Path.GetDirectoryName(roaming) ?? "";
        var localLow = Path.Combine(parent, "LocalLow");
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        yield return (roaming, "Roaming");
        yield return (local, "Local");
        yield return (localLow, "LocalLow");
        yield return (programData, "ProgramData");
        yield return (Path.Combine(local, "Temp"), "Temp");
    }

    // ── Directory matching (1 level deep) + publisher\app 2-level matching ──

    private static void ScanDataRoot(string root, string label, InstalledApp app,
        IReadOnlyList<string> appTokens, IReadOnlyList<string> pubTokens, Action<LeftoverItem> add)
    {
        if (!Directory.Exists(root)) return;

        var appSet = new HashSet<string>(appTokens, StringComparer.Ordinal);

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var childName = Path.GetFileName(dir);
                var childN = AppEnumerator.Norm(childName);
                if (childN.Length < 2 || SharedFolderBlocklist.Contains(childN))
                    continue;

                if (appSet.Contains(childN))
                {
                    add(MakeFolderItem(app, dir, childName));
                }
                else if (pubTokens.Contains(childN))
                {
                    // Publisher folder: only flag children matching the app's own name.
                    try
                    {
                        foreach (var sub in Directory.EnumerateDirectories(dir))
                        {
                            var subN = AppEnumerator.Norm(Path.GetFileName(sub));
                            if (subN.Length >= 2 && appSet.Contains(subN) && !SharedFolderBlocklist.Contains(subN))
                                add(MakeFolderItem(app, sub, Path.GetFileName(sub)));
                        }
                    }
                    catch (UnauthorizedAccessException) { /* shared vendor folder is not readable — skip */ }
                    catch (IOException) { }
                }
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    private static LeftoverItem MakeFolderItem(InstalledApp app, string path, string displayName)
    {
        long size = -1;
        try { size = FolderSize(path, new Stopwatch()); } catch { size = -1; }
        return new LeftoverItem
        {
            AppName = app.Name,
            Kind = LeftoverKind.Folder,
            Path = path,
            SizeBytes = size
        };
    }

    private static long FolderSize(string path, Stopwatch stopwatch)
    {
        stopwatch.Restart();
        long total = 0;
        var count = 0;
        try
        {
            var stack = new Stack<string>();
            stack.Push(path);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir))
                    {
                        try { total += new FileInfo(file).Length; } catch { }
                        if (++count > 100_000 || stopwatch.ElapsedMilliseconds > 10_000)
                            return total;
                    }
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        stack.Push(sub);
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }
        catch { }
        return total;
    }

    private static void ScanInstallLocation(InstalledApp app, Action<LeftoverItem> add)
    {
        var loc = app.InstallLocation?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(loc)) return;

        string full;
        try { full = Path.GetFullPath(loc); } catch { return; }
        if (!Directory.Exists(full)) return;

        // Safety: never propose deleting the drive root, Program Files themselves, or other top-level folders.
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.GetDirectoryName(roaming) ?? ""
        };

        var comparison = StringComparison.OrdinalIgnoreCase;
        foreach (var root in protectedRoots)
        {
            if (!string.IsNullOrEmpty(root) && string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), comparison))
                return; // The install location IS a protected root — refuse.
        }
        if (Path.GetPathRoot(full)?.TrimEnd('\\').Equals(full.TrimEnd('\\'), comparison) == true)
            return;

        long size = -1;
        try { size = FolderSize(full, new Stopwatch()); } catch { }
        add(new LeftoverItem
        {
            AppName = app.Name,
            Kind = LeftoverKind.Folder,
            Path = full,
            SizeBytes = size
        });
    }

    private static void ScanStartMenu(InstalledApp app, IReadOnlyList<string> appTokens, Action<LeftoverItem> add)
    {
        var appSet = new HashSet<string>(appTokens, StringComparer.Ordinal);
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        };

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                // Top-level shortcut files.
                foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk"))
                {
                    var nameN = AppEnumerator.Norm(Path.GetFileNameWithoutExtension(lnk));
                    if (nameN.Length >= 2 && appSet.Contains(nameN))
                        add(MakeShortcutItem(app, lnk));
                }
                // One level deep: Start Menu\Programs\<AppName>\*.lnk  or  Start Menu\Programs\<AppName>\ itself.
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var dirN = AppEnumerator.Norm(Path.GetFileName(dir));
                    if (dirN.Length < 2 || !appSet.Contains(dirN) || SharedFolderBlocklist.Contains(dirN))
                        continue;
                    add(new LeftoverItem { AppName = app.Name, Kind = LeftoverKind.Folder, Path = dir, SizeBytes = SafeFolderSize(dir) });
                    foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk"))
                        add(MakeShortcutItem(app, lnk));
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
    }

    private static LeftoverItem MakeShortcutItem(InstalledApp app, string path)
    {
        long size = -1;
        try { size = new FileInfo(path).Length; } catch { }
        return new LeftoverItem { AppName = app.Name, Kind = LeftoverKind.Shortcut, Path = path, SizeBytes = size };
    }

    private static long SafeFolderSize(string dir)
    {
        try { return FolderSize(dir, new Stopwatch()); } catch { return -1; }
    }

    // ── Registry matching ─────────────────────────────────────────────────

    private static void ScanRegistryRoot(RegistryHive hive, RegistryView view, RegScope scope, string displayPrefix,
        InstalledApp app, IReadOnlyList<string> appTokens, IReadOnlyList<string> pubTokens, Action<LeftoverItem> add)
    {
        RegistryKey? baseKey = null;
        try { baseKey = RegistryKey.OpenBaseKey(hive, view); }
        catch { return; }

        using (baseKey)
        {
            using var software = baseKey.OpenSubKey("Software");
            if (software == null) return;

            string[] children;
            try { children = software.GetSubKeyNames(); }
            catch { return; }

            var appSet = new HashSet<string>(appTokens, StringComparer.Ordinal);

            foreach (var child in children)
            {
                var childN = AppEnumerator.Norm(child);
                if (childN.Length < 2 || SharedFolderBlocklist.Contains(childN))
                    continue;

                bool isAppMatch = appSet.Contains(childN);
                bool isPubMatch = pubTokens.Contains(childN);

                if (isAppMatch)
                {
                    add(new LeftoverItem
                    {
                        AppName = app.Name,
                        Kind = LeftoverKind.RegistryKey,
                        Path = $@"{displayPrefix}\{child}",
                        SizeBytes = -1,
                        Scope = scope,
                        RegistrySubPath = $@"Software\{child}"
                    });
                }
                else if (isPubMatch)
                {
                    // Publisher level: only flag children matching the app token.
                    using var pubKey = software.OpenSubKey(child);
                    if (pubKey == null) continue;
                    string[] grandchildren;
                    try { grandchildren = pubKey.GetSubKeyNames(); } catch { continue; }
                    foreach (var gc in grandchildren)
                    {
                        var gcN = AppEnumerator.Norm(gc);
                        if (gcN.Length >= 2 && appSet.Contains(gcN) && !SharedFolderBlocklist.Contains(gcN))
                        {
                            add(new LeftoverItem
                            {
                                AppName = app.Name,
                                Kind = LeftoverKind.RegistryKey,
                                Path = $@"{displayPrefix}\{child}\{gc}",
                                SizeBytes = -1,
                                Scope = scope,
                                RegistrySubPath = $@"Software\{child}\{gc}"
                            });
                        }
                    }
                }
            }
        }
    }

    private static void AddOrphanedUninstallEntry(InstalledApp app, Action<LeftoverItem> add)
    {
        if (string.IsNullOrEmpty(app.UninstallRegPath)) return;

        try
        {
            using var baseKey = app.Scope == RegScope.CurrentUser
                ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default)
                : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
                    app.Scope == RegScope.LocalMachine64 ? RegistryView.Registry64 : RegistryView.Registry32);

            using var key = baseKey.OpenSubKey(app.UninstallRegPath);
            if (key == null) return; // Uninstaller removed it — nothing orphaned.

            var prefix = app.Scope switch
            {
                RegScope.CurrentUser => "HKCU",
                RegScope.LocalMachine64 => "HKLM",
                _ => "HKLM (32-bit)"
            };

            add(new LeftoverItem
            {
                AppName = app.Name,
                Kind = LeftoverKind.RegistryKey,
                Path = $@"{prefix}\{app.UninstallRegPath}",
                SizeBytes = -1,
                Scope = app.Scope,
                RegistrySubPath = app.UninstallRegPath
            });
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    // ── Token generation ──────────────────────────────────────────────────

    private static readonly Regex Parenthesized = new(@"\(.*?\)", RegexOptions.Compiled);
    private static readonly Regex TrademarkSymbols = new(@"[™®©]", RegexOptions.Compiled);
    private static readonly Regex TrailingVersionToken = new(@"\s+(v?\d+([.\-]\d+)*|x64|x86|64[\- ]bit|32[\- ]bit)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Full normalized name, plus the name with trailing version/arch tokens stripped.</summary>
    public static IReadOnlyList<string> AppNameTokens(string rawName)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);

        var stripped = TrademarkSymbols.Replace(Parenthesized.Replace(rawName, " "), "");
        var noVersion = stripped;
        string previous;
        do
        {
            previous = noVersion;
            noVersion = TrailingVersionToken.Replace(noVersion, "");
        } while (noVersion != previous);

        foreach (var candidate in new[] { stripped, noVersion })
        {
            var n = AppEnumerator.Norm(candidate);
            if (n.Length >= 2) set.Add(n);
        }
        return set.ToList();
    }

    /// <summary>Normalized publisher, plus publisher with corporate suffixes stripped ("Valve Corporation" → "valve").</summary>
    public static IReadOnlyList<string> PublisherTokens(string publisher)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(publisher)) return set.ToList();

        var cleaned = TrademarkSymbols.Replace(publisher, "");
        var kept = new List<string>();
        foreach (var word in Regex.Split(cleaned, @"[^\p{L}\p{Nd}]+"))
        {
            if (word.Length > 0) kept.Add(word);
        }

        // Strip trailing corporate suffix words, e.g. "Epic Games, Inc." → "Epic Games" → also try singular forms of known vendors.
        var trimmed = new List<string>(kept);
        while (trimmed.Count > 1 && CorporateSuffixes.Contains(AppEnumerator.Norm(trimmed[^1])))
            trimmed.RemoveAt(trimmed.Count - 1);

        foreach (var candidate in new[] { string.Join("", kept), string.Join("", trimmed) })
        {
            var n = AppEnumerator.Norm(candidate);
            if (n.Length >= 2 && !SharedFolderBlocklist.Contains(n))
                set.Add(n);
        }
        return set.ToList();
    }
}
