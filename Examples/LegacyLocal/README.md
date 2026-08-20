# Legacy local manifests

这些 manifest 与用户本机旧二进制的精确 SHA-256 绑定，只保存兼容性元数据，不包含 DLL，也不表示 ManyRadiances 获得了重新分发权。

来源无法确认的项目不填写 `sourceUrl` 或作者，不能据此推断版权归属。使用者应自行确认其二进制来源和许可。所有条目仍为 `Experimental`；Uradiance 虽已有专用 DDOL/preload 适配器，也必须完成游戏内循环后才能升级。

手动接入步骤、哈希计算、Entry/依赖/冲突/清理字段说明见 [`docs/manual-module-onboarding.md`](../../docs/manual-module-onboarding.md)。Laser Hudiance (Sin) 与 Nightclub 虽共享 Entry，但行为和哈希不同，必须使用各自目录与 manifest。
