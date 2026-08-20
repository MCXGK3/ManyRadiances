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

菜单只修改 Pending Loadout。进入 `GG_Radiance` 的 `BeforeSceneLoadHook` 依次激活“基础替换、旧 Mutator、攻击扩展、视觉扩展”，确保第三方 Hook 能收到 Boss FSM 的 `OnEnable/Start`。直接从 `GG_Radiance` 重载同一场战斗时没有安全场景证据，因此不会切换。

离开 `GG_Radiance` 后等待一帧，再逆序执行：阻断回调、停协程/Behaviour、调用 Unload、补充清理、销毁 owned DDOL、恢复静态快照、释放 AssetBundle、静置 preload、泄漏审计。审计失败会锁定运行时。首版检测到 `BossSequenceController.IsInSequence` 时不激活模块。

字段级追踪采用“基线、模块最后写入值、当前值”三方比较。只有当前值仍等于模块最后写入值时才回滚基线；一旦检测到外部后写，外部状态会被保留。Aura 的剑雨会直接写对象池 Sword/Nail 的 `Rigidbody2D.gravityScale = 0` 并反向放大速度，Normalizer v6 会拦截这两种 setter，停用时恢复仍由 Aura 持有的状态。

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

为保证首版五门始终原版，宿主不会从嵌套 `Modules` 执行 `RestartRequired` DLL：这类条目只用于诊断和阻止误热切换。若必须使用，只能把它作为普通 Mod 恢复到 Modding API 目录并重启游戏，且不能与 ManyRadiances 的同类模块同时启用。未来只有在能门控 `BossSequence` 后才会考虑启动期托管。

支持等级与精确 DLL 哈希绑定。更换版本后必须重新分析和验收，不能只改 manifest 哈希。
