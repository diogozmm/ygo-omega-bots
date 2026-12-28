using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BotTest.Web;

internal static class InstalledBuild
{
    internal static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OmegaBot", "Versions", RuntimeInformation.RuntimeIdentifier);

    internal static Version Read(string directory, bool verify = false)
    {
        try
        {
            string marker = Path.Combine(directory, "VERSION");
            if (!File.Exists(marker) || !Version.TryParse(File.ReadAllText(marker).Trim(), out var version) ||
                version.Build < 0) return new(0, 0, 0);
            foreach (string file in new[] { OperatingSystem.IsWindows() ? "BotTest.exe" : "BotTest",
                "BotTest.dll", "OmegaBotWrapper.dll", "BotTest.runtimeconfig.json", "wwwroot/index.html", "wwwroot/app.js" })
                if (!File.Exists(Path.Combine(directory, file))) return new(0, 0, 0);
            // Older official packages did not include per-assembly hashes.
            string stamp = Path.Combine(directory, "AI.sha256");
            if (verify && File.Exists(stamp))
            {
                var hashes = File.ReadAllLines(stamp);
                if (hashes.Length != 2) return new(0, 0, 0);
                int i = 0;
                foreach (string name in new[] { "BotTest.dll", "OmegaBotWrapper.dll" })
                {
                    using var stream = File.OpenRead(Path.Combine(directory, name));
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hashes[i++], StringComparison.OrdinalIgnoreCase))
                        return new(0, 0, 0);
                }
            }
            return version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(0, 0, 0); }
    }

    internal static IEnumerable<(string Path, Version Version)> List(bool verify)
    {
        if (!Directory.Exists(Root)) yield break;
        foreach (var directory in Directory.EnumerateDirectories(Root))
            if (Version.TryParse(Path.GetFileName(directory), out var version) && version.Build >= 0 &&
                version > new Version(0, 0, 0) && Read(directory, verify) == version)
                yield return (directory, version);
    }
}
