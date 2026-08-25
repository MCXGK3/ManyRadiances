# 外部模块运行时架构

## 安全边界

启动扫描阶段只使用 JSON 与 Mono.Cecil 元数据。路径必须是模块目录内的直接 DLL；SHA-256、程序集版本、Entry 类型、公开无参构造、基类、适配器能力和公共依赖全部通过后，才允许构造第三方 Entry。JSON 只能选择 ManyRadiances 编译期内置的适配器，不能指定任意类型或脚本。

原始 DLL 只读。非强名称程序集在 `Cache/<id>/<sha256>` 生成唯一身份副本，并把 DDOL、协程、AssetBundle、受保护的外部对象销毁、关键 PlayerData 与 Rigidbody2D 写入改写到宿主追踪代理。强名称程序集不改写，只能使用不可热切换等级；身份冲突时拒绝加载。

## 生命周期

```text
Discovered -> LoadedInactive -> Prepared -> PendingActivation -> Active
                                  ^                              |
                                  |                              v
                             LoadedInactive <- PendingDeactivation

任何清理或审计失败 -> Dirty（进程内终态）
无法行为卸载       -> RestartRequired
```

模块 Entry 只实例化一次。Mod 基类永久注册的保存回调属于受控常驻项，不能通过重复构造累积。首次激活传入模块独享 preload 克隆；再次激活默认传 `null`。模块设置文件在 Entry 构造前放入缓存程序集旁，以隔离同名 Entry 的 `GlobalSettings.json`。

## 场景协议

菜单只修改唯一配置的 Pending 副本。进入 `GG_Radiance` 的 `BeforeSceneLoadHook` 依次激活“基础替换、旧 Mutator、攻击扩展、视觉扩展”，确保第三方 Hook 能收到 Boss FSM 的 `OnEnable/Start`。直接从 `GG_Radiance` 重载同一场战斗时没有安全场景证据，因此不会切换。

宿主总开关也使用同一安全边界。战斗中关闭只产生待应用状态；离场完成逆序清理后才释放外观仲裁和雕像预览。若 RadianceSkin 独立启用，宿主关闭时会把其原始 Hook 交还给 RadianceSkin。重新启用后，已保存的模块组合仍会在下一次安全进入时生效。

离开 `GG_Radiance` 后等待一帧，再逆序执行：阻断回调、停协程/Behaviour、调用 Unload、补充清理、销毁 owned DDOL、恢复静态快照、释放 AssetBundle、静置 preload、泄漏审计。审计失败会锁定运行时。

`BossSequenceController.IsInSequence` 中只有用户开启“在万神殿启用”后才激活模块。`PantheonSafetyGate` 会在任何 Entry 初始化前检查完整有序组合：只要一个未来模块未声明 `supportsBossSequence=true`，整套模块回退原版并记录阻止列表，不会部分加载。当前 24 个精确已知外部模块与 Forgotten Light 均已开放。

五门激活完成后，`PantheonCompletionGuard` 最后安装 `PlayMakerFSM.OnEnable/Start` 包装器。它在第三方 Hook 运行前保存当前场景的原版结算状态，运行后只恢复 `Absolute Radiance/Control` 的终局状态和 `Boss_Scene_Controller/Dream Return`；并在场景启动后的三帧内补抓延迟初始化。攻击、阶段、Hero、PlayerData 和 DEBUG Mod 状态都不在此守卫范围。BAL 的模块级守卫仍负责清理其激光环，宿主级守卫负责统一保留 `EndGGBossScene` 链路。

已知模块中 Any 3/Quasar 使用 MR 自有场景注入，不读取它们原来的五门菜单开关；Immortal Light 的精确版本则在五门激活期间临时设置上游 `setting.inPantheon=true`，离开战斗后恢复原值，避免污染第三方设置文件。

外观仲裁在模块 Hook 安装后把宿主捕获/应用 Hook 重新排到末端：先保存当前场景干净视觉，允许攻击模块初始化，再按 Boss Module、RadianceSkin 或 Vanilla 写入。恢复同样比较“当前值是否仍等于宿主最后写入值”，避免覆盖 Debug Mod 或其他 Mod 的后写。

字段级追踪采用“基线、模块最后写入值、当前值”三方比较。只有当前值仍等于模块最后写入值时才回滚基线；一旦检测到外部后写，外部状态会被保留。Aura 的剑雨会直接写对象池 Sword/Nail 的 `Rigidbody2D.gravityScale = 0` 并反向放大速度，Normalizer v12 会拦截这两种 setter，停用时恢复仍由 Aura 持有的状态。v12 还只针对精确 Ultimatum 1.5 哈希，把发布 DLL 遗留的 9 个 `ModCommon.Util.FsmutilExt` 调用改到同签名的 `SFCore.Utils.FsmUtil`，并移除缓存副本中的 ModCommon 引用。

RNGRadiance 的精确版本原本在 `ObjectPool.Spawn` 已激活光球、`Init` 已运行后才改 `Init/SetScale`，因此可见尺寸可能沿用上一次池值，而 Chase 动作读取本次速度。v12 用宿主动作在 `Spawn Fireball` 发出 `FIRE` 前直接同步 Transform、伤害与后续 Chase 参数；每个被修改的光球会在回收前从 `spawnedObjects/pooledObjects` 摘除并销毁，模块停用时还会按实例引用兜底清扫，不会清空或重置其他模组未触碰的原版光球。

清理选择器采用受限格式，不执行表达式：

- `restoreFsmSnapshots`: `HeroController::<fsm>::<state>` 或 `GameObject::<name>::<fsm>::<state>`。
- `restoreInstanceFields`: `PlayerData::<field>`、`HeroController::<field>`、`GameManager::<field>`、`GameCameras::<field>` 或 `CameraMain::<field>`。
- `resetStaticFields`: 模块主程序集内的 `Namespace.Type::Field`。
- `destroyDdolSelectors`: DDOL 根对象的精确名称。
- `removeComponentTypes`: 模块程序集内组件的完整类型名。

FSM 快照恢复原 Actions/Transitions 数组，并浅恢复每个 action/transition 的实例字段。无法由这些受限选择器可靠表达的改动不能标为 `StableHotSwitch`，必须新增专用适配器或降级为 `RestartRequired`。

## 稳定等级

- `StableHotSwitch`：真实 DLL 已完成重复循环，审计无残留。
- `Experimental`：结构允许场景边界切换，但尚未通过完整游戏内循环或仍需观察。
- `RestartRequired`：存在强名称、不可逆修改、未知 DDOL/Hook 或缺少可信清理路径。

宿主不会从嵌套 `Modules` 执行 `RestartRequired` DLL：这类条目只用于诊断和阻止误热切换。若必须使用，只能把它作为普通 Mod 恢复到 Modding API 目录并重启游戏，且不能与 ManyRadiances 的同类模块同时启用。万神殿能力与热切换能力分别声明；精确已知版本由宿主升级能力，未知新版本仍必须显式通过 `supportsBossSequence` 门控。

支持等级与精确 DLL 哈希绑定。更换版本后必须重新分析和验收，不能只改 manifest 哈希。
