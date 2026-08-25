# ManyRadiances 当前实现与后续路线

## 应用层工作方式

ManyRadiances 是唯一由 Modding API 正常加载的宿主。第三方辐光 DLL 放在 `Managed/Mods/ManyRadiances/Modules/<id>/`，不会被 Modding API 递归发现；宿主在启动时读取 `module.json`，校验哈希、版本、Entry、依赖和冲突后再决定是否允许加载。

玩家在中英文菜单中直接管理唯一模块组合和宿主总开关。战斗内修改只写入 Pending；必须先离开 `GG_Radiance` 并经过一次安全场景，下一次进入时才应用。大型替换最多一个，Mutator 与 Addon 只有 manifest 明确兼容时才能叠加。直接死亡重试不换组合。万神殿默认原版；显式启用后允许全部精确已知模块，并保护原版结算，不会部分加载未来未声明兼容的模块。

可热切换指“行为卸载”，不是 CLR 程序集卸载。第一次载入过的 DLL 会留在进程内，但它的 Hook、协程、Behaviour、DDOL、AssetBundle、静态 Unity 引用及声明的全局状态必须被停止或恢复。审计失败会进入 Dirty，阻止继续切换并要求重启。

## 代码架构

- `ModuleCatalog` 与 `DependencyResolver`：只读扫描 manifest/Cecil 元数据，严格校验路径、SHA-256、公共依赖及 Modding API 重复加载。
- `AssemblyNormalizer`：把每个 DLL 缓存成唯一程序集身份，并注入受信追踪代理；原 DLL 不修改。
- `PreloadBroker`：合并启动 preload 请求，保存干净基线，并向每个模块提供独立克隆。
- `ModuleHost` 与适配器：Entry 每模块只实例化一次；通用 Native/反射/场景适配器之外，为具体 DLL 提供精确哈希绑定的专用适配。
- `ConflictResolver`、`PantheonSafetyGate`、`PantheonCompletionGuard` 与 `SwitchCoordinator`：决定顺序、安全场景边界、万神殿全组合门控、原版终局状态保护、失败回滚、Pending/Active/Dirty 状态。
- `ModuleLifetimeScope`：归集 DDOL、协程、Behaviour、AssetBundle、静态字段、FSM/实例快照和字段级写入所有权。
- `LeakAuditor`：停用后检查模块 Behaviour、未知 DDOL、清理失败和关键 Hero/HUD 对象。
- `ModuleMenuBridge`、`RadianceStatueController` 与 `RuntimeLog`：提供中英文常规/模块/设置/诊断页面、可选模块模式、工坊即时预览，以及按进程创建、按日期命名并限流的独立日志。
- `RadianceAppearanceArbiter` 与 `RadianceVisualSession`：对通过结构能力检测的 RadianceSkin 版本进行回调仲裁，并按所有权恢复辐光本体、光环、平台、攻击粒子、对象池视觉与雕像；音乐、竞技场、文本和终局流程不在其写入范围。

Normalizer 当前会追踪或保护：`DontDestroyOnLoad`、`StartCoroutine`、AssetBundle 加载、`PlayerData.isInvincible`、危险重生点、`Rigidbody2D.gravityScale/velocity`、外部持久对象的 `Object.Destroy`，以及 Hero 的 `FSM CANCEL`。恢复采用所有权比较，不主动撤销 Debug Mod 或其他系统之后写入的状态。

## 当前可用功能

