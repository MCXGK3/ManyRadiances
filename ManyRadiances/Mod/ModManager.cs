using ManyRadiances.Load;
using ManyRadiances.Module.Adapters;
using ManyRadiances.Support;
using System.IO;
using System.Linq;

namespace ManyRadiances.Module
{
    /// <summary>
    /// 管理外部 Mod 的发现、载入、启动和停止。
    /// </summary>
    public sealed class ModManager : IModManager
    {
        private const string ManifestFileName = "Mod.json";

        private readonly IDllScanner scanner;
        private readonly IModManifestReader manifestReader;
        private readonly IDllLoader dllLoader;
        private readonly IDllInspector dllInspector;
        private readonly IModAdapterCatalog adapterCatalog;
        private readonly IModContext context;

        public ModManager(
            IDllScanner scanner,
            IModManifestReader manifestReader,
            IDllLoader dllLoader,
            IDllInspector dllInspector,
            IModAdapterCatalog adapterCatalog,
            IModContext context)
        {
            this.scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
            this.manifestReader = manifestReader ?? throw new ArgumentNullException(nameof(manifestReader));
            this.dllLoader = dllLoader ?? throw new ArgumentNullException(nameof(dllLoader));
            this.dllInspector = dllInspector ?? throw new ArgumentNullException(nameof(dllInspector));
            this.adapterCatalog = adapterCatalog ?? throw new ArgumentNullException(nameof(adapterCatalog));
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public IReadOnlyList<(string sceneName, string objectName)> GetPreloadNames(string folder)
        {
            List<(string sceneName, string objectName)> result = new();
            HashSet<string> known = new(StringComparer.OrdinalIgnoreCase);

            foreach (DllInfo dll in scanner.Find(folder))
            {
                string manifestFile = GetManifestFile(dll.Path);

                if (!File.Exists(manifestFile))
                {
                    continue;
                }

                try
                {
                    ModManifest manifest = manifestReader.Read(manifestFile);

                    foreach (PreloadInfo preload in manifest.Battle.Preloads)
                    {
                        if (string.IsNullOrWhiteSpace(preload.Scene)
                            || string.IsNullOrWhiteSpace(preload.Path))
                        {
                            HostLog.Warn("忽略不完整的预加载描述：" + manifest.Name);
                            continue;
                        }

                        string key = preload.Scene + "\n" + preload.Path;

                        if (known.Add(key))
                        {
                            result.Add((preload.Scene, preload.Path));
                        }
                    }
                }
                catch (Exception exception)
                {
                    HostLog.Error("读取预加载配置失败：" + manifestFile, exception);
                }
            }

            HostLog.Debug("共登记 " + result.Count + " 个预加载对象。 ");
            return result;
        }

        public IReadOnlyList<ModInfo> Discover(string folder, Settings settings)
        {
            CheckSettings(settings);
            List<ModInfo> result = new();

            foreach (DllInfo dll in scanner.Find(folder))
            {
                string manifestFile = GetManifestFile(dll.Path);

                if (!File.Exists(manifestFile))
                {
                    HostLog.Debug("DLL 没有 Mod.json，跳过：" + dll.Path);
                    continue;
                }

                try
                {
                    ModManifest manifest = manifestReader.Read(manifestFile);
                    string manifestDll = GetManifestDllPath(dll.Path, manifest.Dll);

                    if (!PathsEqual(dll.Path, manifestDll))
                    {
                        HostLog.Warn("Mod.json 中的 DLL 与当前文件不一致：" + manifestFile);
                        continue;
                    }

                    ModState state = GetState(settings, manifest);
                    state.Name = manifest.Name;
                    state.Dll = manifest.Dll;
                    state.Loaded = false;

                    ModInfo mod = new()
                    {
                        Manifest = manifest,
                        Dll = dll,
                        Run = manifest.Run,
                        State = state,
                        Adapter = adapterCatalog.Find(manifest.Adapter)
                    };

                    if (mod.Adapter == null)
                    {
                        HostLog.Warn("找不到 Adapter：" + manifest.Adapter + "（" + manifest.Name + "）。");
                    }

                    result.Add(mod);
                }
                catch (Exception exception)
                {
                    HostLog.Error("发现 Mod 失败：" + dll.Path, exception);
                }
            }

            return result
                .OrderBy(mod => mod.Manifest.Order)
                .ThenBy(mod => mod.Manifest.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public void SetPreloadedObjects(Dictionary<string, Dictionary<string, GameObject>> objects)
        {
            context.Preloads.Set(objects);
        }

        public void Load(IReadOnlyList<ModInfo> mods, Settings settings)
        {
            CheckSettings(settings);

            foreach (ModInfo mod in mods ?? Array.Empty<ModInfo>())
            {
                if (mod?.State == null || mod.Dll == null)
                {
                    HostLog.Warn("跳过不完整的 Mod。 ");
                    continue;
                }

                try
                {
                    mod.LoadedDll = dllLoader.Load(mod.Dll);
                    mod.Content = mod.Adapter == null
                        ? dllInspector.Inspect(mod.LoadedDll, mod.Manifest)
                        : mod.Adapter.Describe(mod.LoadedDll, mod.Manifest);
                    mod.State.Loaded = true;
                    mod.Run.Stage = RunStage.Load;
                }
                catch (Exception exception)
                {
                    mod.State.Loaded = false;
                    HostLog.Error("载入 Mod 失败：" + mod.State.Name, exception);
                }
            }
        }

        public void StartEnabled(IReadOnlyList<ModInfo> mods, Settings settings)
        {
            CheckSettings(settings);

            foreach (ModInfo mod in Sort(mods))
            {
                if (mod?.State == null || !mod.State.Enabled)
                {
                    continue;
                }

                if (mod.Run == null || !mod.Run.HostControlsStart)
                {
                    HostLog.Warn("Mod 未允许由 ManyRadiances 控制启动，已跳过：" + mod.State.Name);
                    continue;
                }

                if (!mod.State.Loaded || mod.Adapter == null)
                {
                    HostLog.Warn("无法启动 Mod：" + mod?.State?.Name);
                    continue;
                }

                try
                {
                    mod.Run.Stage = RunStage.Prepare;
                    mod.Adapter.Prepare(mod, context);
                    mod.Run.Stage = RunStage.Runtime;
                    mod.Adapter.Start(mod, context);
                    mod.Started = true;
                    HostLog.Info("已启动完整战斗：" + mod.State.Name);
                }
                catch (Exception exception)
                {
                    mod.Started = false;
                    HostLog.Error("启动 Mod 失败：" + mod.State.Name, exception);
                }
            }
        }

        public void StopAll(IReadOnlyList<ModInfo> mods, Settings settings)
        {
            CheckSettings(settings);

            foreach (ModInfo mod in Sort(mods).Reverse())
            {
                if (mod == null || !mod.Started || mod.Adapter == null)
                {
                    continue;
                }

                try
                {
                    mod.Adapter.Stop(mod, context);
                    mod.Started = false;
                    mod.Run.Stage = RunStage.Load;
                    HostLog.Info("已停止完整战斗：" + mod.State?.Name);
                }
                catch (Exception exception)
                {
                    HostLog.Error("停止 Mod 失败：" + mod.State?.Name, exception);
                }
            }
        }

        public void UnloadAll(IReadOnlyList<ModInfo> mods, Settings settings)
        {
            StopAll(mods, settings);

            foreach (ModInfo mod in mods ?? Array.Empty<ModInfo>())
            {
                if (mod?.State == null)
                {
                    continue;
                }

                mod.State.Loaded = false;
                mod.Entry = null;
                mod.LoadedDll = null;
            }

            HostLog.Debug("已清除外部 Mod 的当前会话状态。 ");
        }

        private static string GetManifestFile(string dllPath)
        {
            string folder = Path.GetDirectoryName(dllPath);
            return Path.Combine(folder ?? string.Empty, ManifestFileName);
        }

        private static string GetManifestDllPath(string dllPath, string manifestDll)
        {
            string folder = Path.GetDirectoryName(dllPath) ?? string.Empty;
            return Path.GetFullPath(Path.Combine(folder, manifestDll));
        }

        private static bool PathsEqual(string left, string right)
        {
            return string.Equals(
                Path.GetFullPath(left),
                Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);
        }

        private static ModState GetState(Settings settings, ModManifest manifest)
        {
            ModState state = settings.Mods.FirstOrDefault(item =>
                item != null
                && string.Equals(item.Id, manifest.Id, StringComparison.OrdinalIgnoreCase));

            if (state != null)
            {
                return state;
            }

            state = new ModState
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Dll = manifest.Dll,
                Loaded = false,
                Enabled = false
            };
            settings.Mods.Add(state);
            return state;
        }

        private static IEnumerable<ModInfo> Sort(IReadOnlyList<ModInfo> mods)
        {
            return (mods ?? Array.Empty<ModInfo>())
                .Where(mod => mod?.Manifest != null)
                .OrderBy(mod => mod.Manifest.Order)
                .ThenBy(mod => mod.Manifest.Name, StringComparer.OrdinalIgnoreCase);
        }

        private static void CheckSettings(Settings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            if (settings.Mods == null)
            {
                settings.Mods = new List<ModState>();
            }
        }
    }
}
