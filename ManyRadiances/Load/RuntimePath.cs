using ManyRadiances.Support;
using System.IO;

namespace ManyRadiances.Load
{
    /// <summary>
    /// 运行时外部 Mod 的目录。
    /// 该目录位于游戏用户数据目录，不属于源码目录，也不属于 Mod 扫描目录。
    /// </summary>
    public static class RuntimePath
    {
        public const string FolderName = "ExternalMods";

        public static string GetModuleFolder()
        {
            string dataFolder = Application.persistentDataPath;

            if (string.IsNullOrWhiteSpace(dataFolder))
            {
                HostLog.Warn("无法读取游戏用户数据目录，使用游戏程序目录。 ");
                dataFolder = AppDomain.CurrentDomain.BaseDirectory;
            }

            return Path.Combine(dataFolder, "ManyRadiances", FolderName);
        }
    }
}
