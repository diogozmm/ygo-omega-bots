using BotTest.Web;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

const string repository = "diogozmm/ygo-omega-bots";
const long maxArchiveBytes = 256L * 1024 * 1024;
const long maxExpandedBytes = 1024L * 1024 * 1024;
var bundled = AppContext.BaseDirectory;
var rid = RuntimeInformation.RuntimeIdentifier;
var executable = OperatingSystem.IsWindows() ? "BotTest.exe" : "BotTest";
var versions = InstalledBuild.Root;
bool updateUnavailable = false;
Version? remoteVersion = null;

try
{
    Directory.CreateDirectory(versions);
    using var launcherLock = new FileStream(Path.Combine(versions, ".launcher.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var installed = InstalledBuild.List(true).Select(x => x.Path)
        .Concat(IsComplete(bundled) ? new[] { bundled } : Array.Empty<string>())
        .OrderByDescending(ReadVersion).ToArray();
    var current = installed.FirstOrDefault() ?? throw new IOException("The bundled bot files are missing. Extract the entire release ZIP.");
    var selected = current;
    using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    try
    {
        selected = await UpdateAsync(current, cancellation.Token);
    }
    catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException
        or JsonException or FormatException or OperationCanceledException or InvalidDataException)
    {
        updateUnavailable = true;
        Console.WriteLine($"Update unavailable. Using {ReadVersion(current)}. {error.Message}");
    }

    Console.WriteLine($"Starting YGO Omega Bots {ReadVersion(selected)}. Open http://localhost:58966 when the panel is ready.");
    using var bot = StartBot(selected, args);
    await bot.WaitForExitAsync();
    return bot.ExitCode;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine($"Could not start the bots. Close any other launcher and try again. {error.Message}");
    return 1;
}

static bool IsComplete(string directory) => InstalledBuild.Read(directory, true) > new Version(0, 0, 0);
static Version ReadVersion(string directory) => InstalledBuild.Read(directory);

Process StartBot(string directory, string[] arguments)
{
    var start = new ProcessStartInfo(Path.Combine(directory, executable))
    {
        WorkingDirectory = directory,
        UseShellExecute = false,
    };
    start.Environment["OMEGABOT_UPDATE_UNAVAILABLE"] = updateUnavailable ? "1" : "0";
    start.Environment["OMEGABOT_LATEST"] = remoteVersion?.ToString() ?? "";
    start.ArgumentList.Add("--urls");
    start.ArgumentList.Add("http://localhost:58966");
    foreach (var argument in arguments)
        start.ArgumentList.Add(argument);
    return Process.Start(start) ?? throw new IOException("The bot process could not be started.");
}

async Task<string> UpdateAsync(string current, CancellationToken ct)
{
    using var client = new HttpClient();
    client.DefaultRequestHeaders.UserAgent.ParseAdd("YGO-Omega-Bots-Launcher/1.0");
    var release = await client.GetFromJsonAsync<Release>(
        $"https://api.github.com/repos/{repository}/releases/latest", ct);
    if (release is null || !release.Tag.StartsWith('v') ||
        !Version.TryParse(release.Tag[1..], out var latest) || latest.Build < 0 ||
        latest.Revision != -1 || release.Tag != $"v{latest}")
        throw new InvalidDataException("Invalid stable release metadata.");
    remoteVersion = latest;
    if (latest <= ReadVersion(current)) return current;

    var packageName = $"ygo-omega-bots-{rid}";
    var asset = release.Assets.FirstOrDefault(asset => asset.Name == packageName + ".zip");
    if (asset is null || asset.Size <= 0 || asset.Size > maxArchiveBytes ||
        asset.Digest is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal))
        throw new InvalidDataException("The platform ZIP or its SHA-256 digest is missing or invalid.");
    var expectedHash = Convert.FromHexString(digest[7..]);

    var destination = Path.Combine(versions, latest.ToString());
    if (IsComplete(destination) && ReadVersion(destination) == latest)
        return destination;

    Console.WriteLine($"Downloading version {latest} for {rid}...");
    var staging = Directory.CreateTempSubdirectory("omega-bots-");
    // Keep the extracted directory on the same volume as the final install.
    var extracted = Path.Combine(versions, $".update-{Guid.NewGuid():N}");
    try
    {
        var zipPath = Path.Combine(staging.FullName, "update.zip");
        using var response = await client.GetAsync(
            $"https://github.com/{repository}/releases/download/{release.Tag}/{asset.Name}",
            HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var target = File.Create(zipPath))
        {
            var buffer = new byte[81920];
            long received = 0;
            int count;
            while ((count = await source.ReadAsync(buffer, ct)) > 0)
            {
                received += count;
                if (received > asset.Size)
                    throw new InvalidDataException("The download exceeds its published size.");
                await target.WriteAsync(buffer.AsMemory(0, count), ct);
            }
            if (received != asset.Size)
                throw new InvalidDataException("The download size does not match the release.");
        }

        await using (var downloaded = File.OpenRead(zipPath))
        {
            var actualHash = await SHA256.HashDataAsync(downloaded, ct);
            if (!actualHash.AsSpan().SequenceEqual(expectedHash))
                throw new InvalidDataException("The ZIP checksum does not match the release.");
        }

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            if (archive.Entries.Count > 5000 || archive.Entries.Sum(entry => (decimal)entry.Length) > maxExpandedBytes)
                throw new InvalidDataException("The unpacked release exceeds the installation size limit.");
            archive.ExtractToDirectory(extracted);
        }

        var unpacked = Path.Combine(extracted, packageName);
        if (!IsComplete(unpacked) || ReadVersion(unpacked) != latest)
            throw new InvalidDataException("The release files or version marker are invalid.");
        if (!OperatingSystem.IsWindows())
        {
            var path = Path.Combine(unpacked, executable);
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
            var launcher = Path.Combine(unpacked, "OmegaLauncher");
            if (File.Exists(launcher)) File.SetUnixFileMode(launcher, File.GetUnixFileMode(launcher) | UnixFileMode.UserExecute);
        }

        if (Directory.Exists(destination))
            throw new IOException($"The version directory already exists at {destination}.");
        Directory.Move(unpacked, destination);
        return destination;
    }
    finally
    {
        CleanTemporaryDirectory(extracted);
        CleanTemporaryDirectory(staging.FullName);
    }
}

static void CleanTemporaryDirectory(string path)
{
    try
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Could not remove temporary files at {path}. {error.Message}");
    }
}

internal sealed record Release(
    [property: JsonPropertyName("tag_name")] string Tag,
    [property: JsonPropertyName("assets")] ReleaseAsset[] Assets);

internal sealed record ReleaseAsset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("digest")] string? Digest);
