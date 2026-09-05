using ManyRadiances.Game;

namespace ManyRadiances.Module
{
    /// <summary>
    /// Game services given to an Adapter.
    /// This keeps Adapters composed from small tools instead of using inheritance.
    /// </summary>
    public interface IModContext
    {
        IPreloadTool Preloads { get; }
        IResourceTool Resources { get; }
        IObjectTool Objects { get; }
        IFsmTool Fsm { get; }
        IHookTool Hooks { get; }
    }
}
