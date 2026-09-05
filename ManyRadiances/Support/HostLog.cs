namespace ManyRadiances.Support
{
    /// <summary>
    /// ManyRadiances 的统一日志入口。
    /// </summary>
    public static class HostLog
    {
        private const string Prefix = "[ManyRadiances] ";

        public static void Info(string message)
        {
            Modding.Logger.Log(Prefix + message);
        }

        public static void Debug(string message)
        {
            Modding.Logger.LogDebug(Prefix + message);
        }

        public static void Warn(string message)
        {
            Modding.Logger.LogWarn(Prefix + message);
        }

        public static void Error(string message)
        {
            Modding.Logger.LogError(Prefix + message);
        }

        public static void Error(string message, Exception exception)
        {
            Modding.Logger.LogError(Prefix + message + "\n" + exception);
        }
    }
}
