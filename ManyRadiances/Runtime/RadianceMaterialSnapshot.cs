using System;
using System.Collections.Generic;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Protects the shared tk2d material assets used by Absolute Radiance.
    /// Several older mods replace Material.mainTexture in-place, so destroying
    /// the battle scene alone does not undo their visual changes.
    /// </summary>
    internal sealed class RadianceMaterialSnapshot
    {
        private readonly Dictionary<int, MaterialState> _materials =
            new Dictionary<int, MaterialState>();
        private On.PlayMakerFSM.hook_OnEnable _hook;
        private ModuleLog _log;

        public int CapturedCount => _materials.Count;

        public void Install(ModuleLog log)
        {
            if (_hook != null) return;
            _log = log;
            _hook = CaptureBeforeEnable;
            On.PlayMakerFSM.OnEnable += _hook;
            _log?.Info("Installed shared Radiance material snapshot hook");
        }

        public void Uninstall()
        {
            if (_hook == null) return;
            On.PlayMakerFSM.OnEnable -= _hook;
            _hook = null;
            _log?.Info("Removed shared Radiance material snapshot hook");
        }

        public int Restore()
        {
            int restored = 0;
            foreach (MaterialState state in _materials.Values)
            {
                if (state.Material == null) continue;
                try
                {
                    state.Material.mainTexture = state.MainTexture;
                    restored++;
                }
                catch (Exception exception)
                {
                    _log?.Error(exception, $"Restore shared material {state.Name}");
                }
            }
            _materials.Clear();
            _log?.Info($"Restored {restored} shared Radiance material texture(s)");
            return restored;
        }

        private void CaptureBeforeEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            if (self != null && self.gameObject != null && self.gameObject.name == "Absolute Radiance" &&
                self.FsmName == "Control")
                Capture(self.gameObject);
            orig(self);
        }

        private void Capture(GameObject boss)
        {
            tk2dSprite sprite = boss.GetComponent<tk2dSprite>();
            Material[] materials = sprite?.Collection?.materials;
            if (materials == null) return;

            int added = 0;
            foreach (Material material in materials)
            {
                if (material == null) continue;
                int id = material.GetInstanceID();
                if (_materials.ContainsKey(id)) continue;
                _materials[id] = new MaterialState(material, material.mainTexture);
                added++;
            }
            if (added > 0)
                _log?.Info($"Captured {added} shared tk2d material texture(s) before module visual mutation");
        }

        private sealed class MaterialState
        {
            public MaterialState(Material material, Texture mainTexture)
            {
                Material = material;
                MainTexture = mainTexture;
                Name = material?.name ?? "<destroyed>";
            }

            public Material Material { get; }
            public Texture MainTexture { get; }
            public string Name { get; }
        }
    }
}
