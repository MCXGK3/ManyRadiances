using ManyRadiances.Load;
using ManyRadiances.Support;
using System.IO;

namespace ManyRadiances.Game
{
    /// <summary>
    /// 读取外部 DLL 的内嵌资源。
    /// 不回退到磁盘文件，资源必须来自程序集本身。
    /// </summary>
    public sealed class ResourceTool : IResourceTool
    {
        public Stream Read(LoadedDll dll, string name)
        {
            if (dll?.Assembly == null)
            {
                throw new ArgumentException("DLL 程序集为空。", nameof(dll));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("资源名称为空。", nameof(name));
            }

            Stream stream = dll.Assembly.GetManifestResourceStream(name);

            if (stream == null)
            {
                HostLog.Error("找不到内嵌资源：" + dll.Info?.Name + " / " + name);
                throw new FileNotFoundException("找不到内嵌资源。", name);
            }

            return stream;
        }
    }
}
