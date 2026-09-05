using ManyRadiances.Module;

namespace ManyRadiances.Game
{
    /// <summary>
    /// Adds and removes Hooks for a battle Mod.
    /// </summary>
    public interface IHookTool
    {
        void Add(HookInfo info);
        void Remove(HookInfo info);
    }
}
