using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Skykeep.Sdk;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--offline-check"] or ["--offline-check", "--skip-credential-check"])
    return await OfflineCheck.RunAsync(checkCredentials: args.Length == 1);
if (args.Length != 0 && args is not ["--state-directory", { Length: > 0 }])
{
    Console.Error.WriteLine("用法：Skykeep.Console [--offline-check | --state-directory <path>]");
    return 2;
}

await using var client = new ICloudClient(args.Length == 2 ? args[1] : null);
var account = client.Account;
var notes = client.Notes;
var reminders = client.Reminders;
var json = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    Converters = { new JsonStringEnumConverter() }
};

while (true)
{
    Console.WriteLine("""

        1  查看 SDK 版本           8  列出 / 搜索备忘录
        2  初始化后端              9  查看备忘录和附件信息
        3  检查 iCloud 连通性      10  同步提醒事项
        4  登录 / 继续双重认证    11  列出提醒事项列表和计数
        5  恢复登录会话           12  列出 / 查看提醒事项
        6  同步备忘录             13  退出登录
        7  列出备忘录文件夹       14  退出程序
        """);
    try
    {
        switch (Read("选择"))
        {
            case "1": Console.WriteLine(await account.GetSdkVersionAsync()); break;
            case "2":
                await account.InitializeAsync();
                Console.WriteLine($"后端已初始化。状态目录：{client.StateDirectory}");
                Console.WriteLine($"SDK 检测到可恢复的会话：{await account.HasSessionAsync()}");
                break;
            case "3":
                Console.WriteLine(await account.CheckAppleReachabilityAsync()
                    ? "Apple 的 iCloud 验证端点有响应。"
                    : "SDK 无法访问 Apple 的 iCloud 验证端点。");
                break;
            case "4":
                RequireInteractiveInput();
                if (Read("输入 C 继续已发起的双重认证，回车开始登录") == "C")
                {
                    await ResolveSessionAsync(SessionRoute.VerificationCode);
                    break;
                }
                string appleId = Required("Apple ID");
                var route = await account.SignInAsync(appleId, ReadSecret("Apple ID 密码"));
                await ResolveSessionAsync(route);
                break;
            case "5": await ResolveSessionAsync(await account.RestoreSessionAsync()); break;
            case "6": await SynchronizeAsync(notes.SyncAsync, () => notes.SyncStatus); break;
            case "7": Show(await notes.GetFoldersAsync()); break;
            case "8":
                if (Read("输入 S 搜索，回车按文件夹浏览") == "S")
                    Show(await notes.SearchAsync(Required("关键词")));
                else
                    Show(await notes.GetNotesAsync(Optional("文件夹 ID（回车查看全部）")));
                break;
            case "9":
                var note = await notes.GetNoteAsync(Required("备忘录 ID"));
                Show(note);
                if (note.Spans.Any(span => span.AttachmentId is not null)
                    && Optional("输入正文中的附件 ID 查看信息，回车返回") is { } attachmentId)
                    Show(await notes.GetAttachmentAsync(attachmentId));
                break;
            case "10": await SynchronizeAsync(reminders.SyncAsync, () => reminders.SyncStatus); break;
            case "11":
                Show(await reminders.GetListsAsync());
                Show(await reminders.GetCountsAsync());
                Console.WriteLine($"SDK 跨服务未发送总数：{await reminders.GetUnsentChangesAsync()}");
                break;
            case "12": await ShowRemindersAsync(); break;
            case "13":
                await account.SignOutAsync();
                Console.WriteLine("已退出本机登录。");
                break;
            case "14":
            case null:
                return 0;
            default: Console.WriteLine("请选择 1–14。"); break;
        }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(ErrorMessage(error));
    }
}

async Task ResolveSessionAsync(SessionRoute route)
{
    if (route == SessionRoute.SignIn)
    {
        Console.WriteLine("需要登录 Apple ID。");
        return;
    }

    if (route == SessionRoute.VerificationCode)
    {
        RequireInteractiveInput();
        if (!await VerifyAsync())
            return;
    }

    Console.WriteLine("本地资料库可用。可同步检查云端访问。");
}

