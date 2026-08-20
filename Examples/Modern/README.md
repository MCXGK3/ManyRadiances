# Modern module manifests

这些 manifest 记录程序集身份冲突研究所用的精确 DLL。Omega、Any 3 和 Quasar 目前均为 `Experimental` 候选。Any 3/Quasar 不直接信任其不完整的 Unload，而由 `any3Restricted` 移除第三方存档/雕像回调并接管场景注入、音乐和状态恢复。

三个原始 DLL 都声明 `AnyRadiance, Version=1.0.0.0`。本地集成测试确认 Mono.Cecil 缓存会产生三个不同的 `ManyRadiances.Module.<id>.<hash8>` 身份，原文件保持不变；Any 3/Quasar 的行为卸载仍需游戏内循环验收后才能升级为稳定。
