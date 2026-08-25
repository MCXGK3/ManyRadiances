# 已知辐光模块兼容性矩阵

兼容结论与 DLL SHA-256 绑定。表中的“默认等级”是安全下限，不等于最终验收结果；未完成游戏内循环前不能升级为 `StableHotSwitch`。

表中全部精确已知版本以及内置 Forgotten Light 已开放五门，但继续按 `Experimental` 发布。五门中 MR 会在模块 Hook 外层恢复原版终局 FSM；这表示“允许实机验收”，不代表每个组合已经完成五门胜利认证。未知哈希和未来模块仍默认禁止五门。

| 模块 | 角色 | 当前建议适配器 | 默认等级 | 说明 |
| --- | --- | --- | --- | --- |
| Iron Head Radiance 1.0.0.0 | legacyMutator | `nativeToggle` | Experimental | 原生 Unload 对称移除 SceneManager 回调；首批闭环样例。 |
| Double Radiance 1.0.0.0 | addon | `doubleRadiance` | Experimental | 专用适配器在 Initialize 后立即调用已知 `AddFinder`，解决仅新游戏/读档才生效的问题。 |
| Omega Radiance | fullReplacement | `omegaRadiance` | Experimental | 专用适配器在动态 Initialize 后显式调用静态 AddComponent，确保读档完成后仍给 GameManager 挂载 AbsFinder；等待游戏复验。 |
| Any Radiance 3 | fullReplacement | `any3Restricted` | Experimental | 精确哈希受限适配；额外修复上游缺失的 Final Hit 字典键，并在离场前恢复 HUD/Hero、Tele Out 动画和场景 GlobalPool；终局带 18 秒保底结算。 |
| Quasar Radiance | fullReplacement | `any3Restricted` | Experimental | 复用 Any 3 受限架构但保持独立缓存程序集，同样应用终局与共享状态保护。 |
| PURITY 0.0.3.0 | fullReplacement | `rotaelisRadiance` | Experimental | v12 精确哈希代理；原场景/雕像 Hook 永不运行，当前 scene handle 独占背景/Gate，BGM 使用私有 MusicCue，视觉雕像预览可逆。 |
| Sunset Radiance 0.0.1.0 | fullReplacement | `rotaelisRadiance` | Experimental | 手上 DLL 对应旧版 `test` 程序集；与 PURITY 共用隔离战斗会话，保留原雕像且不会留下梦钉状态或人群/背景污染。 |
| AuraRad | fullReplacement | `auraRadiance` | Experimental | 停用除 DDOL/相机/静态贴图和 AuraInfiniteDash 外，还恢复共享 tk2d Material.mainTexture，并按所有权恢复剑雨写入对象池 Sword/Nail 的 Rigidbody2D 零重力与速度；等待循环复验。 |
| Uradiance | fullReplacement | `uradiance` | Experimental | 精确适配器复用独享 slash preload、追踪 DDOL 并恢复 `slash_go`；仍需游戏循环验收。 |
| Immortal Light | legacyMutator | `immortalLight` + scene boundary | Experimental | 顶层 Hook 可卸载，Boss/FSM 改动依赖离场销毁；五门内由 MR 临时覆盖上游 `inPantheon`，离场恢复用户原值，目前仍保留内置回退。 |
| Any Radiance 1/2/Prime | legacyMutator | `deferredFinder` | Experimental | Initialize 只挂读档回调，专用适配器会动态补装精确 Finder；Any 2 同时清理 Sprite 缓存并保护共享材质。 |
| Atomic / Supernova | legacyMutator | `deferredFinder` | Experimental | Atomic 原本只等待下一次 HeroController.Awake；现直接补装 Finder。Supernova 同时清理 Sprite 缓存。 |
| Dumb Radiance | legacyMutator | `nativeToggle` | Experimental | 通过场景/FSM Hook 生效；Hero FSM 仍需额外循环测试。 |
| Ultimatum Radiance 1.0.0.0 (HK 1.5) | legacyMutator | `nativeToggle` | Experimental | 改用 EarlyHemisphere 的 1.5 Release；v12 将 9 处遗留 ModCommon FSM 调用改到 SFCore，玩家只需 SFCore。 |
| 夜店辐光 | legacyMutator | `nativeToggle` | Experimental | 旧 DLL Hook 对称；等待精确 manifest 与游戏内验证。 |
| Laser Hudiance (Sin) m.x.1.1 | legacyMutator | `nativeToggle` | Experimental | 精确哈希 `2D6ADA…763BA`；比 Nightclub 多 `WR` 与伤害 Hook，使用独立程序集身份并与 Nightclub 双向互斥。 |
| RNG Radiance 1.0.1.4 | legacyMutator | `rngRadiance` | Experimental | v12 精确代理接管内部开关与光球：对象池激活后立即把同一次随机值写入可见尺寸、伤害和追踪速度；回收前先从全局池登记摘除再销毁，离场兜底清扫所有已触碰实例；同时补清 HeroUpdateHook、屏蔽 F9。 |
| Forgotten Light | legacyMutator | `builtInLegacy` | Experimental | 当前只保留内置回退；停用会恢复对象池 Sword 的 speed/FloatAdd 与 Sword Wall 的 speed/easeType，外部版本待确认。 |
| Abskoth 1.0.0.0 | addon | `abskoth` | Experimental | 精确哈希；独享 Markoth preload，清理五类全局回调、延迟协程、Markoth Behaviour 与阶段状态；允许万神殿。 |
| Marmalade 1.0.0.0 | addon | `marmalade` | Experimental | 精确哈希；独享 Marmu preload，注入只落在当前场景 Attack Commands，离场移除 Hook 并清空静态 prefab；允许万神殿。上游每次火球生成都会实例化完整 Marmu 且没有数量上限，与 Any Radiance 2 等高频组合存在卡死/崩溃风险；菜单仅在名称前缀与已启用状态标示风险。 |
| Radiance Extras 1.0.0.0 | addon | `radianceExtras` | Experimental | 精确哈希及七个独享 preload；Markoth Shield 由私有 Markoth preload 的 FSM 引用派生，避免无效 `sharedassets314` 预加载。六项设置由可信桥直接写真实字段，离场清理 Action、DummyComponent、协程、生成对象和显式回调；允许万神殿。 |
| Biblically Accurate Lasers 1.1.0.0 | addon | `biblicalLasers` | Experimental | 精确哈希；MR 统一启停并清理眼/光环/Sprite/Texture/静态字典，普通战斗恢复六个 FSM，万神殿额外保护 Kill Hit/Final Impact；允许万神殿。 |

