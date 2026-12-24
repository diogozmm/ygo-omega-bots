using System.Text;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// Local, optional decision log. It is written only to a file so the duel UI and the BotTest panel
    /// never show the bot's intention while you practice. Read it after the duel.
    ///
    ///   POWERPATRON_LOG=0         disables it
    ///   POWERPATRON_LOG_DIR=path  changes the folder (default: ~/Library/Logs/PowerPatron)
    /// </summary>
    public sealed class PowerPatronDecisionLog
    {
        private readonly object _gate = new();
        private readonly bool _enabled;
        private readonly string _directory;
        private readonly string _prefix;
        private string? _path;

        public PowerPatronDecisionLog(string prefix = "")
        {
            _prefix = prefix;
            _enabled = Environment.GetEnvironmentVariable("POWERPATRON_LOG") != "0";
            _directory = Environment.GetEnvironmentVariable("POWERPATRON_LOG_DIR") is { Length: > 0 } dir
                ? dir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "PowerPatron");
        }

        public string? CurrentPath => _path;

        /// <summary>Starts a new file for a new duel.</summary>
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
                    File.AppendAllText(_path, $"# Power Patron decision log - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({reason}){Environment.NewLine}", Encoding.UTF8);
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
