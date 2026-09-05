using ManyRadiances.Load;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// ImmortalLight 的完整战斗 Adapter。
    /// 目前使用通用反射入口，后续如有特殊设置可在这里增加。
    /// </summary>
    [ModAdapter("Immortal")]
    public sealed class ImmortalAdapter : IModAdapter
    {
        private readonly ReflectionModAdapter runner = new();

        public ModContent Describe(LoadedDll dll, ModManifest manifest)
        {
            return runner.Describe(dll, manifest);
        }

        public void Prepare(ModInfo mod, IModContext context)
        {
            runner.Prepare(mod, context);
        }

        public void Start(ModInfo mod, IModContext context)
        {
            runner.Start(mod, context);
        }

        public void Stop(ModInfo mod, IModContext context)
        {
            runner.Stop(mod, context);
        }
    }
}
