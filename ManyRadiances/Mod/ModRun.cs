namespace ManyRadiances.Module
{
    /// <summary>
    /// Describes how one Mod starts and stops.
    /// </summary>
    public sealed class ModRun
    {
        public bool HostControlsStart { get; set; } = true;
        public RunStage Stage { get; set; }
        public CleanupPolicy Cleanup { get; set; }
        public string StartAction { get; set; }
        public string StopAction { get; set; }
    }

    public enum RunStage
    {
        Load,
        Prepare,
        Resource,
        Attach,
        Fsm,
        Hook,
        Runtime
    }

    public enum CleanupPolicy
    {
        None,
        DestroyObjects,
        RestoreSnapshot,
        ReloadScene,
        Unknown
    }
}
