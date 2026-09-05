using ManyRadiances.Load;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Special rules for the complete PURITY battle.
    /// The implementation will be added only after this architecture is approved.
    /// </summary>
    [ModAdapter("PURITY")]
    public sealed class PURITYAdapter : IModAdapter
    {
        public ModContent Describe(LoadedDll dll, ModManifest manifest)
        {
            throw new NotImplementedException();
        }

        public void Prepare(ModInfo mod, IModContext context)
        {
            throw new NotImplementedException();
        }

        public void Start(ModInfo mod, IModContext context)
        {
            throw new NotImplementedException();
        }

        public void Stop(ModInfo mod, IModContext context)
        {
            throw new NotImplementedException();
        }
    }
}
