namespace BotTest.Web;

public sealed record RunningBuild(string Version, string BuildId, string? NewerVersion, bool UpdateUnavailable, bool Mismatch)
{
    private static readonly string Id = typeof(RunningBuild).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..8];
    private static readonly System.Version Local = InstalledBuild.Read(AppContext.BaseDirectory, true);
    private static readonly string Compiled = typeof(RunningBuild).Assembly.GetName().Version!.ToString();
    private static readonly object Gate = new();
    private static DateTime checkedAt;
    private static RunningBuild? cached;

    internal static RunningBuild Current()
    {
        lock (Gate)
        {
            if (cached != null && DateTime.UtcNow - checkedAt < TimeSpan.FromSeconds(15)) return cached;
            bool packaged = File.Exists(Path.Combine(AppContext.BaseDirectory, "VERSION"));
            var version = packaged ? Local.ToString() : "dev";
            bool mismatch = packaged && (Local.Build < 0 || Local.Major == 0 && Local.Minor == 0 && Local.Build == 0 ||
                Compiled != (Local.Revision < 0 ? version + ".0" : version));
            bool offline = Environment.GetEnvironmentVariable("OMEGABOT_UPDATE_UNAVAILABLE") == "1";
            System.Version? latest = null;
            try { latest = InstalledBuild.List(true).Select(x => x.Version).Max(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { offline = true; }
            if (System.Version.TryParse(Environment.GetEnvironmentVariable("OMEGABOT_LATEST"), out var remote) &&
                (latest == null || remote > latest)) latest = remote;
            checkedAt = DateTime.UtcNow;
            return cached = new(version, Id, packaged && latest > Local ? latest.ToString() : null, offline, mismatch);
        }
    }
}
