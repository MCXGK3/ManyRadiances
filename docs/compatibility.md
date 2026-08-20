# 已知辐光模块兼容性矩阵

兼容结论与 DLL SHA-256 绑定。表中的“默认等级”是安全下限，不等于最终验收结果；未完成游戏内循环前不能升级为 `StableHotSwitch`。

| 模块 | 角色 | 当前建议适配器 | 默认等级 | 说明 |
| --- | --- | --- | --- | --- |
| Iron Head Radiance 1.0.0.0 | legacyMutator | `nativeToggle` | Experimental | 原生 Unload 对称移除 SceneManager 回调；首批闭环样例。 |
| Double Radiance 1.0.0.0 | addon | `doubleRadiance` | Experimental | 专用适配器在 Initialize 后立即调用已知 `AddFinder`，解决仅新游戏/读档才生效的问题。 |
| Omega Radiance | fullReplacement | `omegaRadiance` | Experimental | 专用适配器在动态 Initialize 后显式调用静态 AddComponent，确保读档完成后仍给 GameManager 挂载 AbsFinder；等待游戏复验。 |
| Any Radiance 3.0 | fullReplacement | `any3Restricted` | Experimental | 精确哈希受限适配；额外修复上游缺失的 Final Hit 字典键，并在离场前恢复 HUD/Hero、Tele Out 动画和场景 GlobalPool；终局带 18 秒保底结算。 |
| Quasar Radiance | fullReplacement | `any3Restricted` | Experimental | 复用 Any 3 受限架构但保持独立缓存程序集，同样应用终局与共享状态保护。 |
| PURITY 0.0.3.0 | fullReplacement | `rotaelisRadiance` | Experimental | v9 精确哈希代理；原场景/雕像 Hook 永不运行，当前 scene handle 独占背景/Gate，BGM 使用私有 MusicCue，视觉雕像预览可逆。 |
| Sunset Radiance 0.0.1.0 | fullReplacement | `rotaelisRadiance` | Experimental | 手上 DLL 对应旧版 `test` 程序集；与 PURITY 共用隔离战斗会话，保留原雕像且不会留下梦钉状态或人群/背景污染。 |
| AuraRad | fullReplacement | `auraRadiance` | Experimental | 停用除 DDOL/相机/静态贴图和 AuraInfiniteDash 外，还恢复共享 tk2d Material.mainTexture，并按所有权恢复剑雨写入对象池 Sword/Nail 的 Rigidbody2D 零重力与速度；等待循环复验。 |
| Uradiance | fullReplacement | `uradiance` | Experimental | 精确适配器复用独享 slash preload、追踪 DDOL 并恢复 `slash_go`；仍需游戏循环验收。 |
| Immortal Light | legacyMutator | `nativeToggle` + scene boundary | Experimental | 顶层 Hook 可卸载，Boss/FSM 改动依赖离场销毁；目前仍保留内置回退。 |
| Any Radiance 1/2/Prime | legacyMutator | `deferredFinder` | Experimental | Initialize 只挂读档回调，专用适配器会动态补装精确 Finder；Any 2 同时清理 Sprite 缓存并保护共享材质。 |
| Atomic / Supernova | legacyMutator | `deferredFinder` | Experimental | Atomic 原本只等待下一次 HeroController.Awake；现直接补装 Finder。Supernova 同时清理 Sprite 缓存。 |
| Dumb / Ultimatum | legacyMutator | `nativeToggle` | Experimental | 通过场景/FSM Hook 生效；Dumb 的 Hero FSM 仍需额外循环测试。 |
| 夜店辐光 | legacyMutator | `nativeToggle` | Experimental | 旧 DLL Hook 对称；等待精确 manifest 与游戏内验证。 |
| Laser Hudiance (Sin) | legacyMutator | `nativeToggle` | Experimental | 精确哈希 `5BF183…A47623`；比 Nightclub 多 `WR` 与伤害 Hook，使用独立程序集身份并与 Nightclub 双向互斥。 |
| Forgotten Light | legacyMutator | `builtInLegacy` | Experimental | 当前只保留内置回退；停用会恢复对象池 Sword 的 speed/FloatAdd 与 Sword Wall 的 speed/easeType，外部版本待确认。 |
| Abskoth | addon | `restartRequired` | RestartRequired | 多个全局 Hook 与常驻 prefab，无原生 Unload。 |
| Marmalade | addon | `restartRequired` | RestartRequired | 直接替换 FSM action；只有快照验证后才可能升级。 |
| RadianceExtras | addon | `restartRequired` | RestartRequired | 常驻 Hook 和多个 preload，无卸载。 |
| Biblically Accurate Lasers | addon | `restartRequired` | RestartRequired | 设置只控制下一场行为，不是生命周期 Unload。 |

RNGRadiance 明确不在本阶段范围内，不应通过改名或通用 manifest 绕过。若要接入新版本，流程是：验证来源与 DLL 哈希、读取 Cecil 元数据、审计 Initialize/Unload/preload/DDOL/FSM、选择安全下限适配器、完成本地集成测试，最后再做 10/20 轮游戏内验收。

## Dumb Radiance 限伤机制记录

当前精确旧实现不做 MR 行为修补，只记录上游机制：

- 初始化时 `health_lock = hp - 50`，所以首个伤害窗口最多实际扣 50 HP。
- `Update` 每帧执行 `cycle++` 后 `cycle %= 900`；当 `cycle % 250 == 0` 时，下一窗口改为 `health_lock = hp - 20`。
- 只有当前 HP 低于 lock 且仍高于 FSM 的 `P2 Spike Waves` 阈值时才回填 HP；进入该阶段后不再由这段逻辑回填。
- 因为计数器在 900 取模，触发间隔实际按 `250 / 250 / 250 / 150` 帧循环，并不是永远严格每 250 帧。

这属于 Dumb Radiance 自身战斗设计，不应被 MR 的卸载审计误判为泄漏。若以后修改机制，需要另开精确哈希补丁而不是在通用适配器里改变伤害。

## 复制源码退出状态

旧复制实现已经全部移出仓库工作树，仅保留 `forgottenlight.cs`。所需公共 using 已改为宿主的 `GlobalUsings.cs`，不再依赖旧实现的 helper 文件。删除文件保存在本地 `BuildBackups/*-retired-copied-sources` 中，正式提交表现为删除；分析区中的上游源码/DLL 不受影响。

## 已验证来源

- Iron Head Radiance: <https://github.com/Clazex/HollowKnight.IronHeadRadiance>
- Double Radiance: <https://github.com/ygsbzr/HollowKnight.DoubleRadiance>
- Omega Radiance: <https://github.com/Talezshadid/Omega-Radiance>
- Any Radiance 3.0: <https://github.com/jngo102/AnyRadiance>
- Quasar Radiance: <https://github.com/Talezshadid/Shattered-Quasar->
- PURITY: <https://github.com/Rotaelis/PURITY>
- Sunset Radiance: <https://github.com/Rotaelis/SunSet-Rad>
- AuraRad: <https://github.com/OsHK00/AuraRad>
- Immortal Light: <https://github.com/MCXGK3/ImmortalLight>
- Marmalade: <https://github.com/TheMathGeek314/Marmalade>
- RadianceExtras: <https://github.com/Zickles/RadianceExtras>
- Abskoth: <https://github.com/AngelSassin/Abskoth>
- Biblically Accurate Lasers: <https://github.com/thegodfriend/BiblicallyAccurateLasers>
