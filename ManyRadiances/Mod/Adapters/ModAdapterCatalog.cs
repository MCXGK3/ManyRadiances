using ManyRadiances.Support;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// 扫描宿主程序集中的 Adapter，并按名称保存。
    /// </summary>
    public sealed class ModAdapterCatalog : IModAdapterCatalog
    {
        private readonly Dictionary<string, IModAdapter> adapters =
            new(StringComparer.OrdinalIgnoreCase);

        public void Scan(Assembly assembly)
        {
            if (assembly == null)
            {
                throw new ArgumentNullException(nameof(assembly));
            }

            foreach (Type type in GetTypes(assembly))
            {
                if (type == null || type.IsAbstract || !typeof(IModAdapter).IsAssignableFrom(type))
                {
                    continue;
                }

                ModAdapterAttribute attribute = type.GetCustomAttribute<ModAdapterAttribute>();

                if (attribute == null || string.IsNullOrWhiteSpace(attribute.Name))
                {
                    continue;
                }

                try
                {
                    IModAdapter adapter = (IModAdapter)Activator.CreateInstance(type);
                    adapters[attribute.Name] = adapter;
                    HostLog.Debug("已登记 Adapter：" + attribute.Name);
                }
                catch (Exception exception)
                {
                    HostLog.Error("创建 Adapter 失败：" + type.FullName, exception);
                }
            }
        }

        public IReadOnlyList<IModAdapter> FindAll()
        {
            return adapters.Values.ToList();
        }

        public IModAdapter Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            if (!adapters.TryGetValue(name, out IModAdapter adapter))
            {
                HostLog.Warn("未登记 Adapter：" + name);
                return null;
            }

            return adapter;
        }

        private static IEnumerable<Type> GetTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                foreach (Exception loaderException in exception.LoaderExceptions.Where(item => item != null))
                {
                    HostLog.Warn("读取 Adapter 类型失败：" + loaderException.Message);
                }

                return exception.Types.Where(type => type != null);
            }
        }
    }
}
