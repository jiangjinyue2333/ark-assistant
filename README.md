# 方舟助手

方舟助手 0.37 是面向 Windows x64 的火山方舟桌面客户端，提供账户、密钥、模型、费用查询、充值和音频生成功能，支持键盘操作与 Windows 原生无障碍接口。

- 项目仓库：https://github.com/jiangjinyue2333/ark-assistant
- 下载安装程序：https://github.com/jiangjinyue2333/ark-assistant/releases/latest
- 许可证：[GPL-3.0](LICENSE)

## 安装与使用

下载 Releases 中的 `ArkAssistant-0.37-win-x64-Setup-*.exe` 并运行。安装程序支持选择目录和创建快捷方式；需要 Windows 10 1809 或更新的 x64 系统，以及 .NET 10 桌面运行时（x64）。缺少运行时会询问是否从微软官方下载并安装。

启动后使用应用菜单完成官方登录。Tab／Shift+Tab 切换区域，方向键浏览，Enter 打开，F5 刷新，Alt／F10 打开菜单。帮助菜单提供键盘说明；“关于”显示版本、许可证及项目仓库链接。

安装版设置和导入的密钥保存在 `%LOCALAPPDATA%\ArkAssistant`。密钥通过 Windows 当前用户加密，跨电脑或 Windows 用户需重新导入。卸载保留本地数据。云端创建、修改、删除和充值通过确认窗口操作；音频生成及云端资源可能产生费用，以平台价格为准。

## 从源码构建

构建环境：Windows x64、PowerShell 7、.NET SDK 10、Go 1.23 或更新版本。将 `dotnet` 和 `go` 加入 PATH。

```powershell
pwsh -File scripts\prepare-tools.ps1
pwsh -File scripts\prepare-key-tools.ps1
pwsh -File scripts\build.ps1
```

制作安装程序使用 Inno Setup 6.7.3 和 [innounp 2.71.4](https://github.com/jrathlev/InnoUnpacker-Windows-GUI)。将 `ISCC.exe` 与 `innounp.exe` 加入 PATH，然后执行：

```powershell
pwsh -File scripts\package-installer.ps1
```

也可通过 `-Compiler` 和 `-Extractor` 指定工具路径。安装程序输出至 `releases`，构建中间文件保存在 `artifacts`。安装脚本核对依赖来源、版本、架构、文件白名单与 SHA-256 摘要。

代码模块和构建入口见[项目结构](docs/project-structure.md)。

## 许可证与第三方组件

Copyright (C) 2026 jiangjinyue2333。方舟助手及 ArkKeyApi 源码按 GPL-3.0-only 提供，详见 [LICENSE](LICENSE)。软件不提供担保。

安装程序附带独立的 [Ark CLI 1.0.97](https://github.com/volcengine/ark-cli) 与 [Volcengine CLI 2.0.8](https://github.com/volcengine/volcengine-cli)，分别遵循各自的 Apache-2.0 许可证。ArkKeyApi 使用官方 Go SDK；构建时收集 Go、SDK 和依赖的许可证与 NOTICE，随安装程序保留。第三方组件的版权和许可证不因本项目许可证而改变。
