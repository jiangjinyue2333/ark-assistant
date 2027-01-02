# 项目结构

版本：0.7.1。

方舟助手由 .NET 10 Windows Forms 主程序和 Go SDK 辅助程序组成。主程序通过独立进程调用官方工具；账户、业务流程与原生界面分层组织。

依赖方向：Program → UI / Features → Integrations / Infrastructure。

## 主程序

| 文件 | 职责 |
| --- | --- |
| `Directory.Build.props` | 框架、版本、编译检查和无调试符号输出 |
| `src/ArkAssistant/ArkAssistant.csproj` | Windows Forms 可执行程序工程 |
| `src/ArkAssistant/Program.cs` | 应用启动和组件装配 |
| `src/ArkAssistant/Features/Content.cs` | 页面、记录、分页和错误类型 |
| `src/ArkAssistant/Features/PlatformContentSource.cs` | 账户、密钥、模型、费用和设置的数据来源 |
| `src/ArkAssistant/Features/Billing.cs` | 普通账单查询、账户与账期核对、分页和金额详情 |
| `src/ArkAssistant/Features/FreeQuota.cs` | 模型免费额度与资源包、分页查询和结果展示 |
| `src/ArkAssistant/Features/SafeMode.cs` | 账户级安心用状态、身份与并发变化核对、单次提交和结果回读 |
| `src/ArkAssistant/Features/KeyManagement.cs` | 密钥身份核对、创建、读取和删除 |
| `src/ArkAssistant/Features/KeyEditing.cs` | 密钥编辑快照、并发变化检查和回读 |
| `src/ArkAssistant/Features/KeyPermission.cs` | 模型与接入点权限规则 |
| `src/ArkAssistant/Features/SpeechKeys.cs` | 豆包语音密钥创建、完整值读取和身份核对 |
| `src/ArkAssistant/Features/SpeechKeyListing.cs` | 项目范围内的语音密钥分页与列表记录 |
| `src/ArkAssistant/Features/SpeechKeyManagement.cs` | 语音密钥编辑、删除、并发变化核对和结果回读 |
| `src/ArkAssistant/Features/SpeechService.cs` | 豆包语音服务目录、状态与开通流程 |
| `src/ArkAssistant/Features/ModelDetails.cs` | 模型版本、开通状态和价格解释 |
| `src/ArkAssistant/Features/ModelActivation.cs` | 基础服务开通流程 |
| `src/ArkAssistant/Features/EndpointDeployment.cs` | 推理接入点创建与核对 |
| `src/ArkAssistant/Features/AudioGeneration.cs` | 模型与接入点核对、请求预览、提交与结果解析 |
| `src/ArkAssistant/Features/Recharge.cs` | 充值金额、账户、订单和支付状态 |
| `src/ArkAssistant/Infrastructure/AppPaths.cs` | 安装与独立运行的数据路径 |
| `src/ArkAssistant/Infrastructure/AppSettings.cs` | 设置读写、字段校验和自动本月解析 |
| `src/ArkAssistant/Infrastructure/SecretStore.cs` | Windows 当前用户加密的密钥存储 |
| `src/ArkAssistant/Infrastructure/ProcessRunner.cs` | 子进程执行、输出限制和取消 |
| `src/ArkAssistant/Integrations/ArkClient.cs` | Ark CLI 命令与结果处理 |
| `src/ArkAssistant/Integrations/ArkJson.cs` | JSON 字段和金额读取 |
| `src/ArkAssistant/Integrations/ArkKeyMetadata.cs` | 密钥元数据和身份匹配 |
| `src/ArkAssistant/Integrations/KeyApiClient.cs` | SDK 辅助程序与设备授权调用 |
| `src/ArkAssistant/Integrations/AudioDownload.cs` | 下载来源、文件长度和格式校验 |
| `src/ArkAssistant/Integrations/RechargeImage.cs` | 支付图片下载与解码 |
| `src/ArkAssistant/UI/MainForm.cs` | 主窗口、导航和共享内容列表 |
| `src/ArkAssistant/UI/MainForm.Commands.cs` | 菜单、登录、设置、帮助和仓库链接 |
| `src/ArkAssistant/UI/MainForm.Keys.cs` | 密钥操作与授权窗口衔接 |
| `src/ArkAssistant/UI/MainForm.SpeechKeys.cs` | 语音密钥列表、创建、编辑与删除窗口衔接 |
| `src/ArkAssistant/UI/MainForm.Audio.cs` | 输入内容与保存目录校验、预览和确认窗口衔接 |
| `src/ArkAssistant/UI/MainForm.Recharge.cs` | 充值入口与窗口焦点恢复 |
| `src/ArkAssistant/UI/MainForm.SafeMode.cs` | 安心用入口、可取消查询、独立二次确认与焦点恢复 |
| `src/ArkAssistant/UI/SafeModeForm.cs` | 原生勾选状态与显式开启、关闭操作 |
| `src/ArkAssistant/UI/ContentListView.cs` | 共享原生内容列表与快捷键 |
| `src/ArkAssistant/UI/NavigationListBox.cs` | 原生导航和无障碍子项编号 |
| `src/ArkAssistant/UI/NativeMenus.cs` | Win32 主菜单、上下文菜单和子菜单 |
| `src/ArkAssistant/UI/ModelListView.cs` | 原生模型勾选列表 |
| `src/ArkAssistant/UI/KeyCreationForm.cs` | 密钥创建与编辑窗口 |
| `src/ArkAssistant/UI/KeyPermissionEditor.cs` | 模型和接入点权限选择 |
| `src/ArkAssistant/UI/SpeechKeyEditForm.cs` | 语音密钥名称与启用状态编辑 |
| `src/ArkAssistant/UI/PreparationForm.cs` | 可取消的操作准备窗口 |
| `src/ArkAssistant/UI/DeviceCodeForm.cs` | 设备码、复制、等待和授权结果 |
| `src/ArkAssistant/UI/RechargeForm.cs` | 金额、支付渠道和原订单输入 |
| `src/ArkAssistant/UI/RechargeQrForm.cs` | 支付二维码和状态显示 |
| `src/ArkAssistant/UI/ConfirmationForm.cs` | 操作确认、执行和结果阅读 |
| `src/ArkAssistant/UI/InputForm.cs` | 输入字段、校验、可阅读的保存错误和焦点恢复 |
| `src/ArkAssistant/UI/TextViews.cs` | 只读文本、详情窗口和状态通知 |

