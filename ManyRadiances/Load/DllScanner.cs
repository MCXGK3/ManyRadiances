using ManyRadiances.Support;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Load
{
    /// <summary>
    /// 扫描运行时目录中的 DLL。
    /// 是否为可用 Mod，之后由 Mod.json 决定。
    /// </summary>
    public sealed class DllScanner : IDllScanner
    {
        public IReadOnlyList<DllInfo> Find(string folder)
        {
            List<DllInfo> result = new();

            if (!Directory.Exists(folder))
            {
                HostLog.Warn("外部 Mod 目录不存在：" + folder);
                return result;
            }

            try
            {
                IEnumerable<string> files = Directory
                    .EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

                foreach (string file in files)
                {
                    result.Add(CreateInfo(file));
                }
            }
            catch (Exception exception)
            {
                HostLog.Error("扫描外部 Mod 目录失败：" + folder, exception);
            }

            HostLog.Debug("扫描到 " + result.Count + " 个 DLL。 ");
            return result;
        }

        private static DllInfo CreateInfo(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string version = string.Empty;

            try
            {
                AssemblyName assemblyName = AssemblyName.GetAssemblyName(file);
                name = assemblyName.Name;
                version = assemblyName.Version?.ToString() ?? string.Empty;
            }
            catch (Exception exception)
            {
                HostLog.Warn("无法读取 DLL 信息，将使用文件名：" + file + "。" + exception.Message);
            }

            return new DllInfo
            {
                Name = name,
                Path = file,
                Version = version
            };
        }
    }
}
