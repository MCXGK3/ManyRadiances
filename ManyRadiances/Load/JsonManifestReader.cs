using ManyRadiances.Module;
using ManyRadiances.Support;
using Newtonsoft.Json;
using System.IO;
using System.Text;

namespace ManyRadiances.Load
{
    /// <summary>
    /// 读取外部 Mod.json。
    /// </summary>
    public sealed class JsonManifestReader : IModManifestReader
    {
        public ModManifest Read(string file)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("找不到 Mod.json。", file);
            }

            string json = File.ReadAllText(file, Encoding.UTF8);
            ModManifest manifest = JsonConvert.DeserializeObject<ModManifest>(json);

            if (manifest == null)
            {
                throw new InvalidDataException("Mod.json 没有内容。 ");
            }

            FillDefaults(manifest);
            CheckManifest(manifest, file);
            return manifest;
        }

        private static void FillDefaults(ModManifest manifest)
        {
            if (string.IsNullOrWhiteSpace(manifest.Id))
            {
                manifest.Id = manifest.Name;
            }

            if (string.IsNullOrWhiteSpace(manifest.BattleMode))
            {
                manifest.BattleMode = "WholeBattle";
            }

            if (manifest.Battle == null)
            {
                manifest.Battle = new BattlePackage();
            }

            if (manifest.Battle.Changes == null)
            {
                manifest.Battle.Changes = new List<BattleChange>();
            }

            if (manifest.Battle.Preloads == null)
            {
                manifest.Battle.Preloads = new List<PreloadInfo>();
            }

            if (manifest.Battle.Resources == null)
            {
                manifest.Battle.Resources = new List<ResourceInfo>();
            }

            if (manifest.Battle.Hooks == null)
            {
                manifest.Battle.Hooks = new List<HookInfo>();
            }

            if (manifest.Dependencies == null)
            {
                manifest.Dependencies = new List<DependencyInfo>();
            }

            if (manifest.Settings == null)
            {
                manifest.Settings = new List<ModSetting>();
            }

            if (manifest.Run == null)
            {
                manifest.Run = new ModRun();
            }
        }

        private static void CheckManifest(ModManifest manifest, string file)
        {
            if (string.IsNullOrWhiteSpace(manifest.Id))
            {
                throw new InvalidDataException("Mod.json 缺少 Id：" + file);
            }

            if (string.IsNullOrWhiteSpace(manifest.Name))
            {
                manifest.Name = manifest.Id;
            }

            if (string.IsNullOrWhiteSpace(manifest.Dll))
            {
                throw new InvalidDataException("Mod.json 缺少 Dll：" + file);
            }

            if (string.IsNullOrWhiteSpace(manifest.Adapter))
            {
                throw new InvalidDataException("Mod.json 缺少 Adapter：" + file);
            }
        }
    }
}
