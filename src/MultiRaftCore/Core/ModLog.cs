using BepInEx.Logging;

namespace MultiRaftCore.Core
{
    public static class ModLog
    {
        private static ManualLogSource _logger;

        public static bool IsInitialized => _logger != null;

        public static void Init(ManualLogSource logger)
        {
            _logger = logger;
        }

        public static void Info(string message)
        {
            if (_logger != null)
            {
                _logger.LogInfo(message);
            }
        }

        public static void Debug(string message)
        {
            if (_logger != null && MultiRaftConfig.VerboseLogging != null && MultiRaftConfig.VerboseLogging.Value)
            {
                _logger.LogDebug(message);
            }
        }

        public static void Warning(string message)
        {
            if (_logger != null)
            {
                _logger.LogWarning(message);
            }
        }

        public static void Error(string message)
        {
            if (_logger != null)
            {
                _logger.LogError(message);
            }
        }
    }
}
