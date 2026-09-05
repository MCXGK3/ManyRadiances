using ManyRadiances.Module;
using ManyRadiances.Support;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Load
{
    /// <summary>
    /// 通过反射读取 DLL 的公开结构，不执行 Mod 入口。
    /// </summary>
    public sealed class ReflectionDllInspector : IDllInspector
    {
        public ModContent Inspect(LoadedDll dll, ModManifest manifest)
        {
            if (dll?.Assembly == null)
            {
                throw new ArgumentException("DLL 程序集为空。", nameof(dll));
            }

            ModContent content = new();
            CopyManifestContent(content, manifest);

            foreach (string resourceName in dll.Assembly.GetManifestResourceNames())
            {
                if (content.Battle.Resources.Any(resource => resource.Name == resourceName))
                {
                    continue;
                }

                content.Battle.Resources.Add(new ResourceInfo
                {
                    Name = resourceName,
                    Type = "Embedded",
                    Target = resourceName
                });
            }

            foreach (Type type in GetTypes(dll.Assembly))
            {
                if (type == null || type.IsAbstract)
                {
                    continue;
                }

                if (typeof(Modding.Mod).IsAssignableFrom(type))
                {
                    AddChange(content, type, BattleChangeKind.Other, "ModEntry");
                    continue;
                }

                if (typeof(MonoBehaviour).IsAssignableFrom(type))
                {
                    AddChange(content, type, BattleChangeKind.Object, "MonoBehaviour");
                }
            }

            HostLog.Debug("已检查 DLL：" + dll.Info?.Name + "。资源 "
                + content.Battle.Resources.Count + " 个，类型 "
                + content.Battle.Changes.Count + " 个。 ");
            return content;
        }

        private static void CopyManifestContent(ModContent content, ModManifest manifest)
        {
            if (manifest?.Battle == null)
            {
                return;
            }

            content.Battle.Changes.AddRange(manifest.Battle.Changes ?? new List<BattleChange>());
            content.Battle.Preloads.AddRange(manifest.Battle.Preloads ?? new List<PreloadInfo>());
            content.Battle.Resources.AddRange(manifest.Battle.Resources ?? new List<ResourceInfo>());
            content.Battle.Hooks.AddRange(manifest.Battle.Hooks ?? new List<HookInfo>());
        }

        private static void AddChange(ModContent content, Type type, BattleChangeKind kind, string name)
        {
            content.Battle.Changes.Add(new BattleChange
            {
                Name = name + ": " + type.FullName,
                Kind = kind,
                Target = type.FullName,
                TypeName = type.AssemblyQualifiedName
            });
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
                    HostLog.Warn("读取 DLL 类型时缺少依赖：" + loaderException.Message);
                }

                return exception.Types.Where(type => type != null);
            }
        }
    }
}
