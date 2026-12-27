# 安装包中的第三方组件

[MIT 许可证](LICENSE)适用于本仓库中 AI 指示灯的自有代码。以下厂商文件仅作为运行和设备支持组件放入 Windows 安装包，各自保留原有许可及版权说明。

| 组件 | 随包文件 | 用途与来源 |
| --- | --- | --- |
| Node.js 24.22.3 Windows x64 | `runtime/node.exe`、`runtime/LICENSE` | 增量读取本地任务事件。完整许可及第三方声明随运行时提供，见 [Node.js](https://nodejs.org/) |
| WCH CH341SER 4.0.2026.02 | `driver/` 下的 INF、CAT、SYS 和 DLL | CH341A 串口驱动，版权归南京沁恒微电子股份有限公司。来源为 [WCH CH341SER.ZIP](https://www.wch.cn/downloads/CH341SER_ZIP.html)，检查驱动后经用户确认才安装 |

发布包沿用厂商提供的二进制文件。构建脚本通过 `dependencies.sha256` 核对每个文件，再检查 Node 可执行文件和 WCH 驱动目录文件的数字签名。第三方组件的签名与主程序、安装包的签名互相独立。

DSH 会话读取由本仓库的 `dsh-events.mjs` 使用 Node.js 内置 Zstandard 解压功能实现。程序不附带 DeepSeek Harness 客户端或其原有的日志读取器。
