using ManyRadiances.Game;

namespace ManyRadiances.Module
{
    /// <summary>
    /// 把多个小工具组合成 Adapter 的运行环境。
    /// </summary>
    public sealed class ModContext : IModContext
    {
        public IPreloadTool Preloads { get; }
        public IResourceTool Resources { get; }
        public IObjectTool Objects { get; }
        public IFsmTool Fsm { get; }
        public IHookTool Hooks { get; }

        public ModContext(
            IPreloadTool preloads,
            IResourceTool resources,
            IObjectTool objects,
            IFsmTool fsm,
            IHookTool hooks)
        {
            Preloads = preloads ?? throw new ArgumentNullException(nameof(preloads));
            Resources = resources ?? throw new ArgumentNullException(nameof(resources));
            Objects = objects ?? throw new ArgumentNullException(nameof(objects));
            Fsm = fsm ?? throw new ArgumentNullException(nameof(fsm));
            Hooks = hooks ?? throw new ArgumentNullException(nameof(hooks));
        }
    }
}
