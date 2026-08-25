# ManyRadiances

ManyRadiances 正在从“复制多份辐光源码”迁移为外部 DLL 的场景边界运行时。程序集会常驻 CLR，但 Hook、Behaviour、协程、DDOL、静态 Unity 引用和模块声明的全局状态必须在离开 `GG_Radiance` 后完成行为卸载。

## 当前实现

- 启动时只扫描 `Modules/<id>/module.json`，不执行第三方代码。
- 严格校验 schema、直接文件路径、SHA-256、程序集版本、Entry 元数据、依赖与受信适配器。
- 使用 Mono.Cecil 把程序集身份缓存为 `ManyRadiances.Module.<id>.<hash8>`，原 DLL 永不修改。
- 归一化时注入 `DontDestroyOnLoad` 所有权追踪，并用激活前后 DDOL 快照补充检测。
- 每个模块只构造一个 Entry；首次传入独享 preload 克隆，再次启用默认 `Initialize(null)`。
- 支持通用生命周期适配器，以及精确行为绑定的 Double、Deferred Finder、Omega、Uradiance、Aura、RNGRadiance、Any 3/Quasar、PURITY/Sunset、Abskoth、Marmalade、Radiance Extras 与 Biblically Accurate Lasers 专用适配器；Laser Hudiance (Sin) 以独立模块接入并与 Nightclub 互斥。
- 菜单只保留一个当前/待生效组合；运行时严格校验大型替换互斥、两两冲突、默认角色不兼容和确定性加载顺序。
- “启用 ManyRadiances”是宿主总开关；关闭请求只在安全场景应用，并会停用模块、外观仲裁和雕像预览，但保留玩家已经选择的模块组合。
- 若 Modding API 已直接加载已知辐光 DLL，宿主会锁定内部切换并要求先禁用外部副本后重启。
- 战斗内修改只进入 Pending；离开并观察到安全场景后，下一次进入 `GG_Radiance` 才应用。
- 宿主本身不实现 Modding API 的即时 `ITogglableMod`；总开关由内部协调器按场景边界处理，因此战斗中关闭不会半途拆除 Hook。
- 直接死亡重试保留当前组合；“在万神殿启用”关闭时保持原版。开启后，全部 24 个精确已知外部模块及内置 Forgotten Light 均可进入五门；未来未声明 `supportsBossSequence=true` 的新模块仍会让整套组合回退原版。
- 五门由宿主在所有模块 Hook 之后保护 `Final Impact`、`Kill Hit`、`Final Explode`、`Ending Scene`、`EndGGBossScene` 等原版结算边界；攻击 FSM 与玩家/DEBUG 状态不在保护范围内。
- 外观来源可选 Boss Module、RadianceSkin 或 Vanilla。RadianceSkin 通过 Entry、字段、设置和 Hook 签名做能力检测；已测试哈希显示稳定支持，未知哈希在结构兼容时以未测试兼容模式启用。范围限制为辐光本体、光环、平台、攻击粒子和雕像，不接管音乐、背景、文本及结算 FSM。
- 停用后执行泄漏审计；失败进入 `Dirty` 并锁定至重启。
- 对会原地替换 Absolute Radiance 共享 tk2d 材质贴图的模块，在 Boss FSM 启用前保存材质并在停用时恢复。
- Unity 外部异常按来源与首行限流：保留第一条完整堆栈，重复项在刷新/退出时汇总计数。
- Any Radiance 3 与 Quasar 使用精确哈希绑定的受限宿主：第三方存档、雕像和独立场景管理 Hook 被移除，普通神居与五门的进场注入、雕像文字及结算保护由 ManyRadiances 统一管理。
- Any 3/Quasar 的场景守卫会补齐上游缺失的 `Final Hit` 音效键，并在离场前恢复 HUD、Hero 控制、共享 `Tele Out` 动画片段及场景专属 ObjectPool，终局卡死超过 18 秒时执行保底结算。
- ObjectPool 清理通过非泛型 `IDictionaryEnumerator` 快照安全处理游戏的泛型字典；场景加载较晚产生的游戏本体 Hero 特效不会再被归入模块未知 DDOL。
- 归一化模块对 `PlayerData.isInvincible` 与 `SetHazardRespawn` 的写入会经过所有权代理：仅在当前值仍是模块最后写入值时回滚；DebugMod 或其他系统后写入的状态会被保留，DebugMod 的无敌开关也会被显式识别。
- 归一化模块的 `Object.Destroy` 与 Hero `FSM CANCEL` 会经过持久对象保护：禁止旧模块误删 Hero、HUD、GameManager 等外部根对象，并阻止 Any 3/Quasar 终局取消全部 Hero FSM；停用审计会验证 Soul Orb 与 HeroAudioController 音源仍然存活。
- 归一化模块对 `Rigidbody2D.gravityScale` 与 `velocity` 的写入会按对象记录：停用时只恢复仍等于该模块最后写入值的字段，既清除 Aura 剑雨留在对象池中的零重力/反向加速，也不覆盖物理系统、Debug Mod 或其他 Mod 后续写入的状态。
- 对精确已知 SHA-256 的旧版 Any 3、Quasar、Aura 以及四个新 Addon manifest，宿主会在内存中安全升级旧配置；Normalizer v12 会自动废弃旧缓存，并把 Ultimatum 1.5 的 9 处遗留 ModCommon FSM 调用改到已安装的 SFCore。
- RNGRadiance 由专用适配器强制管理内部开关；其遗漏的 `HeroUpdateHook` 会被补充解除，自带 F9 调试传送不会进入宿主运行时。v12 在光球从全局池激活后的同一 FSM 帧直接同步本次尺寸、伤害与速度，并在回收前摘除、销毁该实例，避免尺寸/速度错配及停用后的对象池污染。
- PURITY 与 Sunset 由宿主保存 `关闭/普通/困难` 三态；模块菜单从关闭开始依次切换为普通、困难、关闭。工坊雕像的中英文名称、描述、颜色会立即更新，PURITY 光环直接从精确 DLL 读取，不复制进宿主。
- 内置 Forgotten Light 会保存并恢复对象池 Sword/Sword Wall 的原始 FSM action 参数。
- 原有复制实现已退出编译与仓库工作树；仅保留 `forgottenlight.cs` 及其专用对象池回滚。

