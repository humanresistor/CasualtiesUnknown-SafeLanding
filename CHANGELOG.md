# Changelog

## 0.2.1
- `VerboseLog` 默认改为 false：落点计算细节、联机落点请求、陷阱挪动、每层不干预提示等都不再输出
- 只保留加载信息与真正的错误（接管失败、异常）

## 0.2.0
- 联机兼容（**未实测**）：接管 Together 的落点函数 `Util.PlaceBody_FindSpawnLocation`，仅在权威端生效
- 联机时按 `MinSeparation`（默认 3 格）对玩家做水平错开
- 第 0 / 10 / 11 层不再干预落点（地表、上升层、结局层）
- 新增 `MaxVerticalShift`（默认 8 格）与落地校验，修复候选点被挪到上层/下层洞穴的问题
- 新增自动驾驶测试模式（`Testing/AutoTest`），自动过 9 层并输出报告

## 0.1.0
- 首个可测版本：flood fill 空间判定、换列搜索、威胁排除、近战陷阱挪开、日志