async Task<bool> VerifyAsync()
{
    ulong? smsPhone = null;
    while (true)
    {
        var options = await account.GetVerificationOptionsAsync();
        try
        {
            if (options.SecurityKeyRequired)
            {
                Console.WriteLine("该账户要求硬件安全密钥，当前 SDK 暂未支持。");
                return false;
            }

            Console.WriteLine($"受信任设备数：{options.TrustedDevices}");
            if (options.TooManyCodesSent)
                Console.WriteLine("Apple 暂时限制重新发送。已有验证码仍可提交。");
            Show(options.Phones);
            string? action = Read("1 受信任设备验证码 | 2 重发到设备 | 3 发送短信 | 4 提交短信验证码 | 0 返回");
            switch (action)
            {
                case "1":
                    await account.SubmitTrustedDeviceCodeAsync(ReadSecret("六位验证码"));
                    return true;
                case "2":
                    await account.ResendToTrustedDevicesAsync();
                    break;
                case "3":
                    ulong id = ReadPhoneId(options);
                    await account.SendSmsAsync(id);
                    smsPhone = id;
                    Console.WriteLine("短信已请求。收到后选择 4 提交。");
                    break;
                case "4":
                    await account.SubmitSmsCodeAsync(smsPhone ?? ReadPhoneId(options), ReadSecret("六位短信验证码"));
                    return true;
                case "0":
                case null:
                    return false;
                default:
                    Console.WriteLine("请选择 0–4。");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception error) when (error is SkykeepException or ArgumentException)
        {
            Console.Error.WriteLine(ErrorMessage(error));
        }
    }
}

async Task SynchronizeAsync(Func<Task<SyncResult>> sync, Func<SyncStatus> status)
{
    Console.WriteLine("同步中…");
    var result = await sync();
    Show(status());
    if (!result.Paused)
        return;

    Show(await account.GetReadAccessAsync());
    switch (Read("高级数据保护等待批准。输入 A 请求读取授权，F 查询批准进度，回车返回"))
    {
        case "A": Show(await account.RequestReadAccessAsync()); break;
        case "F": Show(await account.FollowReadAccessAsync()); break;
    }
}

async Task ShowRemindersAsync()
{
    string? choice = Read("1 全部未完成 | 2 今天 | 3 计划 | 4 旗标 | 5 已完成 | 6 指定列表 | 7 详情 | 8 全部含已完成");
    if (choice == "6")
    {
        string listId = Required("列表 ID");
        bool completed = Read("包含已完成项？输入 Y 确认") == "Y";
        Show(await reminders.GetListRemindersAsync(listId, completed));
    }
    else if (choice == "7")
    {
        string id = Required("提醒事项 ID");
        var reminder = await reminders.FindReminderAsync(id, Optional("列表 ID（可选）"));
        if (reminder is null)
            Console.WriteLine("本地资料库中未找到该提醒事项。");
        else
            Show(reminder);
    }
    else if (choice == "8")
    {
        Show(await reminders.GetAllRemindersAsync());
    }
    else if (int.TryParse(choice, out int view) && view is >= 1 and <= 5)
    {
        Show(await reminders.GetRemindersAsync((ReminderView)(view - 1)));
    }
    else
    {
        Console.WriteLine("请选择 1–8。");
    }
}

static ulong ReadPhoneId(VerificationOptions options) =>
    ulong.TryParse(Required("受信任号码 ID"), out ulong id) && options.Phones.Any(phone => phone.Id == id)
        ? id : throw new ArgumentException("请输入 Apple 提供的受信任号码 ID。");

void Show<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, json));

static string? Read(string label)
{
    Console.Write($"{label} > ");
    return Console.ReadLine()?.Trim();
}

static string? Optional(string label) => Read(label) is { Length: > 0 } value ? value : null;
static string Required(string label) => Optional(label) ?? throw new ArgumentException("请输入所需内容。");

static void RequireInteractiveInput()
{
    if (Console.IsInputRedirected)
        throw new InvalidOperationException("请在本地交互式终端输入密码和验证码。");
}

static string ReadSecret(string label)
{
    RequireInteractiveInput();
    Console.Write($"{label}（输入隐藏，Esc 返回） > ");
    var buffer = new List<char>();
    try
    {
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    return new string(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer));
                case ConsoleKey.Escape:
                    throw new OperationCanceledException();
                case ConsoleKey.Backspace when buffer.Count > 0:
                    buffer[^1] = '\0';
                    buffer.RemoveAt(buffer.Count - 1);
                    break;
                default:
                    if (!char.IsControl(key.KeyChar))
                        buffer.Add(key.KeyChar);
                    break;
            }
        }
    }
    finally
    {
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer).Clear();
        Console.WriteLine();
    }
}

static string ErrorMessage(Exception error) => error switch
{
    OperationCanceledException => "已返回。",
    DllNotFoundException or BadImageFormatException or TypeInitializationException or EntryPointNotFoundException
        => "SDK 加载失败。请检查 Windows x64 进程和程序目录内配套的 DLL。",
    SkykeepException or ArgumentException or InvalidOperationException or PlatformNotSupportedException
        => error.Message,
    _ => $"操作失败（{error.GetType().Name}）。"
};
