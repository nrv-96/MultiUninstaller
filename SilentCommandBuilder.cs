using System.Text;
using System.Text.RegularExpressions;

namespace MultiUninstaller;

/// <summary>Builds a silent uninstall command line for an app, best-effort guessing the installer technology.</summary>
public static class SilentCommandBuilder
{
    public sealed record CommandLine(string FileName, string Arguments, string InstallerKind, string? Note);

    public static CommandLine Build(InstalledApp app)
    {
        // 1. Vendor-provided quiet uninstall string always wins.
        if (!string.IsNullOrWhiteSpace(app.QuietUninstallString))
        {
            var (exe, args) = SplitCommandLine(app.QuietUninstallString);
            return new CommandLine(exe, args, "QuietUninstallString", "Using the vendor's QuietUninstallString.");
        }

        var raw = app.UninstallString.Trim();

        // 2. MSI packages: normalize to an administrative removal.
        if (app.IsMsi)
        {
            var code = app.ProductCode;
            if (string.IsNullOrEmpty(code))
            {
                var m = Regex.Match(raw, @"\{[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\}");
                if (m.Success) code = m.Value;
            }
            if (!string.IsNullOrEmpty(code))
                return new CommandLine("msiexec.exe", $"/x \"{code}\" /qn /norestart", "MSI", null);
        }

        var (fileName, arguments) = SplitCommandLine(raw);

        // 3. Direct .msi in the uninstall string.
        if (fileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            return new CommandLine("msiexec.exe", $"/x \"{fileName}\" /qn /norestart", "MSI", null);

        // 4. Detect the installer technology from the uninstaller binary and add the right silent switch.
        var tech = DetectInstallerTechnology(fileName);
        var silentArgs = tech switch
        {
            "Inno Setup" => "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-",
            "NSIS" => "/S",
            "InstallShield" => "/s",
            "WiX" => "/quiet /norestart",
            "Advanced Installer" => "/qn /norestart",
            "InstallAware" => "/s",
            _ => "/S"
        };

        var note = tech == "Unknown"
            ? "Installer technology unknown — assuming /S silent switch. Result may vary; check the app afterwards."
            : null;

        if (AlreadyHasSilentSwitch(arguments))
            silentArgs = "";

        var finalArgs = string.Join(" ", new[] { arguments, silentArgs }.Where(s => s.Length > 0));
        return new CommandLine(fileName, finalArgs.Trim(), tech, note);
    }

    /// <summary>Splits "\"C:\Path With Spaces\uninst.exe\" /foo" or "C:\path\uninst.exe /foo" into (exe, args).</summary>
    public static (string Exe, string Args) SplitCommandLine(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return ("", "");

        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end > 0)
                return (command.Substring(1, end - 1), command[(end + 1)..].Trim());
        }

        // Unquoted path: find the .exe / .msi boundary.
        var lower = command.ToLowerInvariant();
        var exeIndex = lower.IndexOf(".exe", StringComparison.Ordinal);
        if (exeIndex >= 0)
            return (command[..(exeIndex + 4)].Trim().Trim('"'), command[(exeIndex + 4)..].Trim());
        var msiIndex = lower.IndexOf(".msi", StringComparison.Ordinal);
        if (msiIndex >= 0)
            return (command[..(msiIndex + 4)].Trim().Trim('"'), command[(msiIndex + 4)..].Trim());

        var firstSpace = command.IndexOf(' ');
        return firstSpace > 0
            ? (command[..firstSpace], command[(firstSpace + 1)..].Trim())
            : (command, "");
    }

    private static bool AlreadyHasSilentSwitch(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return false;
        var tokens = arguments.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return tokens.Any(t =>
            string.Equals(t, "/S", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "/SILENT", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "/VERYSILENT", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "/QN", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t, "/QUIET", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Scans the uninstaller binary's first bytes for known installer signatures.</summary>
    public static string DetectInstallerTechnology(string exePath)
    {
        const long MaxScanBytes = 4L * 1024 * 1024;

        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return "Unknown";

            var info = new FileInfo(exePath);
            var scanLength = (int)Math.Min(info.Length, MaxScanBytes);
            var buffer = new byte[scanLength];

            using (var stream = File.Open(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var read = 0;
                while (read < scanLength)
                {
                    var n = stream.Read(buffer, read, scanLength - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            // Signatures are ASCII byte sequences present in the stub/header of each installer type.
            if (ContainsBytes(buffer, "Inno Setup"u8)) return "Inno Setup";
            if (ContainsBytes(buffer, "Nullsoft"u8)) return "NSIS";
            if (ContainsBytes(buffer, "InstallShield"u8)) return "InstallShield";
            if (ContainsBytes(buffer, "WixBundle"u8) || ContainsBytes(buffer, "WiX Toolset"u8)) return "WiX";
            if (ContainsBytes(buffer, "Advanced Installer"u8)) return "Advanced Installer";
            if (ContainsBytes(buffer, "InstallAware"u8)) return "InstallAware";
        }
        catch
        {
            // Unreadable binary — fall through to Unknown.
        }

        return "Unknown";
    }

    private static bool ContainsBytes(byte[] haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return false;
        foreach (var encoding in new[] { Encoding.ASCII, Encoding.Unicode })
        {
            var extra = encoding == Encoding.Unicode ? new byte[needle.Length * 2] : null;
            if (extra != null)
            {
                for (int i = 0; i < needle.Length; i++)
                {
                    extra[i * 2] = needle[i];
                    extra[i * 2 + 1] = 0;
                }
                if (IndexOf(haystack, extra) >= 0) return true;
            }
            else if (IndexOf(haystack, needle.ToArray()) >= 0)
            {
                return true;
            }
        }
        return false;
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (char.ToLowerInvariant((char)haystack[i + j]) != char.ToLowerInvariant((char)needle[j]))
                {
                    match = false;
                    break;
                }
            }
            if (match) return i;
        }
        return -1;
    }
}
