# MyCodex

MyCodex 是 [Codex App Server](https://developers.openai.com/codex/) 的 Windows 桌面客户端，使用 .NET Framework 4.8 WinForms 开发，重视键盘操作和读屏软件支持。

MyCodex 是独立的第三方项目，与 OpenAI 没有隶属或背书关系。

## 功能

- **多种执行目标**：本机 Windows（内置、系统或自定义 Codex 运行时）、WSL、通过 SSH 连接的远程 macOS 和 Linux。每个目标独立运行，配置和会话互不影响。
- **编码与 Office 两种模式**：同一窗口里分别处理代码项目和文档类工作。
- **认证中心**：管理 ChatGPT 账号和第三方 API 提供商，支持把多个提供商聚合成一个模型列表。由 [MyCodex-auth-host](https://github.com/jintonglu6688/MyCodex-auth-host)（基于 CC Switch）提供。
- **插件、技能与 MCP**：浏览和安装插件市场中的扩展。
- **Git 与 GitHub**：查看改动、提交、推送和处理拉取请求。
- **手机远程**：通过 [MyCodex Relay](https://github.com/jintonglu6688/MyCodex-relay) 和 [Android 客户端](https://github.com/jintonglu6688/MyCodex-android) 在手机上继续对话。配套客户端的用户中心可查询当前三方提供商在电脑上已配置的额度。
- **无障碍**：支持 NVDA、争渡、保益悦听等读屏软件朗读，所有功能都可以用键盘完成。
- **在线更新**：程序和内置运行时可以自动更新。

使用说明见 [`help/用户手册.html`](help/用户手册.html)（英文版 [`help/UserManual.en.html`](help/UserManual.en.html)）。

## 相关仓库

| 仓库 | 说明 |
|---|---|
| [MyCodex](https://github.com/jintonglu6688/MyCodex) | Windows 桌面客户端（本仓库） |
| [MyCodex-auth-host](https://github.com/jintonglu6688/MyCodex-auth-host) | 认证后端，CC Switch 分支 |
| [MyCodex-relay](https://github.com/jintonglu6688/MyCodex-relay) | 手机远程连接用的中继服务 |
| [MyCodex-android](https://github.com/jintonglu6688/MyCodex-android) | Android 远程客户端 |

## 项目结构

| 目录 | 职责 |
|---|---|
| [src/MyCodex.Shared](src/MyCodex.Shared/) | 路径、JSON、命令行和本地化等共用基础代码 |
| [src/MyCodex.Domain](src/MyCodex.Domain/) | 数据实体和枚举 |
| [src/MyCodex.Application](src/MyCodex.Application/) | 应用接口、业务服务和手机远程命令分派 |
| [src/MyCodex.Infrastructure](src/MyCodex.Infrastructure/) | App Server、认证后端、执行目标和持久化 |
| [src/MyCodex.WinForms](src/MyCodex.WinForms/) | Windows 界面、入口与依赖组装 |
| [tests/MyCodex.Application.Tests](tests/MyCodex.Application.Tests/) | 行为、协议、界面和源码约束测试 |
| [tools](tools/) | 构建、运行组件准备及安装打包脚本 |

手机额度路径：`RemoteCommandDispatcher.Account.cs` 处理 `host.account.get`；手机传入 `includeProviderUsage: true` 时，由 [RemoteProviderUsageReader](src/MyCodex.Application/CodingRemote/RemoteProviderUsageReader.cs) 查询当前执行目标认证中心里已保存且启用查询的三方提供商。目标客户端工厂由 `MainForm.SessionSettings.cs` 接入，复用本机、WSL 和 SSH 的认证后端路径。

返回内容只包含显示所需的提供商名称、套餐、额度、单位、查询时间和固定状态，不传递密钥、查询脚本或原始错误。查询期间切换提供商会使结果失效；旧手机未请求此扩展时不会额外查询，官方 ChatGPT 额度保留原有协议。相关回归见 [RemoteCommandDispatcherProviderUsageTests](tests/MyCodex.Application.Tests/RemoteCommandDispatcherProviderUsageTests.cs)。

手机会话统计与目标：[RemoteCommandDispatcher.SessionInsights](src/MyCodex.Application/CodingRemote/RemoteCommandDispatcher.SessionInsights.cs) 分派编程、办公的 `session.statistics.get` 和 `session.goal.get/set/clear`；[RemoteSessionInsights](src/MyCodex.Application/CodingRemote/RemoteSessionInsights.cs) 复用现有会话统计、运行时目标和消息发送接口。[WinFormsRemoteSessionInsights](src/MyCodex.WinForms/Forms/Remote/WinFormsRemoteSessionInsights.cs) 将操作调度到界面线程，MainForm 仅组装依赖。设置目标后立即启动指定会话，不依赖电脑当前选中哪条会话。写操作复用设备操作 ID 去重与会话锁，并校验已知目标版本；保存和启动分别报告结果。

[RemoteGoalEventState](src/MyCodex.Application/CodingRemote/RemoteGoalEventState.cs) 与 [RemoteAppServerEventForwarder](src/MyCodex.Application/CodingRemote/RemoteAppServerEventForwarder.cs) 标记目标执行中的轮次，只在目标完成、预算用尽、阻塞或最终失败时发出 `coding.goal.updated` / `office.goal.updated` 提醒事件。事件不含目标正文；目标状态快照支持手机重连恢复，普通运行失败快照只保存在本次电脑进程内。相关行为测试见 [RemoteSessionInsightsTests](tests/MyCodex.Application.Tests/RemoteSessionInsightsTests.cs)、[RemoteCommandDispatcherSessionInsightsTests](tests/MyCodex.Application.Tests/RemoteCommandDispatcherSessionInsightsTests.cs) 和 [RemoteGoalEventStateTests](tests/MyCodex.Application.Tests/RemoteGoalEventStateTests.cs)。账号额度仍由用户中心查询。

## 构建

需要 Windows、Git、Windows PowerShell，以及能构建 .NET Framework 4.8 WinForms 项目的 .NET SDK / MSBuild（含 net48 目标包）。

首次检出后还原一次测试项目，它引用了全部应用项目：

```bat
dotnet restore tests\MyCodex.Application.Tests\MyCodex.Application.Tests.csproj -p:Platform=x64
```

日常构建和测试：

```bat
dotnet build src\MyCodex.WinForms\MyCodex.WinForms.csproj -c Debug -p:Platform=x64 -p:MyCodexChannel=Dev --no-restore -v:minimal
dotnet test tests\MyCodex.Application.Tests\MyCodex.Application.Tests.csproj -c Debug -p:Platform=x64 --no-restore -v:minimal
```

直接构建不会准备认证后端和内置 Codex 运行时。完整开发版用 `build-dev.bat`，它会下载并校验固定版本的认证后端、Codex 运行时和 Relay。安装包用 `package.bat`，需要 Inno Setup 6。

更多约定见 [`AGENTS.md`](AGENTS.md) 和 [`CONTRIBUTING.md`](CONTRIBUTING.md)。

## 许可

MyCodex 按 [MIT 许可证](LICENSE) 发布。仓库中包含或构建时获取的第三方组件按各自许可使用，见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)。

## 安全问题

请不要在公开 Issue 中报告安全漏洞，处理方式见 [`SECURITY.md`](SECURITY.md)。
