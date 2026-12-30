# Skykeep Windows SDK

面向 **Windows x64 / ARM64** 和 **.NET 8+** 的 iCloud Notes & Reminders 原生服务层封装。

当前版本 **`0.5.0-win.2`** 基于上游 **Skykeep [v0.5.0](https://github.com/YashwanthKamireddi/Skykeep/tree/bb862dc99149da60e3f48e79bf63eb58cae085f4)**（`bb862dc99149da60e3f48e79bf63eb58cae085f4`）与 UniFFI C# 生成器 `v0.12.0+v0.32.0` 构建，单 NuGet 包同时内嵌 `win-x64` 与 `win-arm64` 原生引擎（`quince_mobile.dll`）。

## 安装与使用

从 [GitHub Releases](https://github.com/JordanQD/iCloud-Windows-SDK/releases) 下载对应版本的 `Skykeep.Windows.SDK.<version>.nupkg` 放入本地 NuGet 包源目录（例如 `artifacts/nuget`），并在项目的 `NuGet.Config` 中配置该目录。

NuGet 会根据目标 `RuntimeIdentifier`（`win-x64` 或 `win-arm64`）自动从 `runtimes/<rid>/native/` 解析对应的 `quince_mobile.dll`。

```xml
<PropertyGroup>
  <TargetFramework>net8.0</TargetFramework>
  <RuntimeIdentifiers>win-x64;win-arm64</RuntimeIdentifiers>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Skykeep.Windows.SDK" Version="[0.5.0-win.2]" />
</ItemGroup>
```

```csharp
using Skykeep.Sdk;

await using var client = new ICloudClient();
await client.Account.InitializeAsync();
Console.WriteLine(await client.Account.GetSdkVersionAsync()); // 0.5.0
```

> **运行库要求**：原生 Rust 引擎依赖 `VCRUNTIME140.dll`，目标 Windows 设备需安装 [Visual C++ v14 运行库](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)。

## 核心扩展能力

在完整保留上游 Skykeep `v0.5.0` 原生能力（含备忘录并发编辑基线合并、表格并发保护、锁定备忘录密码 `zeroize` 内存擦除、提醒事项分区保护与会话恢复增强）的基础上，`eng/skykeep/` 额外暴露了 Windows 客户端所需的完整扩展接口：

### Notes 扩展
| 场景 | 接口及行为 |
| --- | --- |
| 富文本新建与编辑 | `CreateFormattedAsync`、`SaveFormattedAsync`（完整覆盖 UTF-16 格式区间，支持 LF 换行、标题/列表/复选框清单/颜色/引用/链接，编辑时保留附件引用）。 |
| 表格 | `GetTableAsync` 读取表格，`SetTableCellAsync` 带并发基线校验（`CellEdit.seen`）直接写入 iCloud。 |
| 图片与附件 | `GetAttachmentAsync`、`DownloadAttachmentAsync`、`AddAttachmentAsync`、`RemoveAttachmentAsync`、`GetFirstPicturesAsync`、`RenderDrawingInkAsync`。 |
| 锁定笔记 | `UnlockNoteAsync`、`LockAllNotesAsync`、`GetNotePasswordHintAsync`、`OpenLockedNoteAsync`（仅内存解密，明文不落盘）。 |
| 导出、目录与清单 | `ExportMarkdownAsync`、`CreateSubfolderAsync`、`RefreshNoteFromCloudAsync`、`RestoreFromTrashAsync`、`DeletePermanentlyAsync`、`SetChecklistItemAsync`（离线排队写入）。 |

### Reminders 扩展
| 场景 | 接口及行为 |
| --- | --- |
| 列表、分组与分区 | `ReminderList` 完整属性（`Emblem`、`GroupId`、`Pinned`、`Sorting`）；`GetGroupsAsync`、`GetSectionsAsync`、`CreateSectionAsync`、`RenameSectionAsync`、`DeleteSectionAsync`、`ReorderSectionsAsync`、`MoveToSectionAsync`。 |
| 子任务与完整新建 | `ReminderUpdate` 支持 `ParentId` / `ClearParent`；`CreateReminderAsync(ReminderCreateOptions)` 原子队列写入标题、备注、优先级、日期与旗标。 |
| 重复、标签与附件 | `GetMoreAsync`、`GetMarksAsync`、`GetEndingRepeatingIdsAsync`、`SetRepeatAsync`、`GetDetailAsync`、`GetExtrasAsync`、`GetTagsAsync`、`GetRemindersByTagAsync`、`AddTagAsync`、`RemoveTagAsync`、`SetUrlAsync`、`SetEarlyAlertAsync`、`DownloadAttachmentAsync`。 |
| 智能列表、搜索与通知 | `GetSmartListsAsync`、`GetSmartListRemindersAsync`、`SearchAsync`（FTS5）、`ReorderReminderAsync`、`DeleteReminderWithUndoAsync`、`RestoreDeletedReminderAsync`、`GetDueAlarmsAsync`、`SnoozeReminderAsync`。 |

### Account / Sync / Push 扩展
| 入口 | 用途 |
| --- | --- |
| `AccountService` | 初始化与版本查询、Apple 连通性检测、`SignInAsync(id, password, rememberPassword)`、双重认证、会话恢复与续期、`GetProfileAsync`、`GetAvatarAsync`、`GetAccountInfoAsync`、高级数据保护授权。 |
| `SyncService` | `SyncNotesAsync` / `SyncRemindersAsync`、`DrainNotesOutboxAsync` / `DrainRemindersOutboxAsync`、`PullNotesIncrementalAsync` / `PullRemindersIncrementalAsync`、待同步队列与被拒变更查询/重试/放弃。 |
| `PushService` | `OpenWatcherAsync` 提供实时 CloudKit Web Push（Courier）+ 轻量级自适应轮询兜底，支持窗口活跃状态切换与立即唤醒。 |

## 架构与存储说明

- 默认资料目录为 `%LOCALAPPDATA%\Skykeep.Windows.SDK`，应用可传入自定义稳定目录。
- 会话凭据通过当前用户的 **Windows Credential Manager** 存储；备忘录与提醒事项缓存在资料目录下的 `libraries/<account-tag>/library.db`。
- 每个会话资料目录同一时间由单个 `ICloudClient` 持有（在 Floud 中由共享后台宿主 `Floud.Host` 统一持有并通过 Named Pipe 向 Notes 与 Reminders 提供并发访问）。

## 本地打包与验证

```powershell
# 校验并打包本地产物（跳过凭据测试可加 -SkipCredentialCheck）
pwsh -NoProfile -File ./eng/Pack-And-Test.ps1 -SkipCredentialCheck

# 交互式验证控制台
dotnet run --project ./tools/Skykeep.Console -c Release -- --offline-check
```

## 目录结构

| 目录 | 说明 |
| --- | --- |
| `src/Skykeep.Sdk` | C# 公共服务与模型，`Interop/` 包含原生互操作与凭据回调 |
| `eng/skykeep` | 针对固定上游提交的 Notes / Reminders / Sync Rust 扩展与补丁脚本 |
| `eng/Pack-And-Test.ps1` | 校验校验和、编译打包双架构 NuGet 并执行 `PackageSmoke` 消费测试 |
| `tools/Skykeep.Console` | 交互式登录/同步验证与无账户离线检查工具 |
| `tests/PackageSmoke` | 独立 NuGet 消费项目（同时验证 `win-x64` 与 `win-arm64` 发布） |
| `.github/workflows/build-windows-sdk.yml` | 并行编译 Windows x64（`windows-2025`）与 ARM64（`windows-11-arm`）原生引擎、运行 Rust 扩展测试并打包双架构 NuGet |

## CI 与分发

- `build-windows-sdk.yml` 通过手动 `workflow_dispatch` 触发：
  1. `build-x64`（`windows-2025`）与 `build-arm64`（`windows-11-arm`）并行编译两个架构的 `quince_mobile.dll` 并运行离线 Rust 扩展测试；
  2. `pack-sdk` 汇总双架构原生 DLL 与生成的 UniFFI C# Bindings，运行 `Pack-And-Test.ps1` 打包并验证 `Skykeep.Windows.SDK.<version>.nupkg`；
  3. 验证通过后将 `.nupkg` 发布至本仓库 [GitHub Releases](https://github.com/JordanQD/iCloud-Windows-SDK/releases)，供下游应用（如 [Floud](https://github.com/JordanQD/Floud)）免认证自动拉取。

## 开源许可

本项目采用 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 许可协议。底层引擎基于 [Skykeep](https://github.com/YashwanthKamireddi/Skykeep)（GPL-3.0），每个 `.nupkg` 内均完整附带 `LICENSE`、`sources/skykeep-source.zip`、生成的 Bindings、托管源码及构建校验清单。
