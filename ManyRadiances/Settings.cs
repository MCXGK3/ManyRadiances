using ManyRadiances.Runtime;
using System;
using System.Collections.Generic;

namespace ManyRadiances
{
    public sealed class Settings
    {
        public int schemaVersion = 6;

        // Schema v6 owns one configuration, an applied/pending copy and the host switch. The
        // schema-v4 fields below remain serialized for one compatibility release.
        public LoadoutProfile appliedConfiguration;
        public LoadoutProfile pendingConfiguration;
        public List<LoadoutProfile> legacyLoadoutsBackup = new List<LoadoutProfile>();
        public bool hostEnabled = true;
        public bool enableInPantheons;
        public string appearanceMode = RadianceAppearanceMode.Module.ToString();

        // Schema v4 named loadouts, retained as a read-only migration source.
        public List<LoadoutProfile> loadouts = new List<LoadoutProfile>();
        public string currentLoadoutId;
        public string pendingLoadoutId;
        public string diagnosticsLevel = "Normal";
        public List<string> acknowledgedCompatibilityWarnings = new List<string>();
        public bool legacySettingsMigrated;

        // Kept for one compatibility release. SettingsMigrator consumes these fields.
        public bool any1;
        public bool any2;
        public bool any3;
        public bool Ultimatum;
        public int Atomic;
        public bool Dumb;
        public bool Supernova;
        public bool anyPrime;
        public bool IronHead;
        public bool forgottenlight;
        public bool inPat;
        public bool immortalLight;
        public string super = "我去";
        public string main = "原神";
        public string gg = "原初之神";
        public string grs = "恭喜";

        [NonSerialized]
        public bool test;
    }
}
