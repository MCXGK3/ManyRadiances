# External Mods

Each external DLL is one complete battle package. The player enables or disables
the whole package. Skills inside a package are not separate choices.

Example:

```text
Modules/
└─ PURITY/
   ├─ PURITY.dll
   └─ Mod.json
```

The `Mod.json` file describes the package and chooses its Adapter. The Adapter
contains only the special rules needed by that external DLL. Adapter classes are
found by their `ModAdapter` attribute; there is no hard-coded Mod list.

Planned fields:

```json
{
  "Name": "PURITY",
  "Dll": "PURITY.dll",
  "Adapter": "PURITY",
  "BattleMode": "WholeBattle",
  "Order": 30,
  "Dependencies": [],
  "Settings": [],
  "Run": {
    "HostControlsStart": true
  }
}
```

The enabled and loaded states are kept in the main Mod settings:

```json
{
  "Mods": [
    {
      "Id": "PURITY",
      "Name": "PURITY",
      "Dll": "PURITY.dll",
      "Loaded": true,
      "Enabled": true
    }
  ]
}
```

`Loaded` is the current game-session state. `Enabled` is the player's choice.
The manager reads this one list directly. There is no separate Mod plan.

The loader, JSON reader, Adapter catalog, and game tools are interfaces only.
Their concrete behavior will be added in a later step.
