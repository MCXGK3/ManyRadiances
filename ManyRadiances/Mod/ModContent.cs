namespace ManyRadiances.Module
{
    /// <summary>
    /// All content of one external Mod.
    /// One battle is kept as one package. Its inner parts are not player choices.
    /// </summary>
    public sealed class ModContent
    {
        public BattlePackage Battle { get; set; } = new();
    }
}
