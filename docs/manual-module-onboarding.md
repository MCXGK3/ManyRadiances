# 手动接入外部辐光 DLL

ManyRadiances 只在游戏启动时扫描模块。新增或替换 DLL/manifest 后必须完整重启游戏；不要把第三方 DLL 放在 `Managed/Mods` 或 `Managed/Mods/ManyRadiances` 的直接层级，否则 Modding API 可能先行加载它。

## 目录

每个模块使用独立目录：

```text
Managed/Mods/ManyRadiances/Modules/<module-id>/
├── module.json
└── <original-name>.dll
```

源码仓库只保存 manifest 示例、来源和兼容说明，不提交第三方 DLL、Cache 或 Settings。

## 1. 固定二进制身份

PowerShell 计算 SHA-256：

```powershell
Get-FileHash -LiteralPath '<完整 DLL 路径>' -Algorithm SHA256
```

`module.json.sha256` 必须填完整的 64 位值。适配规则与精确哈希绑定；DLL 更新一个字节都应视为新版本，不能沿用未经验证的专用清理规则。

再用 dnSpy/ILSpy 检查：

- 程序集名与 AssemblyVersion；
- 继承 `Modding.Mod` 的非抽象 Entry 类型完整名；
- 是否实现 `ITogglableMod`，以及 `Unload()` 是否对称解除全部 Hook；
- `Initialize`、`GetPreloadNames`、`PreloadSceneHooks`；
- `ModHooks.*`、`On.*`、`IL.*`、`SceneManager` 事件、DDOL、协程、AssetBundle；
- 给 Boss/Hero/Camera/对象池添加的组件及静态 Unity 引用。

同程序集名、同 Entry 不代表同一个 Mod。只要哈希或行为不同，就使用不同 `id`；Normalizer 会给它们生成独立程序集身份。

## 2. 选择安全适配器

- `nativeToggle`：只适用于 `ITogglableMod.Unload()` 基本对称的 DLL；仍可用 cleanup 补充场景组件清理。
- `reflectiveUnload`：存在普通 `Unload()` 但未实现接口。
- `sceneScoped`：修改只落在当前 `GG_Radiance` 场景，离场销毁即可恢复。
- 专用适配器：涉及 preload、DDOL、Hero/HUD、共享对象池、雕像或不可逆 FSM 时必须写受信代码并绑定精确哈希。
- `restartRequired`：无法证明可逆时的默认安全级别。

JSON 的 `adapter` 只能使用宿主内置 ID，不能指定 DLL 中任意方法或执行脚本。

## 3. 声明依赖、顺序与清理

最小检查项：

- 公共前置写入 `requiresMods`，例如 `Satchel`、`Vasi`、`HKMirror`、`WavLib`；依赖仍由 Modding API 正常加载，模块目录内不要复制公共库。
- 大型替换使用 `role=fullReplacement`、`loadPhase=BaseReplacement` 和 `absrad.fullReplacement`。
- 旧攻击修改使用 `legacyMutator`；扩展使用 `addon`。
- 已知不兼容项必须双方都写入 `conflictsWith`，避免只复制一份 manifest 时失去保护。
- `removeComponentTypes` 填停用后必须从场景对象移除的完整类型名。
- 修改 Hero/共享 FSM 时列入 `restoreFsmSnapshots`；修改全局实例字段时只能列出确实可安全恢复的精确字段。
- `resetStaticFields` 仅用于已审计的静态引用，不能把未知静态值一概清零。
- 只有完整验证五门结算、绑定、无伤、HUD 和 DreamReturn 后，才可声明 `capabilities.supportsBossSequence=true`；缺省值必须保持 `false`。

## 4. 验证

启动后在 Modules/Diagnostics 检查 Entry、哈希、依赖、支持等级和冲突。至少执行：

1. Vanilla → 新模块 → Vanilla → 另一模块，循环 10 次；
2. 同一模块连续复战 20 次；
3. 胜利、死亡、ESC、返回工坊和重新进入存档；
4. 停用后检查模块 Behaviour、Hook、协程、DDOL、对象池、Hero/HUD 与相机；
5. 确认对象数和内存不随轮次持续增长。

任何审计失败、HUD/继续按钮异常或外部状态残留都应保留为 `Experimental`/`RestartRequired`，不要通过修改哈希或强制绕过冲突。

## Laser Hudiance (Sin) 示例

仓库的 `Examples/LegacyLocal/laser-hudiance-sin/module.json` 绑定：

- SHA-256 `2D6ADA0B177A49673FBBA3DF29CED6293E13FFAE76653BC531023631C6C763BA`
- 版本 `m.x.1.1`，文件名 `laser.hudiance.dll`
- Entry `ElderFu.ElderFu`
- 前置 `Satchel`
- 停用补充清理 `ElderFu.Radiance`
- 与 `nightclub-radiance` 双向冲突

Sin 比 Nightclub 多出 `ElderFu.WR` FSM action 和 `HealthManager.TakeDamage` 生命周期，因此不能作为 Nightclub 的哈希别名。
