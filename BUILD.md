# 从源码构建 AI 指示灯

项目面向 Windows x64。使用 Windows PowerShell 或 PowerShell 7，在仓库根目录执行以下命令。编译需要 .NET Framework 4.8、系统自带的 64 位 C# 编译器和 WPF 程序集。

## 准备依赖

发布版本使用 Node.js 24.22.3 Windows x64 和 WCH CH341SER 4.0.2026.02。源码仓库不存放二进制依赖。下列两种方法任选一种。

**从发布包复用依赖**　将同版本安装包和校验文件放在同一目录，核对 SHA-256 后执行解包检查。此模式仅解包，不安装、不写启动项，也不连接灯。

```powershell
$package = (Resolve-Path .\AI-Lamp-Setup.exe).Path
$expected = (Get-Content "$package.sha256" -Raw).Split(' ')[0]
if ((Get-FileHash -LiteralPath $package).Hash -ne $expected) { throw 'Checksum mismatch' }
$dir = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
$p = Start-Process -FilePath $package -ArgumentList '--check','--quiet' -WorkingDirectory $dir.FullName -PassThru -Wait
if ($p.ExitCode -ne 0) { throw 'Extraction failed' }
$deps = Get-ChildItem -LiteralPath $dir.FullName -Directory -Filter 'verify-*' | Select-Object -First 1
.\build.ps1 -Dependencies $deps.FullName
```

**自行准备厂商文件**　下载对应版本的 [Node.js Windows x64](https://nodejs.org/dist/) 和 [WCH CH341SER.ZIP](https://www.wch.cn/downloads/CH341SER_ZIP.html)。按 [dependencies.sha256](dependencies.sha256) 中的路径，将 Node 的 `node.exe` 与 `LICENSE` 放入 `deps/runtime/`，所列九个驱动文件放入 `deps/driver/`。运行 `.\build.ps1`。

构建脚本只取清单内的依赖，逐一核对 SHA-256 并验证厂商签名。如果升级依赖，请核实发行来源，同步更新清单和 `Settings.cs` 中的驱动 INF 校验值。构建时需要 Windows 能完成签名验证。

## 输出与测试

- `release/AI-Lamp-Setup.exe` 和 `release/AI-Lamp-Setup.exe.sha256` 是发布附件。每次编译会产生新文件，校验值对应本次构建。
- `build/<随机目录>/` 存放测试程序、界面模拟图、打包内容与解包校验副本。构建测试不会打开串口或触发蜂鸣器。
- `Validate.cs` 检查提醒优先级、计时、串口命令和断线恢复。`Integration.cs` 检查界面、隐藏窗口时的托盘图标与预览灯色、图标复用和 Hook 事件。
- `tasks.mjs` 与 `dsh-events.test.mjs` 使用临时合成日志，覆盖并发会话、取消、重试、部分写入和 UTF-8 边界。
- 已安装版本可用 `.\installed-check.ps1 -HealthOnly` 只读检查。省略该参数会临时修改设置、重启托盘程序并执行实体灯光测试，日常构建不会调用它。

## 源码索引

| 入口 | 职责 |
| --- | --- |
| `Host.cs`、`Panel.cs`、`Beacon.cs`、`Settings.cs` | 桌面窗口、托盘、控制面板和预览 |
| `Device.cs`、`Engine.cs` | CH341A 串口、灯色调度、蜂鸣和并发任务规则 |
| `Service.cs`、`reader.mjs`、`dsh-events.mjs` | 本机会话与状态同步 |
| `HookClient.cs`、`Hooks.cs`、`shared-link.js` | 客户端事件适配和旧版 DSH 灯控协调 |
| `LampRelease.cs`、`Setup.cs`、`MakeIcon.cs`、`build.ps1` | 版本、安装与还原、图标和打包 |

首个公开版本为 v1.0.0。安装目录和配置标记保留了内测版本的命名，以便已安装的用户继续使用原有快捷方式、配置和备份。
