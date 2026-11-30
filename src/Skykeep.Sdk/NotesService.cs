using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed class NotesService
{
    private readonly ICloudClient client;

    internal NotesService(ICloudClient client) => this.client = client;

    public SyncStatus SyncStatus => client.Sync.NotesStatus;

    public Task<SyncResult> SyncAsync() => client.Sync.SyncNotesAsync();

    public Task<IReadOnlyList<NoteFolder>> GetFoldersAsync() => client.ReadAsync<IReadOnlyList<NoteFolder>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.NoteFolders(), folder =>
            new NoteFolder(folder.Guid, folder.Title, folder.ParentGuid, folder.Count, folder.Trash))));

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
        return client.ReadAsync(account =>
        {
            var note = account.Note(id);
            var spans = Array.AsReadOnly(Array.ConvertAll(note.Spans, span => new NoteSpan(
                span.Start, span.Length, span.Style, span.Indent, span.Checked, span.Bold, span.Italic,
                span.Underline, span.Strike, span.Link, span.Attachment, span.Quote, span.Emphasis)));
            return new NoteDocument(note.Guid, note.FolderGuid, note.Title, note.Text, spans,
                note.Pinned, note.Locked, note.Editable, note.ModifiedAt);
        });
    }

    public Task<NoteAttachment> GetAttachmentAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account =>
        {
            var attachment = account.NoteAttachment(id);
            return new NoteAttachment(attachment.Id, attachment.Kind, attachment.Name, attachment.Uti,
                attachment.Size, attachment.HasPreview, attachment.Title);
        });
    }

    private static NoteSummary MapSummary(NItem note) => new(note.Guid, note.FolderGuid, note.Title,
        note.Snippet, note.ModifiedAt, note.Pinned, note.Locked);
}
