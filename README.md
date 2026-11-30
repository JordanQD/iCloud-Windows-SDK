# Skykeep Windows SDK

面向 Windows x64 和 .NET 8+ 的 iCloud 服务层。NuGet 包 `Skykeep.Windows.SDK` **0.1.46** 对应 Skykeep **v0.1.46**、上游提交 `295949025d49891203b4a2ee45dffe6392171da4` 和 UniFFI C# 生成器 `v0.12.0+v0.32.0`。包内自带对应原生 DLL。 [上游源码](https://github.com/YashwanthKamireddi/Skykeep/tree/295949025d49891203b4a2ee45dffe6392171da4)

## 使用本地 NuGet

在 Windows x64 的 PowerShell 中运行以下命令。完整验证使用当前 Windows 用户的凭据管理器创建并删除一条随机命名的测试凭据。

```powershell
./eng/Pack-And-Test.ps1
```

产物为 `artifacts/nuget/Skykeep.Windows.SDK.0.1.46.nupkg`，同目录包含 `BUILD-INFO.txt` 和 `SHA256SUMS.txt`。如果只需打包，可运行 `dotnet pack ./src/Skykeep.Sdk -c Release -o ./artifacts/nuget`。

在应用的 `NuGet.Config` 中添加该产物所在目录作为包源，然后添加引用。应用应使用 x64 进程，发布时可指定 `-r win-x64`。NuGet 从 `runtimes/win-x64/native` 解析原生库。 [NuGet 原生库约定](https://learn.microsoft.com/en-us/nuget/create-packages/native-files-in-net-packages)

```xml
<PropertyGroup>
  <TargetFramework>net8.0</TargetFramework>
  <PlatformTarget>x64</PlatformTarget>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Skykeep.Windows.SDK" Version="[0.1.46]" />
</ItemGroup>
```

```csharp
using Skykeep.Sdk;

await using var client = new ICloudClient();
await client.Account.InitializeAsync();
Console.WriteLine(await client.Account.GetSdkVersionAsync());
```

## 公共接口

| 入口 | 用途 |
| --- | --- |
| `ICloudClient` | 拥有原生账户，公开 `Account`、`Notes`、`Reminders`、`Sync`，退出时调用 `DisposeAsync` |
| `AccountService` | SDK 初始化和版本、Apple 连通性、登录、设备验证码、短信验证码、会话恢复、退出登录和高级数据保护读取授权 |
| `NotesService` | 文件夹、备忘录列表、详情、搜索、附件元数据、同步与状态 |
| `RemindersService` | 列表、指定清单、全部与智能视图、详情、计数、未发送总数、同步与状态 |
| `SyncService` | `SyncNotesAsync()`、`SyncRemindersAsync()`、`NotesStatus`、`RemindersStatus`；业务服务上的同步方法使用同一入口 |
| `SkykeepException` 和公共模型 | 将 SDK 错误、账户路由、同步结果、备忘录格式和提醒事项字段提供给调用方 |

默认资料目录为 `%LOCALAPPDATA%\Skykeep.Windows.SDK`。应用可传入自己的稳定目录。Windows 原生引擎使用当前用户的 Windows Credential Manager 保存会话，目录参与凭据寻址。保持原目录可延续应用已保存的会话。C# `SecretStore` 也使用 Credential Manager，作为 SDK 的 `Start` 回调。备忘录与提醒事项缓存在 SDK 建立的 `libraries/<account-tag>/library.db`。

每个会话资料目录使用一个客户端。异步方法通过同一个串行入口执行原生调用，释放会等待当前操作完成。原生接口不提供取消。同步前检查本地发送队列，计数为零才进入 SDK 原生同步。生成的 UniFFI Bindings 保持内部可见性。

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

包内附带上游 GPL-3.0 许可证和对应源码归档 `sources/skykeep-source.zip`、生成后的 C# Bindings、托管服务源码及原生构建工作流。原始 `RView.CompletedOnly` 兼容补丁及原生绑定的哈希保持一致。

## CI 与分发

- `pack-dotnet-sdk.yml` 使用仓库内已验证的预编译文件。C# 变更走这一条流程，依次构建服务、运行无账户 smoke、打包、验证独立消费项目并上传产物。
- `build-windows-sdk.yml` 保留手动触发、上游固定提交、Rust 构建和生成器缓存、Bindings 生成、兼容补丁和原始产物上传。追加步骤使用本次生成的一对 DLL 和 Bindings 打成 NuGet。
- 两条流程都只上传 Actions artifact。后续可将同一 `.nupkg` 与版本信息作为 GitHub Release 附件，或由独立发布作业上传到 GitHub Packages。启用后者时可使用 `https://nuget.pkg.github.com/JordanQD/index.json`，在发布作业单独配置 `packages: write`。应用的 Package ID 与精准版本约束可保持不变。

[迁移清单与后端限制](docs/phase-2.5.md)
