# Skykeep Windows SDK

面向 Windows x64 和 .NET 8+ 的 iCloud 服务层。SDK 使用 Skykeep **v0.1.46**（`295949025d49891203b4a2ee45dffe6392171da4`）和 UniFFI C# 生成器 `v0.12.0+v0.32.0` 的对应原生 DLL 与绑定。 [上游源码](https://github.com/YashwanthKamireddi/Skykeep/tree/295949025d49891203b4a2ee45dffe6392171da4)

## 使用本地 NuGet

在 Windows x64 的 PowerShell 中运行以下命令。完整验证使用当前 Windows 用户的凭据管理器创建并删除一条随机命名的测试凭据。

```powershell
./eng/Pack-And-Test.ps1
```

产物为 `artifacts/nuget/Skykeep.Windows.SDK.0.1.46-write.2.nupkg`，同目录包含 `BUILD-INFO.txt` 和 `SHA256SUMS.txt`。如果只需打包，可运行 `dotnet pack ./src/Skykeep.Sdk -c Release -o ./artifacts/nuget`。

在应用的 `NuGet.Config` 中添加该产物所在目录作为包源，然后添加引用。应用应使用 x64 进程，发布时可指定 `-r win-x64`。NuGet 从 `runtimes/win-x64/native` 解析原生库。 [NuGet 原生库约定](https://learn.microsoft.com/en-us/nuget/create-packages/native-files-in-net-packages)

```xml
<PropertyGroup>
  <TargetFramework>net8.0</TargetFramework>
  <PlatformTarget>x64</PlatformTarget>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Skykeep.Windows.SDK" Version="[0.1.46-write.2]" />
</ItemGroup>
```

```csharp
using Skykeep.Sdk;

await using var client = new ICloudClient();
await client.Account.InitializeAsync();
Console.WriteLine(await client.Account.GetSdkVersionAsync());
```

## Notes 与 Reminders 扩展版

预编译原生 DLL 对应的 `0.1.46-write.2` 保留现有接口，并公开附件下载、清单勾选、恢复、永久删除、被拒变更队列查询/重试/放弃（`SyncService`）以及到期提醒区间查询（`RemindersService.GetRemindersDueBetweenAsync`）。Windows 原生构建工作流生成的 `0.1.46-write.6` 在 `0.1.46-write.5` 的 Notes 扩展基础上另外提供完整 Reminders 扩展接口。应用下载构建产物后使用精准版本引用。

| Reminders 扩展场景 | 接口及行为 |
| --- | --- |
| 列表组、图标、置顶与分区 | `ReminderList` 补齐 `Emblem`、`GroupId`、`Pinned`、`PinnedAtUnixMilliseconds`、`Sorting`；`GetGroupsAsync`、`GetSectionsAsync`、`CreateSectionAsync`、`RenameSectionAsync`、`MoveToSectionAsync`。 |
| 子任务与完整新建 | `ReminderUpdate` 补齐 `ParentId` / `ClearParent`；`CreateReminderAsync(ReminderCreateOptions)` 原子队列写入旗标、优先级、备注与父任务。 |
| 重复规则与末次判定 | `ReminderItem` 补齐 `RecurFrequency`、`RecurInterval`、`TimeZone`、`SectionId`；`GetMoreAsync`、`GetMarksAsync`、`GetEndingRepeatingIdsAsync`、`SetRepeatAsync`。 |
| 标签、链接、提前提醒与附件 | `GetDetailAsync`、`GetExtrasAsync`、`GetTagsAsync`、`GetRemindersByTagAsync`、`AddTagAsync`、`RemoveTagAsync`、`SetUrlAsync`、`SetEarlyAlertAsync`、`DownloadAttachmentAsync`。 |
| 自定义智能列表、搜索与重排 | `GetSmartListsAsync`、`GetSmartListRemindersAsync`、`SearchAsync`（全库 FTS5）、`ReorderReminderAsync`。 |

| Notes 扩展场景 | 接口及行为 |
| --- | --- |
| 富文本新建与编辑 | `CreateFormattedAsync`、`SaveFormattedAsync`。格式表覆盖整个 UTF-16 正文，包括无格式区间。使用 LF 换行。保存校验正文、修改时间和原格式，写入本地队列。保存现有附件所在笔记时保持附件引用。 |
| 表格 | `GetTableAsync` 读取行和单元格。 `SetTableCellAsync` 直接写入 iCloud。行列操作用 `InsertTableLineExperimentalAsync` 和 `RemoveTableLineExperimentalAsync`，仅供一次性测试备忘录使用。固定版 Skykeep 因此前 iPhone 出现冲突副本而关闭了自己的行列操作。 |
| 图片和文件 | `GetAttachmentAsync` 返回元数据，`DownloadAttachmentAsync` 将原文件或预览下载到调用方缓存。`AddAttachmentAsync` 上传文件并插入现有笔记。上传前应先同步该笔记的待发送编辑。`RemoveAttachmentAsync` 将正文中的指定附件引用移除并排队同步。 |
| 锁定笔记 | `GetNotePasswordHintAsync`、`OpenLockedNoteAsync` 读取密码提示并打开使用独立密码保护的备忘录。解锁结果返回给调用方，SDK 不持久化解密正文。 |
| 导出与目录 | `ExportMarkdownAsync` 导出缓存正文和格式，`CreateSubfolderAsync` 创建子文件夹。 |
| 最近删除与清单 | `RestoreFromTrashAsync`、`DeletePermanentlyAsync`、`SetChecklistItemAsync` 写入本地队列，并在对应 Notes 同步时上传。 |

富文本保存沿用 Skykeep 的笔记队列和合并逻辑。表格读写复用 Apple 表格记录的解码与修改。新建表格、锁定笔记写入和协作权限管理仍缺少已接入的上游流程。行列修改、富文本和附件需要在独立测试笔记上验证 iPhone 与 Floud 的双向往返，再用于真实笔记。

## 公共接口

| 入口 | 用途 |
| --- | --- |
| `ICloudClient` | 拥有原生账户，公开 `Account`、`Notes`、`Reminders`、`Sync`，退出时调用 `DisposeAsync` |
| `AccountService` | SDK 初始化和版本、Apple 连通性、登录、设备验证码、短信验证码、会话恢复、退出登录和高级数据保护读取授权 |
| `NotesService` | 文件夹和备忘录读取、搜索、同步、纯文本新建与保存、移动、置顶、移至最近删除、顶层文件夹管理 |
| `RemindersService` | 清单和智能视图读取、计数、同步、提醒事项新建与编辑、完成状态、删除、清单管理 |
| `SyncService` | `SyncNotesAsync()`、`SyncRemindersAsync()`、`NotesStatus`、`RemindersStatus`；业务服务上的同步方法使用同一入口 |
| `SkykeepException` 和公共模型 | 将 SDK 错误、账户路由、同步结果、备忘录格式和提醒事项字段提供给调用方 |

默认资料目录为 `%LOCALAPPDATA%\Skykeep.Windows.SDK`。应用可传入自己的稳定目录。Windows 原生引擎使用当前用户的 Windows Credential Manager 保存会话，目录参与凭据寻址。保持原目录可延续应用已保存的会话。C# `SecretStore` 也使用 Credential Manager，作为 SDK 的 `Start` 回调。备忘录与提醒事项缓存在 SDK 建立的 `libraries/<account-tag>/library.db`。

每个会话资料目录使用一个客户端。异步方法通过同一个串行入口执行原生调用，释放会等待当前操作完成。原生接口不提供取消。无参同步保留原行为：跨服务待发送队列非空时拒绝同步。生成的 UniFFI Bindings 保持内部可见性。

备忘录正文、移动、置顶、删除及提醒事项的普通写入先进入本地缓存和队列。调用对应服务的 `SyncAsync(uploadPendingChanges: true)` 才会尝试发送该服务的待处理变更，并在结果中报告等待、暂停或拒绝。文件夹和提醒事项清单管理、表格写入和附件上传直接修改 iCloud。文件夹删除会将关联备忘录移至最近删除，清单删除会删除其中的提醒事项，提醒事项删除包含子任务。

`SavePlainTextAsync` 使用已读取的 `NoteDocument` 核对本地正文和修改时间，遇到锁定、SDK 标记只读或含格式的备忘录会拒绝保存。核对范围是本地快照。此预发布包的真实 iCloud 写入仍待用专门的测试文件夹和清单验证。

## 验证控制台

```powershell
dotnet run --project ./tools/Skykeep.Console -c Release -- --offline-check
dotnet run --project ./tools/Skykeep.Console -c Release
```

真实登录由本人交互完成。菜单选 **2 → 3 → 4** 初始化、检查连通性和登录，选 **6** 和 **10** 同步。用 **14** 退出程序，重新启动后选 **2 → 5** 验证会话恢复。控制台也支持 `--state-directory <path>`，可显式使用调用方已有资料目录。首次真实测试限于读取和同步。

## 目录

| 目录 | 内容 |
| --- | --- |
| `src/Skykeep.Sdk` | 公共服务与数据模型，`Interop` 内为原生调用与凭据存储 |
| `tools/Skykeep.Console` | 迁移的 Phase 2 验证菜单和无账户离线检查 |
| `tests/PackageSmoke` | 独立 PackageReference 消费项目 |
| `tests/NativeDatabaseSmoke` | 可选 Windows 离线数据库与原生凭据测试，使用临时假数据 |
| `vendor/skykeep` | 固定原生 DLL、原始 Bindings、版权许可证、对应源码归档和版本校验文件 |
| `eng` | 构建、校验、打包及独立消费项目验证 |
| `.github/workflows` | 预编译产物打包与既有原生构建工作流 |

包内附带上游 GPL-3.0 许可证和对应源码归档 `sources/skykeep-source.zip`、生成后的 C# Bindings、托管服务源码及原生构建工作流。构建信息记录上游版本与扩展能力，校验清单记录 DLL、Bindings 及对应源码归档的哈希。

## CI 与分发

- `pack-dotnet-sdk.yml` 使用仓库内已验证的预编译文件。C# 变更走这一条流程，依次构建服务、运行无账户 smoke、打包、验证独立消费项目并上传产物。
- `build-windows-sdk.yml` 手动触发。在固定上游提交应用 `eng/skykeep` 的 Notes 扩展，构建 Windows DLL，生成配套 Bindings，运行离线检查并打包。产物 `skykeep-windows-sdk-nuget-from-native` 包含扩展版 NuGet 与 SHA-256 校验，源码归档包含原生扩展对应的源码。
- 两条流程都只上传 Actions artifact。后续可将同一 `.nupkg` 与版本信息作为 GitHub Release 附件，或由独立发布作业上传到 GitHub Packages。启用后者时可使用 `https://nuget.pkg.github.com/JordanQD/index.json`，在发布作业单独配置 `packages: write`。应用的 Package ID 与精准版本约束可保持不变。

[迁移清单与后端限制](docs/phase-2.5.md)

清单直接写入接口使用 Skykeep 桌面端的段落更新，并重读单条云端记录。手动同步可额外刷新当前笔记。只读刷新保留本地未提交的修改。
