# ManyRadiances

The project now contains the host architecture for loading and controlling
external Radiance Mods as complete battle packages.

Each package has common descriptions for battle changes, preloads, resources,
Hooks, dependencies, settings, and run order. The main `Settings.Mods` list
stores every external Mod and its `Loaded` and `Enabled` state. Each external
Mod can have one Adapter in the shared Adapter folder for its special rules.

External Mod DLL files and their JSON files are runtime inputs. They are not
stored in the source tree or packed into the ManyRadiances source project.
不要再把这些 DLL 放到 `Managed/Mods` 的普通 Mod 目录中，否则 Modding API
可能会把它们当作独立 Mod 载入。

默认运行目录为 Hollow Knight 用户数据目录中的 `ManyRadiances/ExternalMods`：

```text
Hollow Knight 用户数据目录/
└─ ManyRadiances/
   └─ ExternalMods/
      └─ PURITY/
         ├─ PURITY.dll
         └─ Mod.json
```

`Mod.json` 至少需要包含 `Id`、`Name`、`Dll`、`Adapter` 和 `EntryType`。
其中 `Battle.Preloads` 用于在游戏开始前登记预加载对象。例如：

```json
{
  "Id": "PURITY",
  "Name": "PURITY",
  "Dll": "PURITY.dll",
  "Adapter": "PURITY",
  "EntryType": "PURITY.PURITY",
  "BattleMode": "WholeBattle",
  "Order": 30,
  "Battle": {
    "Preloads": []
  }
}
```

ManyRadiances 只会在 `Enabled` 为真且 `HostControlsStart` 为真时调用外部
Mod 的 `Initialize`。外部 DLL 仍然运行在游戏的同一个进程中，不能提供真正
的安全隔离；请只放入自己信任的 DLL。

The interfaces and data models are architecture only. DLL loading, JSON reading,
Mod activation, and special Adapter behavior are implemented in the current
runtime layer. A Mod without a matching Adapter or correct manifest is skipped.
