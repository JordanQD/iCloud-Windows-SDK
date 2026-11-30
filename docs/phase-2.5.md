# Phase 2.5 迁移

| Phase 2 来源 | 迁移后 |
| --- | --- |
| `src/iCloud.Core/ICloudClient.cs` | `src/Skykeep.Sdk/ICloudClient.cs`，同步实现移至同目录 `SyncService.cs` |
| `src/iCloud.Core/{AccountService,NotesService,RemindersService,Models}.cs` | `src/Skykeep.Sdk`，服务与模型沿用已验证实现 |
| `src/iCloud.Interop/{SkykeepSdk,WindowsSecretStore}.cs` | `src/Skykeep.Sdk/Interop`，内部命名空间为 `Skykeep.Interop` |
| `src/iCloud.Console/{Program,OfflineCheck}.cs` | `tools/Skykeep.Console`，沿用 14 项菜单 |
| `third-party/skykeep` 与原 SDK 发行文件 | `vendor/skykeep`，含原始 Bindings、DLL、归档、许可证与校验 |
| Phase 2 离线数据库测试 | `tests/NativeDatabaseSmoke`，按固定版本使用独立假账户数据 |
| Phase 2 验证说明 | SDK README 和本说明；Floud README 负责应用层构建 |

Floud 应用的 `Floud.Core` 通过 `PackageReference` 精准依赖 `Skykeep.Windows.SDK` `0.1.46`，应用入口保留原来的 `%LOCALAPPDATA%\Floud\Skykeep` 路径。Phase 2.5 是迁移里程碑，Floud 应用版本可以独立演进。通用控制台默认启用自己的资料路径。

## 内容与同步限制

- Notes 返回正文、UTF-16 格式范围、清单、链接、附件标识及元数据。表格行列结构未公开。上游的 `note_save` 根据旧正文保留格式，无法安全重写的文档可被拒绝。此包公开只读数据接口，真实富文本往返编辑待单独验证。
- Reminders 返回父任务、重复标记、优先级、日期、是否全天、旗标等字段。完整重复规则、标签及位置提醒未公开。单条读取由本地列表或智能视图查找。
- 同步状态保存在进程中。当前 `UnsentChanges` 是跨服务计数，服务级等待数来自同步报告。专用拉取、分服务的即时队列统计及原生操作取消仍需要上游接口。

## 可重复的验证

`eng/Pack-And-Test.ps1` 校验固定原生资产，运行控制台离线检查，检查 NuGet ZIP 内容，然后用临时项目分别验证纯 PackageReference 与 `win-x64` 发布。CI 传入 `-SkipCredentialCheck`，可在桌面用户会话中运行完整命令验证 Credential Manager。此测试会创建并删除一条临时测试条目。

可选的 SQLite 验证依赖本机 Python。它使用唯一临时资料目录、假凭据和新进程，验证惰性创建数据库、SQLite 完整性与本地登出清理。仅在 Windows 桌面会话运行。

```powershell
dotnet build ./tests/NativeDatabaseSmoke -c Release
python ./tests/NativeDatabaseSmoke/check.py
```

真实 Apple ID 登录、2FA、跨重启真实会话恢复、ADP 与云端数据读取由本人手动复测。该迁移没有真实账户数据或写入验证。

本机验证通过了 SDK、控制台和 Floud 的 Release 构建、独立消费者从本地源还原和调用、`win-x64` 发布时原生 DLL 自动复制及哈希比对，以及两种离线凭据检查。临时资料库迁移到 schema 59，`PRAGMA quick_check` 返回 `ok`。两个 Actions 文件已本地解析，尚未在 GitHub runner 执行。
