using System.Text;

namespace BotTest.Game.AI.Brains
{
    /// <summary>
    /// Local decision log shared by deck brains (one file per duel). It is written only to a file so the duel UI
    /// and the BotTest panel never show the bot's intention while you practice. Read it after the duel.
    ///
    ///   {ENV}_LOG=0         disables it      (ENV = <c>envPrefix</c>, e.g. DMG_LOG=0)
    ///   {ENV}_LOG_DIR=path  changes the folder (default: ~/Library/Logs/{folder})
    ///
    /// Older brains keep their own copy of this class; new brains use this one.
    /// </summary>
    public sealed class DeckDecisionLog
    {
        private readonly object _gate = new();
        private readonly bool _enabled;
        private readonly string _directory;
        private readonly string _prefix;
        private readonly string _title;
        private string? _path;

        public DeckDecisionLog(string folder, string envPrefix, string title, string prefix = "")
        {
            _prefix = prefix;
            _title = title;
            _enabled = Environment.GetEnvironmentVariable($"{envPrefix}_LOG") != "0";
            _directory = Environment.GetEnvironmentVariable($"{envPrefix}_LOG_DIR") is { Length: > 0 } dir
                ? dir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", folder);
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
                    File.AppendAllText(_path, $"# {_title} decision log - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({reason}){Environment.NewLine}", Encoding.UTF8);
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
