using ManyRadiances.Load;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Describes and controls one external Mod.
    /// The adapter controls the whole battle package; it does not split the battle
    /// into player-selectable skills.
    /// </summary>
    public interface IModAdapter
    {
        ModContent Describe(LoadedDll dll, ModManifest manifest);

        void Prepare(ModInfo mod, IModContext context);

        void Start(ModInfo mod, IModContext context);

        void Stop(ModInfo mod, IModContext context);
    }
}