RNGRadiance 当前只支持 `D9E247…A9C19` 这一精确自用 DLL。其 `GetPreloadNames()` 声明了 Absolute Radiance，但 `Initialize` 完全不读取参数，因此 manifest 有意不克隆这份无用 preload。若以后重编译，仍需重新审计 Hook、共享 FSM 与光球回收路径，不能只替换哈希。

## Dumb Radiance 限伤机制记录

当前精确旧实现不做 MR 行为修补，只记录上游机制：

- 初始化时 `health_lock = hp - 50`，所以首个伤害窗口最多实际扣 50 HP。
- `Update` 每帧执行 `cycle++` 后 `cycle %= 900`；当 `cycle % 250 == 0` 时，下一窗口改为 `health_lock = hp - 20`。
- 只有当前 HP 低于 lock 且仍高于 FSM 的 `P2 Spike Waves` 阈值时才回填 HP；进入该阶段后不再由这段逻辑回填。
- 因为计数器在 900 取模，触发间隔实际按 `250 / 250 / 250 / 150` 帧循环，并不是永远严格每 250 帧。

这属于 Dumb Radiance 自身战斗设计，不应被 MR 的卸载审计误判为泄漏。若以后修改机制，需要另开精确哈希补丁而不是在通用适配器里改变伤害。

## 复制源码退出状态

旧复制实现已经全部移出仓库工作树，仅保留 `forgottenlight.cs`。所需公共 using 已改为宿主的 `GlobalUsings.cs`，不再依赖旧实现的 helper 文件。删除文件保存在本地 `BuildBackups/*-retired-copied-sources` 中，正式提交表现为删除；分析区中的上游源码/DLL 不受影响。

## 来源与致谢

- Any Radiance 1/2/3 系列现存仓库: <https://github.com/jngo102/AnyRadiance>
- Any Radiance 2 的 HK 1.5 移植: <https://github.com/EarlyHemisphere/HollowKnight.AnyRadiance2-1.5>
- Any Radiance Prime: <https://github.com/EarlyHemisphere/Any-Radiance-Prime>
- Ultimatum Radiance 原作: <https://github.com/AllisonFleischer/hollowknight-ultimatumradiance>
- Ultimatum Radiance 的 HK 1.5 分支: <https://github.com/EarlyHemisphere/hollowknight-ultimatumradiance>
- Dumb Radiance 作者来源页: <https://space.bilibili.com/379726654>
- Atomic / Iron Head Radiance：Lordette，来源讨论: <https://discord.com/channels/1057517144474144888/1074058236979843114>
- Supernova Radiance：radiantnova: <https://www.youtube.com/@radiantnova>
- Double Radiance: <https://github.com/ygsbzr/HollowKnight.DoubleRadiance>
- Omega Radiance: <https://github.com/Talezshadid/Omega-Radiance>
- Any Radiance 3: <https://github.com/jngo102/AnyRadiance>
- Quasar Radiance: <https://github.com/Talezshadid/Shattered-Quasar->
- PURITY: <https://github.com/Rotaelis/PURITY>
- Sunset Radiance: <https://github.com/Rotaelis/SunSet-Rad>
- AuraRad: <https://github.com/OsHK00/AuraRad>
- Immortal Light: <https://github.com/MCXGK3/ImmortalLight>
- Marmalade: <https://github.com/TheMathGeek314/Marmalade>
- RadianceExtras: <https://github.com/Zickles/RadianceExtras>
- Abskoth: <https://github.com/AngelSassin/Abskoth>
- Biblically Accurate Lasers: <https://github.com/thegodfriend/BiblicallyAccurateLasers>
- Forgotten Light（Challenge Mode 内嵌特例）: <https://github.com/Hoo-Knows/HollowKnight.ChallengeMode/blob/master/ChallengeMode/Modifiers/ForgottenLightU.cs>
- Nightclub / Laser Hudiance：MCXGK3 / ElderFu: <https://github.com/MCXGK3/ElderFu>
- Uradiance：MCXGK3 / HollowKnight-rogue: <https://github.com/MCXGK3/HollowKnight-rogue/tree/main/ModBosses/URadiance>
- RNG Radiance：xieedechunniunai，本地自用 DLL。
- RadianceSkin: <https://github.com/MCXGK3/RadianceSkin>

完整的哈希匹配下载表以发行版 `ManyRadiances/ReadMe.md` 为准；只有致谢链接而没有匹配 Release 的旧模块仍需用户自备精确 DLL。