Iron Head 和 Double Radiance 的精确 manifest 已作为首批样例提交，但仍标记为 `Experimental`；升级到 `StableHotSwitch` 前必须完成游戏内循环验收。

## 运行目录

```text
Managed/Mods/ManyRadiances/
├── ManyRadiances.dll
├── Modules/
│   └── <module-id>/
│       ├── module.json
│       ├── <original-module>.dll
│       └── Settings/
└── Cache/
    └── <module-id>/<source-sha256>/<normalized-module>.dll
```

Modding API 只扫描 `Mods/<目录>` 下的直接 DLL，因此 `Modules` 与 `Cache` 内的 DLL 不会被它抢先加载。不要把 Satchel、Vasi、SFCore、WavLib 或 ModCommon 的副本放进模块目录。

完整字段见 [`docs/module.schema.json`](docs/module.schema.json)，24 份发行 manifest 位于 [`Examples`](Examples)。正式 ZIP 会把它们整理到 `Modules/<module-id>/module.json`，并附带 schema、玩家 README 与第三方许可声明；第三方 DLL、缓存、设置和日志不会进入发行包。

精确下载、作者致谢、目前仍待确认的旧二进制来源，以及 Forgotten Light 的内嵌说明见发行版 [`ManyRadiances/ReadMe.md`](ManyRadiances/ReadMe.md)。

## 本地构建

1. 复制 `LocalBuildProperties.props.example` 为 `LocalBuildProperties.props`。
2. 修改本机 Hollow Knight `Managed`、Satchel 和 WavLib 路径。
3. 执行 `dotnet test ManyRadiances.sln -c Debug`。

本机属性文件、运行时模块、缓存、第三方设置与构建产物均被 Git 忽略。只有显式把 `DeployMod` 设为 `true` 时，构建才复制进游戏目录。

## 尚需游戏内验收

自动测试覆盖 manifest、安全路径、哈希、归一化、DDOL 注入、冲突、顺序、状态机、万神殿结算保护、整体开关、外观选择和 v4→v6 设置迁移。Unity/Modding API 的真实 Hook、对象和内存循环仍只能在游戏进程内验证；在完成计划中的 10/20 轮循环前，不应把任何外部模块标记为稳定。

当前实现、使用方式和剩余适配路线见 [`docs/current-status-roadmap.md`](docs/current-status-roadmap.md)。
