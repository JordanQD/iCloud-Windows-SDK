using Skykeep.Sdk;

if (typeof(ICloudClient).Assembly.GetExportedTypes().Any(type => type.Namespace != "Skykeep.Sdk"))
    throw new InvalidDataException("The SDK assembly exports a type outside its public namespace.");

var profile = Directory.CreateTempSubdirectory("Skykeep-package-smoke-");
try
{
    await using var client = new ICloudClient(profile.FullName);
    string actualVersion = await client.Account.GetSdkVersionAsync();
    if (actualVersion != args[0])
        throw new InvalidDataException($"Unexpected native version {actualVersion}.");

    await client.Account.InitializeAsync();
    if (await client.Account.HasSessionAsync()
        || client.Sync.NotesStatus.Phase != SyncPhase.Idle
        || client.Sync.RemindersStatus.Phase != SyncPhase.Idle)
        throw new InvalidDataException("The SDK did not start with an empty profile and idle sync.");

    var note = new NoteDocument("offline-note", null, "Test", "Before", [], false, false, true, null);
    Func<Task>[] writes =
    [
        () => client.Notes.CreateNoteAsync("Offline test"),
        () => client.Notes.SavePlainTextAsync(note, "After"),
        () => client.Notes.MoveToTrashAsync(note.Id),
        () => client.Notes.RestoreFromTrashAsync(note.Id),
        () => client.Notes.DeletePermanentlyAsync(note.Id),
        () => client.Notes.SetChecklistItemAsync(note, 0, true),
        () => client.Notes.CreateFolderAsync("Offline test"),
        () => client.Reminders.CreateReminderAsync("offline-list", "Offline test"),
        () => client.Reminders.UpdateReminderAsync("offline-reminder", new ReminderUpdate(ClearNotes: true)),
        () => client.Reminders.SetCompletedAsync("offline-reminder", true),
        () => client.Reminders.DeleteListAsync("offline-list"),
        () => client.Sync.SyncNotesAsync(uploadPendingChanges: true),
        () => client.Sync.SyncRemindersAsync(uploadPendingChanges: true),
    ];
    foreach (var write in writes)
    {
        try
        {
            await write();
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith("请先登录", StringComparison.Ordinal))
        {
            continue;
        }
        throw new InvalidDataException("A public write or upload operation accepted an unauthenticated session.");
    }

    string[] extendedNotesApis =
    [
        "CreateFormattedAsync", "SaveFormattedAsync", "GetTableAsync", "SetTableCellAsync",
        "InsertTableLineExperimentalAsync", "RemoveTableLineExperimentalAsync",
        "AddAttachmentAsync", "RemoveAttachmentAsync", "ExportMarkdownAsync", "GetNotePasswordHintAsync", "OpenLockedNoteAsync",
        "CreateSubfolderAsync", "RefreshNoteFromCloudAsync", "SetChecklistItemInCloudAsync"
    ];
    var hasExtendedNotes = args.Length == 2 && args[1] == "notes-extended";
    if (extendedNotesApis.Any(name => (typeof(NotesService).GetMethod(name) is not null) != hasExtendedNotes))
        throw new InvalidDataException("The installed package does not expose the expected Notes capability set.");

    Console.WriteLine($"PASS PackageReference, native engine {actualVersion}, account initialization and write/upload session guards");
}
finally
{
    profile.Delete(recursive: true);
}
