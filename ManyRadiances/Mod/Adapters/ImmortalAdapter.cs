using ManyRadiances.Load;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Special rules for ImmortalLight.
    /// Implementation will be added later.
    /// </summary>
    [ModAdapter("Immortal")]
    public sealed class ImmortalAdapter : IModAdapter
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
