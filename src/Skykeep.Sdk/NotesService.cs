using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed partial class NotesService
{
    private readonly ICloudClient client;

    internal NotesService(ICloudClient client) => this.client = client;

    public SyncStatus SyncStatus => client.Sync.NotesStatus;

    public Task<SyncResult> SyncAsync() => client.Sync.SyncNotesAsync();

    public Task<SyncResult> SyncAsync(bool uploadPendingChanges) =>
        client.Sync.SyncNotesAsync(uploadPendingChanges);

    public Task<IReadOnlyList<NoteFolder>> GetFoldersAsync() => client.ReadAsync<IReadOnlyList<NoteFolder>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.NoteFolders(), MapFolder)));

    public Task<IReadOnlyList<NoteSummary>> GetNotesAsync(string? folderId = null) =>
        client.ReadAsync<IReadOnlyList<NoteSummary>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.Notes(folderId), MapSummary)));

    public Task<IReadOnlyList<NoteSummary>> SearchAsync(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        return client.ReadAsync<IReadOnlyList<NoteSummary>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.SearchNotes(query), MapSummary)));
    }

    public Task<NoteDocument> GetNoteAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account => MapDocument(account.Note(id)));
    }

    /// <summary>
    /// Unlocks a password-protected note for reading in the current session. Pass <see langword="null"/> for
    /// <paramref name="password"/> to try passwords already remembered in memory during this session.
    /// </summary>
    public Task<NoteUnlockResult> UnlockNoteAsync(string id, string? password = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account => account.NoteUnlock(id, password) switch
        {
            NUnlock.Opened opened => new NoteUnlockResult(true, MapDocument(opened.Doc)),
            NUnlock.Password needed => new NoteUnlockResult(false, null, needed.Hint),
            _ => throw new InvalidOperationException("Unexpected unlock response from engine.")
        });
    }

    /// <summary>Wipes all remembered Notes passwords from memory and re-locks every locked note.</summary>
    public Task LockAllNotesAsync() => client.ReadAsync(account =>
    {
        account.NotesLockNow();
        return true;
    });

    private static NoteFolder MapFolder(NFolder folder)
    {
        var mapped = new NoteFolder(folder.Guid, folder.Title, folder.ParentGuid, folder.Count, folder.Trash);
#if SKYKEEP_NOTES_EXTENDED
        mapped = mapped with { SharedBy = folder.SharedBy };
#endif
        return mapped;
    }

    private static NoteDocument MapDocument(NDoc note)
    {
        var mapped = new NoteDocument(note.Guid, note.FolderGuid, note.Title, note.Text,
            Array.AsReadOnly(Array.ConvertAll(note.Spans, MapSpan)),
            note.Pinned, note.Locked, note.Editable, note.ModifiedAt);
#if SKYKEEP_NOTES_EXTENDED
        mapped = mapped with { CreatedUnixSeconds = note.CreatedAt, SharedBy = note.SharedBy };
#endif
        return mapped;
    }

    private static NoteSpan MapSpan(NSpan span)
    {
        var mapped = new NoteSpan(span.Start, span.Length, span.Style, span.Indent, span.Checked, span.Bold, span.Italic,
            span.Underline, span.Strike, span.Link, span.Attachment, span.Quote, span.Emphasis);
#if SKYKEEP_NOTES_EXTENDED
        mapped = mapped with { ListStart = span.ListStart };
#endif
        return mapped;
    }

    public Task<NoteAttachment> GetAttachmentAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account =>
        {
            var attachment = account.NoteAttachment(id);
            var mapped = new NoteAttachment(attachment.Id, attachment.Kind, attachment.Name, attachment.Uti,
                attachment.Size, attachment.HasPreview, attachment.Title)
            {
                Url = attachment.Url,
            };
#if SKYKEEP_NOTES_EXTENDED
            mapped = mapped with { Width = attachment.Width, Height = attachment.Height };
#endif
            return mapped;
        });
    }

    /// <summary>Creates a plain-text note locally and queues it for upload.</summary>
    public Task<string> CreateNoteAsync(string text, string? folderId = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (folderId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        return client.WriteAsync(account => account.NoteCreate(folderId, text));
    }

    /// <summary>Saves plain text if the locally cached note still matches the supplied snapshot.</summary>
    public Task SavePlainTextAsync(NoteDocument original, string text)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        ArgumentNullException.ThrowIfNull(text);
        return client.WriteAsync(account =>
        {
            var current = account.Note(original.Id);
            if (current.Locked || !current.Editable || current.Spans.Any(span =>
                span.Style is not null || span.Indent != 0 || span.Checked is not null ||
                span.Bold || span.Italic || span.Underline || span.Strike || span.Link is not null ||
                span.Attachment is not null || span.Quote || span.Emphasis is not null))
                throw new InvalidOperationException("This note cannot be edited as plain text.");
            if (current.ModifiedAt != original.ModifiedUnixSeconds || current.Text != original.Text)
                throw new InvalidOperationException("The cached note changed. Reload it before saving.");
            account.NoteSave(original.Id, original.Text, text);
        });
    }

    public Task MoveNoteAsync(string id, string? folderId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (folderId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        return client.WriteAsync(account => account.NoteMove(id, folderId));
    }

    public Task SetPinnedAsync(string id, bool pinned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.NotePin(id, pinned));
    }

    /// <summary>Queues a move to Recently Deleted. A note already there cannot be purged through this method.</summary>
    public Task MoveToTrashAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account =>
        {
            var note = account.Note(id);
            if (note.FolderGuid == "TrashFolder-CloudKit" ||
                account.NoteFolders().Any(folder => folder.Trash && folder.Guid == note.FolderGuid))
                throw new InvalidOperationException("The note is already in Recently Deleted.");
            account.NoteDelete(id, note.FolderGuid);
        });
    }

    /// <summary>Creates a top-level folder directly in iCloud and refreshes the cache.</summary>
    public Task CreateFolderAsync(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.NoteFolderCreate(title));
    }

    public Task RenameFolderAsync(string id, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.NoteFolderRename(id, title));
    }

    /// <summary>Deletes an iCloud folder, moving its notes and its descendants' notes to Recently Deleted.</summary>
    public Task DeleteFolderAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.NoteFolderDelete(id));
    }

    private static NoteSummary MapSummary(NItem note)
    {
        var mapped = new NoteSummary(note.Guid, note.FolderGuid, note.Title,
            note.Snippet, note.ModifiedAt, note.Pinned, note.Locked);
#if SKYKEEP_NOTES_EXTENDED
        mapped = mapped with { CreatedUnixSeconds = note.CreatedAt, SharedBy = note.SharedBy };
#endif
        return mapped;
    }
}