- 外部模块 manifest 加 Forgotten Light 内置回退可被发现和展示；配置 schema v6 保存唯一的 Applied/Pending 组合、宿主总开关、万神殿开关和外观来源，旧命名配置只保留一版只读迁移备份。
- Omega、Aura、Any 3、Quasar、Uradiance、Double、旧版 Deferred Finder 等已有专用适配路径。
- Any 3/Quasar 由宿主统一接管雕像文字和 `GG_Radiance` 注入，屏蔽其存档/独立场景入口，并在普通神居与五门保护终局 HUD、Hero、音源、Tele Out 和场景对象池。
- Aura 会清除 InfiniteDash、DDOL 控制器、精灵/材质/相机状态；0.3.4 新增其剑雨 Rigidbody2D 对象池污染恢复。
- PURITY 0.0.3.0 与 Sunset 0.0.1.0 已按本地精确 DLL 接入。菜单循环 `普通 → 困难 → 关闭`；v12 宿主不运行它们原有的 HeroUpdate/场景/读档/雕像梦钉 Hook，以 scene handle 隔离背景、Gate、相机与音乐。PURITY 的 13 个嵌入资源和 BGM 在归一化后保持完整，雕像预览从源 DLL 即时读取两张 Halo 图且不改逻辑字段。
- 全部 24 个精确已知外部模块及内置 Forgotten Light 已声明 `supportsBossSequence=true`；Abskoth、Marmalade、Radiance Extras、Biblically Accurate Lasers 仍按固定顺序叠加。
- RadianceSkin 已测试版本 `1.0.0.0 / 8D471261…C19020` 显示稳定支持；未知哈希只要 Entry、字段、设置和 Hook 签名兼容，也可作为未测试兼容外观来源。结构不兼容时回退 Boss Module 并记录具体缺失项。
- Forgotten Light 内置回退会恢复 Sword/Sword Wall 的 FSM action 参数。
- Any 1/2/Prime、Atomic、Supernova 使用 Deferred Finder 补装；Dumb、Nightclub、Sin m.x.1.1、Iron Head、Immortal Light 使用原生场景边界路径。Ultimatum 改为 HK 1.5 Release 并由 v12 移除运行时 ModCommon 依赖。RNGRadiance 由专用适配器补清 HeroUpdateHook、屏蔽 F9 调试传送、同步当前光球的尺寸/速度并销毁所有已触碰的池实例。它们仍处于 Experimental。
- DLL、哈希或前置无效只禁用对应模块；基础替换失败回退原版。

目前没有模块达到 `StableHotSwitch`：`Experimental` 表示代码路径可运行，但仍缺完整的 10/20 轮游戏内循环验收。

## 待兼容模块与建议方案

### 大型替换

- `PURITY`、`Sunset Radiance`：精确旧 DLL 已进入 Experimental，场景生命周期隔离已完成；下一阶段按清单实机验收普通/困难各 10 轮、胜负离场、PURITY 音频/材质与双方对象池。任何未知哈希仍拒绝套用该适配器。
- `Any 3`、`Quasar`：已接入但仍需重点验收胜利、死亡、暂停菜单、Soul Orb/HUD 与连续切换。通过后再提升稳定等级。
- `Omega`、`Aura`、`Uradiance`：已接入；分别继续验证 Finder 重装、材质/对象池、独享 preload 与 DDOL `slash_go`。

### Addon

- `Abskoth`、`Marmalade`、`Radiance Extras`、`Biblically Accurate Lasers` 的代码适配与真实 DLL 归一化测试已经完成；剩余工作是分别 10 轮、四者叠加、死亡重试、胜利结算及五门最终辐光实机验收。其余大型替换和旧 Mutator 也已开放五门，但在逐个胜利验收前继续标记 Experimental。
- BAL 重点观察五门 `Kill Hit/Final Impact`、HUD、绑定/无伤和 DreamReturn；Radiance Extras 重点观察 2/4 把剑、2/4/6 个 Watcher 设置跨重启保存；Abskoth 检查延迟 Markoth 协程；Marmalade 检查重复 OnEnable 后 Spawn Fireball 始终只有一份自定义 Action。

### 旧版模块

- Any 1/2/Prime、Atomic、Supernova、Ultimatum、Dumb、Nightclub、Laser Sin、RNG Radiance、Iron Head、Immortal Light、Double 都需要逐个完成 Vanilla -> A -> Vanilla -> B 循环。Any 2/Supernova 重点检查 Sprite/材质缓存；Dumb 检查 Hero FSM及文档所记 50/20 HP 窗口；Laser Sin 停用后检查 `HealthManager.TakeDamage` 与 `ElderFu.Radiance`；RNG 重点检查连续光球不回池、F9 无宿主副作用及停用后 `any1` 不残留；所有剑、光球和激光模块检查对象池字段残留。
- Forgotten Light 暂无已确认外部 DLL，仍使用唯一保留的源码回退。只有找到精确原 DLL并通过外部适配循环后，才能删除该实现。
- 其他复制源码已移除；今后的兼容工作只能通过外部 DLL、manifest 与受信适配器完成。

## 固定限制与远期事项

- RNGRadiance 只绑定当前自用 `1.0.1.4 / D9E247…A9C19`；未来重编译版本仍按新 DLL 重新审计。
- 五门支持目前覆盖全部精确已知模块；未来新 DLL 或未知哈希仍需新增精确 manifest/适配审计，不能仅靠改 ID 绕过门控。
- 模块和 preload 只在启动扫描，新增/替换 DLL 需要重启。
- 强名称或无法可靠恢复的精确 DLL 保持 RestartRequired。
- 自动化矩阵通过后，后续重点转为五门胜利流程、对象/Hook/内存循环计数与逐模块稳定等级升级。
