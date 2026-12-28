# 更新日志

## [v1.0.1](https://github.com/xmzd-dev/ai-task-lamp/releases/tag/v1.0.1) · 2026-12-28

### 托盘图标与实时灯效同步

以前，任务执行和等待确认时，托盘图标都显示常亮的黄灯。现在，即使窗口已收起，你也能从任务栏右下角看出什么时候需要操作。

| 任务状态 | 托盘图标 |
| --- | --- |
| 工作中 | 黄灯闪烁，亮、灭各 0.5 秒 |
| 等待确认 | 黄灯常亮 |
| 执行出错 | 红灯闪烁，亮、灭各 0.5 秒 |
| 全部完成 | 绿灯常亮，默认 6 秒后熄灭 |
| 一项完成，其他任务仍在执行或等待确认 | 绿黄交替，每种颜色各亮 0.5 秒 |
| 一项完成，另有任务出错 | 绿红交替，每种颜色各亮 0.5 秒 |
| 空闲、全部熄灯或设备断开 | 图标变暗，仍可双击打开窗口 |

托盘和窗口共用同一次串口输出。完成提示结束后，两处都会恢复当前任务的灯效。原有提醒时长、蜂鸣规则和快捷键保持不变。

### 从 v1.0.0 升级

1. 下载 [Windows x64 安装包](https://github.com/xmzd-dev/ai-task-lamp/releases/download/v1.0.1/AI-Lamp-Setup.exe) 和 [SHA-256 校验文件](https://github.com/xmzd-dev/ai-task-lamp/releases/download/v1.0.1/AI-Lamp-Setup.exe.sha256)。安装包未做代码签名，可在下载目录用 PowerShell 运行 `Get-FileHash .\AI-Lamp-Setup.exe`，将结果与校验文件中的值比对。
2. 运行安装包即可升级。程序会备份旧版并保留设置，已正常工作的串口驱动无需重装。
3. 在「设备与接入」底部确认版本为 1.0.1。连接灯具并启动一项任务，收起窗口，观察托盘图标是否随黄灯一起闪烁。

[查看本次源码变更](https://github.com/xmzd-dev/ai-task-lamp/compare/v1.0.0...v1.0.1)

## [v1.0.0](https://github.com/xmzd-dev/ai-task-lamp/releases/tag/v1.0.0) · 2026-12-27

首个公开版本，支持 Windows x64、CH341A USB 三色灯和蜂鸣器。可自动读取 Codex 和 DeepSeek Harness 的本地任务状态，支持多任务交替灯效、按应用静音和快捷键控制。
