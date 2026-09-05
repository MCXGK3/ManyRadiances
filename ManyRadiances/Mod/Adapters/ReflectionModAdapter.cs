using ManyRadiances.Load;
using ManyRadiances.Support;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// 使用外部 Mod 自己的入口启动完整战斗。
    /// 不复制外部源码，只创建入口对象并调用标准 Initialize。
    /// </summary>
    public sealed class ReflectionModAdapter : IModAdapter
    {
        private readonly IDllInspector inspector;

        public ReflectionModAdapter()
            : this(new ReflectionDllInspector())
        {
        }

        public ReflectionModAdapter(IDllInspector inspector)
        {
            this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        }

        public ModContent Describe(LoadedDll dll, ModManifest manifest)
        {
            return inspector.Inspect(dll, manifest);
        }

        public void Prepare(ModInfo mod, IModContext context)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }

            if (mod.LoadedDll?.Assembly == null)
            {
                throw new InvalidOperationException("Mod DLL 尚未载入：" + mod.State?.Name);
            }
            
            if (mod.Entry != null)
            {
                return;
            }

            Type entryType = FindEntryType(mod.LoadedDll.Assembly, mod.Manifest);
            mod.Entry = Activator.CreateInstance(entryType);
            HostLog.Debug("已创建 Mod 入口：" + entryType.FullName);
        }

        public void Start(ModInfo mod, IModContext context)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            Prepare(mod, context);
            MethodInfo initialize = FindMethod(
                mod.Entry.GetType(),
                "Initialize",
                new[] { typeof(Dictionary<string, Dictionary<string, GameObject>>) });

            if (initialize == null)
            {
                throw new MissingMethodException(mod.Entry.GetType().FullName, "Initialize");
            }

            try
            {
                initialize.Invoke(mod.Entry, new object[] { context.Preloads.GetAll() });
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw exception.InnerException;
            }

            HostLog.Info("已调用外部 Mod 入口：" + mod.State?.Name);
        }

        public void Stop(ModInfo mod, IModContext context)
        {
            if (mod?.Entry == null)
            {
                return;
            }

            if (mod.Entry is ITogglableMod togglable)
            {
                togglable.Unload();
                return;
            }

            MethodInfo unload = FindMethod(mod.Entry.GetType(), "Unload", Type.EmptyTypes);

            if (unload == null)
            {
                HostLog.Warn("外部 Mod 没有 Unload，无法自动移除其 Hook：" + mod.State?.Name);
                return;
            }

            try
            {
                unload.Invoke(mod.Entry, null);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw exception.InnerException;
            }
        }

        private static Type FindEntryType(Assembly assembly, ModManifest manifest)
        {
            Type[] types = GetTypes(assembly).ToArray();
            Type entryType = null;

            if (!string.IsNullOrWhiteSpace(manifest?.EntryType))
            {
                entryType = types.FirstOrDefault(type =>
                    string.Equals(type.FullName, manifest.EntryType, StringComparison.Ordinal));
            }

            if (entryType == null && !string.IsNullOrWhiteSpace(manifest?.Name))
            {
                entryType = types.FirstOrDefault(type =>
                    string.Equals(type.Name, manifest.Name, StringComparison.OrdinalIgnoreCase));
            }

            if (entryType == null)
            {
                entryType = types.FirstOrDefault(type =>
                    !type.IsAbstract && typeof(Modding.Mod).IsAssignableFrom(type));
            }

            if (entryType == null)
            {
                throw new MissingMemberException("DLL 中没有找到 Mod 入口：" + assembly.FullName);
            }

            return entryType;
        }

        private static MethodInfo FindMethod(Type type, string name, Type[] parameters)
        {
            return type.GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                parameters,
                null);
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
                    HostLog.Warn("读取外部 Mod 类型失败：" + loaderException.Message);
                }

                return exception.Types.Where(type => type != null);
            }
        }
    }
}
