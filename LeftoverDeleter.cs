using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace MultiUninstaller;

/// <summary>Deletes reviewed leftover items. Files/folders go to the Recycle Bin; registry keys are deleted directly.</summary>
public static class LeftoverDeleter
{
    public sealed record Outcome(string Path, bool Success, string Detail);

    public static Outcome Delete(LeftoverItem item)
    {
        try
        {
            return item.Kind switch
            {
                LeftoverKind.Folder => DeleteFolder(item),
                LeftoverKind.File or LeftoverKind.Shortcut => DeleteFile(item),
                LeftoverKind.RegistryKey => DeleteRegistryKey(item),
                _ => new Outcome(item.Path, false, "Unknown item kind")
            };
        }
        catch (Exception ex)
        {
            return new Outcome(item.Path, false, ex.Message);
        }
    }

    private static Outcome DeleteFile(LeftoverItem item)
    {
        if (!File.Exists(item.Path))
            return new Outcome(item.Path, true, "Already gone");
        FileSystem.DeleteFile(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        return new Outcome(item.Path, true, "Moved to Recycle Bin");
    }

    private static Outcome DeleteFolder(LeftoverItem item)
    {
        if (!Directory.Exists(item.Path))
            return new Outcome(item.Path, true, "Already gone");
        FileSystem.DeleteDirectory(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        return new Outcome(item.Path, true, "Moved to Recycle Bin");
    }

    private static Outcome DeleteRegistryKey(LeftoverItem item)
    {
        if (item.Scope == null || string.IsNullOrEmpty(item.RegistrySubPath))
            return new Outcome(item.Path, false, "Missing registry coordinates");

        // Final safety net: refuse to touch a small denylist of system roots even if a bug produced one.
        var sub = item.RegistrySubPath.Trim('\\');
        if (DeniedSubKeys.Contains(sub, StringComparer.OrdinalIgnoreCase))
            return new Outcome(item.Path, false, "Refusing to delete a protected registry root");

        RegistryKey baseKey = item.Scope switch
        {
            RegScope.CurrentUser => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default),
            RegScope.LocalMachine64 => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
            _ => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
        };

        using (baseKey)
        {
            using var existing = baseKey.OpenSubKey(sub);
            if (existing == null)
                return new Outcome(item.Path, true, "Already gone");
            baseKey.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
        }
        return new Outcome(item.Path, true, "Registry key deleted");
    }

    private static readonly HashSet<string> DeniedSubKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        @"Software",
        @"Software\Microsoft",
        @"Software\Microsoft\Windows",
        @"Software\Classes",
        @"Software\RegisteredApplications",
        @"Software\Clients"
    };
}