主窗口复用同一内容列表。列表浏览与焦点移动只更新本地显示，加载和写入由菜单、按钮或快捷键触发。云端写入固定身份和资源，结果不明时使用回读核对。

## SDK 辅助程序

| 文件 | 职责 |
| --- | --- |
| `src/ArkKeyApi/main.go` | 官方 Provider、有限 SDK 动作、固定服务地址及错误处理 |
| `src/ArkKeyApi/billing.go` | 普通账单 ListBill 请求的字段、账期、账户和分页校验 |
| `src/ArkKeyApi/recharge.go` | 充值与支付动作的请求字段和路由 |
| `src/ArkKeyApi/speech.go` | 豆包语音服务与密钥动作、字段白名单和固定接口版本 |
| `src/ArkKeyApi/projects.go` | 当前主体的项目查询与参数校验 |
| `src/ArkKeyApi/safe_mode.go` | 安心用查询、开启和关闭动作的字段白名单与固定接口版本 |
| `src/ArkKeyApi/go.mod` | 固定 Go SDK 依赖版本 |
| `src/ArkKeyApi/go.sum` | Go 模块完整性摘要 |

## 构建与安装

| 文件 | 职责 |
| --- | --- |
| `scripts/build.ps1` | 编译主程序及 SDK 辅助程序 |
| `scripts/build-key-api.ps1` | Go 模块校验、无符号构建及依赖许可证收集 |
| `scripts/prepare-tools.ps1` | 下载并核对官方 Ark CLI |
| `scripts/prepare-key-tools.ps1` | 下载并核对官方 Volcengine CLI |
| `scripts/publish.ps1` | 生成应用文件、许可证及独立构建清单 |
| `scripts/package-installer.ps1` | 准备安装载荷、核对微软运行时来源并编译安装程序 |
| `scripts/verify-release.ps1` | 安装载荷文件白名单、版本、架构及摘要核对 |
| `scripts/verify-installer.ps1` | 使用 innounp 2.67+ 独立解开安装程序并核对每个载荷文件 |
| `scripts/installer/ArkAssistant.iss` | Inno Setup 安装、升级、快捷方式及卸载，使用编译器附带的简体中文语言包 |
| `scripts/installer/installed.flag` | 安装版数据路径标记 |
| `scripts/installer/runtime.ps1` | .NET 桌面运行时检测、摘要与微软签名验证 |
| `scripts/installer/runtime.json` | 固定微软运行时版本、来源与摘要 |

运行需 .NET 10 Windows Desktop Runtime x64，不需安装 Go。应用载荷含四项 .NET 程序文件、三个工具及四份许可证。安装程序额外包含安装标记和临时运行时辅助文件。安装载荷暂存于 artifacts，最终安装程序输出至 releases；本地数据不参与构建。
