using ManyRadiances.Load;

namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Special rules for AnyRadiance 2.0.
    /// Implementation will be added later.
    /// </summary>
    [ModAdapter("Any2")]
    public sealed class Any2Adapter : IModAdapter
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
