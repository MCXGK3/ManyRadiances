# ManyRadiances

The project now contains the host architecture for loading and controlling
external Radiance Mods as complete battle packages.

Each package has common descriptions for battle changes, preloads, resources,
Hooks, dependencies, settings, and run order. The main `Settings.Mods` list
stores every external Mod and its `Loaded` and `Enabled` state. Each external
Mod can have one Adapter in the shared Adapter folder for its special rules.

The interfaces and data models are architecture only. DLL loading, JSON reading,
Mod activation, and the specific Adapter behavior are not implemented yet.
