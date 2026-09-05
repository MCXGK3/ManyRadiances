using ManyRadiances.Support;
using System.IO;
using System.Reflection;

namespace ManyRadiances.Load
{
    /// <summary>
    /// 使用 .NET 载入外部 DLL。
    /// </summary>
    public sealed class AssemblyDllLoader : IDllLoader
    {
        public LoadedDll Load(DllInfo info)
        {
            if (info == null)
            {
                throw new ArgumentNullException(nameof(info));
            }

            if (!File.Exists(info.Path))
            {
                throw new FileNotFoundException("找不到外部 DLL。", info.Path);
            }

            try
            {
                Assembly assembly = Assembly.LoadFrom(info.Path);
                HostLog.Info("已载入 DLL：" + info.Name + "。 ");

                return new LoadedDll
                {
                    Info = info,
                    Assembly = assembly
                };
            }
            catch (Exception exception)
            {
                HostLog.Error("载入 DLL 失败：" + info.Path, exception);
                throw;
            }
        }
    }
}
