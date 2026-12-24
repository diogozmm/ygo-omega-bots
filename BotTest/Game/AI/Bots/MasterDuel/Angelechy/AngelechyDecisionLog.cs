using System.Text;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>
    /// Plain-text decision log, one file per duel: ~/Library/Logs/Angelechy/duel-*.log.
    /// ANGELECHY_LOG=0 disables it, ANGELECHY_LOG_DIR changes the folder.
    /// (Same format as the Blitzclique log, kept separate so the two bots never share a file.)
    /// </summary>
    public sealed class AngelechyDecisionLog
    {
        private readonly object _gate = new();
        private readonly bool _enabled;
        private readonly string _directory;
        private string? _path;

        private readonly string _prefix;

        public AngelechyDecisionLog(string prefix = "")
        {
            _prefix = prefix;
            _enabled = Environment.GetEnvironmentVariable("ANGELECHY_LOG") != "0";
            _directory = Environment.GetEnvironmentVariable("ANGELECHY_LOG_DIR") is { Length: > 0 } dir
                ? dir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "Angelechy");
        }

        public string? CurrentPath => _path;

        public void StartDuel(string reason)
        {
            if (!_enabled)
                return;

            lock (_gate)
            {
                try
                {
                    Directory.CreateDirectory(_directory);
                    _path = Path.Combine(_directory, $"duel-{_prefix}{DateTime.Now:yyyyMMdd-HHmmss-fff}.log");
                    File.AppendAllText(_path, $"# Angelechy decision log - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({reason}){Environment.NewLine}", Encoding.UTF8);
                }
                catch
                {
                    _path = null;
                }
            }
        }

        public void Write(int turn, string phase, string category, string message)
        {
            if (!_enabled)
                return;

            lock (_gate)
            {
                if (_path == null)
                    StartDuel("first decision");
                if (_path == null)
                    return;

                try
                {
                    File.AppendAllText(_path, $"{DateTime.Now:HH:mm:ss.fff} T{turn,-2} {phase,-7} [{category}] {message}{Environment.NewLine}", Encoding.UTF8);
                }
                catch
                {
                    // Logging must never break the duel.
                }
            }
        }
    }
}
