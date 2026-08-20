# ManyRadiances 当前实现与后续路线

## 应用层工作方式

ManyRadiances 是唯一由 Modding API 正常加载的宿主。第三方辐光 DLL 放在 `Managed/Mods/ManyRadiances/Modules/<id>/`，不会被 Modding API 递归发现；宿主在启动时读取 `module.json`，校验哈希、版本、Entry、依赖和冲突后再决定是否允许加载。

玩家在中英文菜单中管理命名 Loadout。战斗内修改只写入 Pending；必须先离开 `GG_Radiance` 并经过一次安全场景，下一次进入时才应用。大型替换最多一个，Mutator 与 Addon 只有 manifest 明确兼容时才能叠加。直接死亡重试不换组合，五门等 BossSequence 始终使用原版。

可热切换指“行为卸载”，不是 CLR 程序集卸载。第一次载入过的 DLL 会留在进程内，但它的 Hook、协程、Behaviour、DDOL、AssetBundle、静态 Unity 引用及声明的全局状态必须被停止或恢复。审计失败会进入 Dirty，阻止继续切换并要求重启。

## 代码架构

- `ModuleCatalog` 与 `DependencyResolver`：只读扫描 manifest/Cecil 元数据，严格校验路径、SHA-256、公共依赖及 Modding API 重复加载。
- `AssemblyNormalizer`：把每个 DLL 缓存成唯一程序集身份，并注入受信追踪代理；原 DLL 不修改。
- `PreloadBroker`：合并启动 preload 请求，保存干净基线，并向每个模块提供独立克隆。
- `ModuleHost` 与适配器：Entry 每模块只实例化一次；通用 Native/反射/场景适配器之外，为具体 DLL 提供精确哈希绑定的专用适配。
- `ConflictResolver` 与 `SwitchCoordinator`：决定顺序、安全场景边界、失败回滚、Pending/Active/Dirty 状态。
- `ModuleLifetimeScope`：归集 DDOL、协程、Behaviour、AssetBundle、静态字段、FSM/实例快照和字段级写入所有权。
- `LeakAuditor`：停用后检查模块 Behaviour、未知 DDOL、清理失败和关键 Hero/HUD 对象。
- `ModuleMenuBridge`、`RadianceStatueController` 与 `RuntimeLog`：提供中英文 Loadout/模块/设置/诊断页面、可选模块模式、工坊即时预览，以及按进程创建、按日期命名并限流的独立日志。

Normalizer 当前会追踪或保护：`DontDestroyOnLoad`、`StartCoroutine`、AssetBundle 加载、`PlayerData.isInvincible`、危险重生点、`Rigidbody2D.gravityScale/velocity`、外部持久对象的 `Object.Destroy`，以及 Hero 的 `FSM CANCEL`。恢复采用所有权比较，不主动撤销 Debug Mod 或其他系统之后写入的状态。

## 当前可用功能

- 外部模块 manifest 加 Forgotten Light 内置回退可被发现和展示；配置 schema v4 会保存每个 Loadout 的模块模式。
- Omega、Aura、Any 3、Quasar、Uradiance、Double、旧版 Deferred Finder 等已有专用适配路径。
- Any 3/Quasar 由宿主统一接管雕像文字和 `GG_Radiance` 注入，屏蔽其存档/五门入口，并保护终局 HUD、Hero、音源、Tele Out 和场景对象池。
- Aura 会清除 InfiniteDash、DDOL 控制器、精灵/材质/相机状态；0.3.4 新增其剑雨 Rigidbody2D 对象池污染恢复。
- PURITY 0.0.3.0 与 Sunset 0.0.1.0 已按本地精确 DLL 接入。菜单循环 `普通 → 困难 → 关闭`；v9 宿主不运行它们原有的 HeroUpdate/场景/读档/雕像梦钉 Hook，以 scene handle 隔离背景、Gate、相机与音乐。PURITY 的 13 个嵌入资源和 BGM 在归一化后保持完整，雕像预览从源 DLL 即时读取两张 Halo 图且不改逻辑字段。
- Forgotten Light 内置回退会恢复 Sword/Sword Wall 的 FSM action 参数。
- Any 1/2/Prime、Atomic、Supernova 使用 Deferred Finder 补装，Dumb、Ultimatum、Nightclub、Laser Hudiance (Sin)、Iron Head、Immortal Light 使用原生场景边界路径；Sin 与 Nightclub 独立归一化且双向互斥，它们仍处于 Experimental。
- DLL、哈希或前置无效只禁用对应模块；基础替换失败回退原版。

目前没有模块达到 `StableHotSwitch`：`Experimental` 表示代码路径可运行，但仍缺完整的 10/20 轮游戏内循环验收。

## 待兼容模块与建议方案

### 大型替换

- `PURITY`、`Sunset Radiance`：精确旧 DLL 已进入 Experimental，场景生命周期隔离已完成；下一阶段按清单实机验收普通/困难各 10 轮、胜负离场、PURITY 音频/材质与双方对象池。任何未知哈希仍拒绝套用该适配器。
- `Any 3`、`Quasar`：已接入但仍需重点验收胜利、死亡、暂停菜单、Soul Orb/HUD 与连续切换。通过后再提升稳定等级。
- `Omega`、`Aura`、`Uradiance`：已接入；分别继续验证 Finder 重装、材质/对象池、独享 preload 与 DDOL `slash_go`。

### Addon

- `Abskoth`、`Radiance Extras`、`Biblically Accurate Lasers`：先做 Cecil/源码审计，列出 Hook、preload、AssetBundle、共享 prefab 和对象池写入。若 Hook 能对称解除，可用 Native/Reflective 适配器加少量快照；否则为精确版本写 LegacyShim。它们通常比大型替换更适合先做。
- `Marmalade`：直接替换 FSM action，必须为共享或持久 FSM 建立补丁账本/深快照；若改动只落在当前 Boss 场景对象，可降为 SceneScoped，无法证明时继续保持 RestartRequired。

### 旧版模块

- Any 1/2/Prime、Atomic、Supernova、Ultimatum、Dumb、Nightclub、Laser Sin、Iron Head、Immortal Light、Double 都需要逐个完成 Vanilla -> A -> Vanilla -> B 循环。Any 2/Supernova 重点检查 Sprite/材质缓存；Dumb 检查 Hero FSM及文档所记 50/20 HP 窗口；Laser Sin 停用后检查 `HealthManager.TakeDamage` 与 `ElderFu.Radiance`；所有剑、光球和激光模块检查对象池字段残留。
- Forgotten Light 暂无已确认外部 DLL，仍使用唯一保留的源码回退。只有找到精确原 DLL并通过外部适配循环后，才能删除该实现。
- 其他复制源码已移除；今后的兼容工作只能通过外部 DLL、manifest 与受信适配器完成。

## 固定限制与远期事项

- RNGRadiance 不在本阶段范围。
- 只支持神居单 Boss；五门保持原版。
- 模块和 preload 只在启动扫描，新增/替换 DLL 需要重启。
- 强名称或无法可靠恢复的精确 DLL 保持 RestartRequired。
- 后续应增加真实 DLL 的本地集成矩阵、每模块补丁清单、对象/Hook/内存循环计数，并在逐项达标后再移除内置复制源码。
