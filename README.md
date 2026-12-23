# 方舟助手（ArkAssistant）

方舟助手是一款运行在 Windows 上的火山方舟三方客户端，主要面向使用屏幕阅读器的视障用户。

通过方舟助手，可以在电脑上管理火山方舟账户和 API 密钥，查询模型价格和账户余额，也可以用微信或支付宝扫码充值。

软件采用 Windows 原生界面，支持键盘操作，使用系统标准的无障碍接口，不依赖特定的读屏软件。日常使用无需手动执行命令，也不需要单独安装和配置命令行工具。

[下载最新版本](https://github.com/jiangjinyue2333/ark-assistant/releases/latest) · [反馈问题](https://github.com/jiangjinyue2333/ark-assistant/issues) · [参与开发](https://github.com/jiangjinyue2333/ark-assistant/pulls)

## 功能介绍

### 账户管理

支持通过火山引擎官方页面登录，查看当前登录账户、所属项目及地域等信息。如果有多个账户配置，也可以在软件中进行切换。

### API 密钥管理

支持创建、查看、复制、编辑和删除 API 密钥，也可以将已有的密钥导入本地保存。

创建和编辑密钥时，可以分别设置允许访问的模型和推理接入点。例如，给翻译软件创建密钥时，可以只授权它需要使用的文本模型。

已有密钥的名称和授权范围可以随时修改，无需重新创建密钥。

在密钥列表中，按回车键可以查看密钥详情，按 `Ctrl+C` 可以直接复制完整密钥，方便粘贴到其他软件中使用。

### 模型管理

可以浏览火山方舟的公共模型目录，查询不同模型的开通状态、价格及计费方式，查看当前账户下可用的模型资源。

支持开通模型基础服务、创建和查询推理接入点。

### 费用与充值

支持查询账户可用余额、现金余额、欠费、冻结金额及信控额度等信息。

可以直接在软件中发起充值，支持微信和支付宝扫码支付。除了选择预设金额，也可以自行输入充值金额。

生成付款二维码后，可以将二维码窗口最大化，方便使用手机扫码。付款完成后，软件会自动查询支付结果。

## 下载与安装

前往 [Releases](https://github.com/jiangjinyue2333/ark-assistant/releases/latest) 页面，下载文件名中带有 `Setup` 的 `.exe` 安装程序，按照安装向导的提示完成安装。

**系统要求**

- Windows 10 1809 及以上版本，64 位系统。
- .NET 10 桌面运行时（x64）。

如果电脑中没有安装所需的运行环境，安装程序会提示是否从微软官网下载并安装。

## 使用说明

首次使用时，在应用菜单中选择“官方登录”，按照浏览器中的提示完成登录。

部分功能需要额外的火山引擎授权，软件会在需要时给出提示，并提供设备码复制功能，按照提示完成授权即可。

主窗口分为导航、内容和摘要三个区域。导航中包含账户、密钥、模型、费用和设置五个分类。

使用上下方向键选择分类，按回车键进入，使用 Tab 键在各个区域之间切换。

### 常用快捷键

| 快捷键 | 功能 |
| --- | --- |
| Tab / Shift+Tab | 在各个区域之间切换 |
| 上下方向键 | 浏览列表 |
| Enter | 进入分类或查看详情 |
| Alt / F10 | 打开主菜单 |
| 应用键 / Shift+F10 | 打开当前项目的快捷菜单 |
| Ctrl+C | 在密钥列表中复制选中的密钥 |
| Delete | 在密钥列表中发起删除操作 |
| F5 | 刷新当前页面 |
| Esc / Backspace | 返回上一级 |

软件的帮助菜单中提供了键盘操作说明。如果没有听清刚才的操作结果，也可以通过帮助菜单中的“阅读当前状态”重新查看。

## 数据与安全

- 账户登录及授权通过火山引擎官方流程完成。
- 本地导入的密钥使用 Windows 当前用户的数据保护机制加密保存。
- 完整密钥不会写入普通日志或状态提示。
- 创建、修改和删除云端密钥前均需用户确认。
- 卸载软件时会保留本地用户数据。

安装版的设置和导入的密钥保存在 `%LOCALAPPDATA%\ArkAssistant`。本地导入的密钥与当前 Windows 用户关联，更换电脑或 Windows 用户后需要重新导入。

请妥善保管自己的 API 密钥，不要随意将密钥提供给他人。

## 关于费用

方舟助手免费开源，使用本软件无需向开发者支付任何费用。

调用模型或使用其他云端服务可能产生费用，具体收费标准以火山引擎官方公布的价格为准。

## 问题反馈与参与开发

如果你在使用过程中遇到了问题，发现了无障碍方面的不足，或者有希望增加的功能，欢迎通过 [Issues](https://github.com/jiangjinyue2333/ark-assistant/issues) 提出。

反馈问题时，建议提供以下信息，方便定位和解决问题。

- 方舟助手的版本。
- Windows 系统版本。
- 出现问题时的操作步骤及错误提示。
- 如果涉及无障碍问题，请注明使用的读屏软件及版本。

提交反馈前，请注意移除 API 密钥、设备授权码、付款二维码等敏感信息。

**同时也非常欢迎大家提交 [Pull Request（PR）](https://github.com/jiangjinyue2333/ark-assistant/pulls)，参与项目的开发和维护。**

无论是修复现有问题、增加新功能、改善无障碍体验，还是补充使用说明、完善项目文档，都欢迎提交。

如果准备对现有功能进行较大的调整，也可以先开一个 Issue，大家一起讨论具体的实现方案。

## 从源码构建

本项目使用 C#、.NET Windows Forms 和 Go 开发。

在 Windows x64 上构建需要 PowerShell 7、.NET SDK 10 和 Go 1.23 或更高版本。请将 `dotnet` 和 `go` 所在的目录加入 `PATH`。

在项目根目录打开 PowerShell，按顺序执行下面三条命令。在 GitHub 网页上，每条命令都可以用代码块右上角的复制按钮单独复制。

**第一步，下载并校验官方 Ark CLI。**

```powershell
pwsh -File scripts\prepare-tools.ps1
```

**第二步，下载并校验官方 Volcengine CLI，编译密钥管理辅助程序。**

```powershell
pwsh -File scripts\prepare-key-tools.ps1
```

**第三步，编译方舟助手。**

```powershell
pwsh -File scripts\build.ps1
```

### 制作安装程序（可选）

如果需要制作安装程序，请准备 Inno Setup 6.7.3 和 [innounp 2.71.4](https://github.com/jrathlev/InnoUnpacker-Windows-GUI)。将 `ISCC.exe` 和 `innounp.exe` 所在的目录加入 `PATH`，然后在项目根目录执行以下命令。

```powershell
pwsh -File scripts\package-installer.ps1
```

也可通过 `-Compiler` 和 `-Extractor` 指定工具路径。安装程序输出至 `releases`，构建中间文件保存在 `artifacts`。安装脚本核对依赖来源、版本、架构、文件白名单与 SHA-256 摘要。

项目的代码结构及各模块说明见[项目结构文档](docs/project-structure.md)。

## 开源协议与第三方组件

Copyright (C) 2026 jiangjinyue2333。方舟助手及 ArkKeyApi 源码采用 [GNU General Public License v3.0](LICENSE)（GPL-3.0-only）。软件不提供担保。

安装程序附带独立的 [Ark CLI 1.0.97](https://github.com/volcengine/ark-cli) 与 [Volcengine CLI 2.0.8](https://github.com/volcengine/volcengine-cli)，分别遵循各自的 Apache-2.0 许可证。ArkKeyApi 使用官方 Go SDK。安装程序保留了 Go、SDK 及其依赖的许可证与 NOTICE。第三方组件的版权和许可证不因本项目许可证而改变。

## 免责声明

方舟助手为个人开发的三方客户端，与火山引擎及字节跳动不存在官方隶属或合作关系。相关商标及服务的所有权归各自权利人所有。
