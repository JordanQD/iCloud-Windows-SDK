#if SKYKEEP_NOTES_EXTENDED
using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed record NoteTable(string AttachmentId, IReadOnlyList<IReadOnlyList<string>> Rows);
public sealed record OpenedNote(string Text, IReadOnlyList<NoteSpan> Spans);
public sealed record AddedNoteAttachment(string Id, string Uti, ulong OffsetUtf16);
public enum NoteTableAxis { Row, Column }

public sealed partial class NotesService
{
    /// <summary>Creates a note and queues its initial formatting in the same local transaction.</summary>
    public Task<string> CreateFormattedAsync(string text, IReadOnlyList<NoteSpan> spans, string? folderId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(spans);
        if (folderId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        var formatting = spans.Select(ToNativeSpan).ToArray();
        return client.WriteAsync(account => account.NoteCreateFormatted(folderId, text, formatting));
    }

    /// <summary>Queues a rich-text edit. Spans must cover the UTF-16 text, including unformatted ranges.</summary>
    public Task SaveFormattedAsync(NoteDocument original, string text, IReadOnlyList<NoteSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spans);
        var expected = original.Spans.Select(ToNativeSpan).ToArray();
        var formatting = spans.Select(ToNativeSpan).ToArray();
        return client.WriteAsync(account => account.NoteSaveFormatted(
            original.Id, original.Text, expected, original.ModifiedUnixSeconds, text, formatting));
    }

    /// <summary>Reads table data from the cache or fetches the table attachment from iCloud.</summary>
    public Task<NoteTable?> GetTableAsync(string attachmentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        return client.ReadAsync<NoteTable?>(account => account.NoteTableCells(attachmentId) is { } rows
            ? MapTable(attachmentId, rows)
            : null);
    }

    /// <summary>Writes a cell directly to iCloud and returns the resulting table.</summary>
    public Task<NoteTable> SetTableCellAsync(string attachmentId, uint row, uint column, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return WriteTableAsync(attachmentId, new NTableChange.SetCell(row, column, text));
    }

    /// <summary>Experimental. Inserts a row or column directly in iCloud. Use a disposable test note.</summary>
    public Task<NoteTable> InsertTableLineExperimentalAsync(string attachmentId, NoteTableAxis axis, uint index) =>
        WriteTableAsync(attachmentId, new NTableChange.InsertLine(IsColumn(axis), index));

    /// <summary>Experimental. Removes a row or column directly in iCloud. Use a disposable test note.</summary>
    public Task<NoteTable> RemoveTableLineExperimentalAsync(string attachmentId, NoteTableAxis axis, uint index) =>
        WriteTableAsync(attachmentId, new NTableChange.RemoveLine(IsColumn(axis), index));

    /// <summary>Uploads and inserts a file directly in iCloud at a UTF-16 position of the supplied note.</summary>
    public Task<AddedNoteAttachment> AddAttachmentAsync(NoteDocument original, string filePath, uint offsetUtf16)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (offsetUtf16 > original.Text.Length ||
            (offsetUtf16 < original.Text.Length && char.IsLowSurrogate(original.Text[(int)offsetUtf16])))
            throw new ArgumentOutOfRangeException(nameof(offsetUtf16));
        var path = Path.GetFullPath(filePath);
        return client.WriteAsync(account =>
        {
            var result = account.NoteAddFile(original.Id, path, original.Text, offsetUtf16);
            return new AddedNoteAttachment(result.Id, result.Uti, result.Offset);
        });
    }

    /// <summary>Queues removal of a single attachment reference in the displayed note.</summary>
    public Task RemoveAttachmentAsync(NoteDocument original, string attachmentId)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        var expected = original.Spans.Select(ToNativeSpan).ToArray();
        return client.WriteAsync(account => account.NoteRemoveAttachment(
            original.Id, attachmentId, original.Text, expected, original.ModifiedUnixSeconds));
    }

    /// <summary>Refreshes a selected note unless its local edits still need to be uploaded.</summary>
    public Task<bool> RefreshNoteFromCloudAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account => account.NoteRefreshFromIcloud(id));
    }

    /// <summary>Writes a single checklist item to Apple and refreshes the selected note.</summary>
    public Task<NoteDocument> SetChecklistItemInCloudAsync(NoteDocument original, uint offsetUtf16, bool completed)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        if (offsetUtf16 >= original.Text.Length || offsetUtf16 > 0 && original.Text[(int)offsetUtf16 - 1] != '\n')
            throw new ArgumentOutOfRangeException(nameof(offsetUtf16));
        int start = (int)offsetUtf16;
        int newline = original.Text.IndexOf('\n', start);
        string line = original.Text[start..(newline < 0 ? original.Text.Length : newline)];
        return client.WriteAsync(account =>
        {
            var current = MapDocument(account.Note(original.Id));
            if (current.Locked || !current.SdkEditable || current.Text != original.Text
                || current.ModifiedUnixSeconds != original.ModifiedUnixSeconds
                || !current.Spans.SequenceEqual(original.Spans))
                throw new InvalidOperationException("The cached note changed. Reload it before saving.");
            account.NoteCheckInIcloud(original.Id, offsetUtf16, completed, line);
            return MapDocument(account.Note(original.Id));
        });
    }

    public Task<string> ExportMarkdownAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account => account.NoteExportMarkdown(id));
    }

    public Task<string?> GetNotePasswordHintAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account => account.NotePasswordHint(id));
    }

    /// <summary>Opens a password-protected note for reading, without storing decrypted contents.</summary>
    public Task<OpenedNote> OpenLockedNoteAsync(string id, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrEmpty(password);
        return client.ReadAsync(account =>
        {
            var opened = account.NoteOpenLocked(id, password);
            return new OpenedNote(opened.Text, Array.AsReadOnly(Array.ConvertAll(opened.Spans, MapSpan)));
        });
    }

    public Task CreateSubfolderAsync(string parentFolderId, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentFolderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.NoteCreateSubfolder(parentFolderId, title));
    }

    /// <summary>Returns the first picture, drawing, or document-preview attachment ID for every note that has one.</summary>
    public Task<IReadOnlyDictionary<string, string>> GetFirstPicturesAsync() =>
        client.ReadAsync<IReadOnlyDictionary<string, string>>(account =>
            account.NoteFirstPictures().ToDictionary(
                entry => entry.NoteGuid,
                entry => entry.AttachmentId,
                StringComparer.Ordinal));

    /// <summary>Renders a downloaded Apple Notes drawing PNG into a transparent light- or dark-theme ink PNG.</summary>
    public Task RenderDrawingInkAsync(string sourcePath, string destinationPath, bool darkMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string src = Path.GetFullPath(sourcePath);
        string dst = Path.GetFullPath(destinationPath);
        return client.ReadAsync(account =>
        {
            account.NoteRenderDrawingInk(src, dst, darkMode);
            return true;
        });
    }

    private Task<NoteTable> WriteTableAsync(string id, NTableChange change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => MapTable(id, account.NoteTableWrite(id, change)));
    }

    private static NoteTable MapTable(string id, string[][] rows) =>
        new(id, Array.AsReadOnly(Array.ConvertAll(rows, row => (IReadOnlyList<string>)Array.AsReadOnly(row))));

    private static bool IsColumn(NoteTableAxis axis) => axis switch
    {
        NoteTableAxis.Row => false,
        NoteTableAxis.Column => true,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    private static NSpan ToNativeSpan(NoteSpan span) => new(
        span.StartUtf16, span.LengthUtf16, span.Style, span.Indent, span.Checked, span.Bold, span.Italic,
        span.Underline, span.Strike, span.Link, span.AttachmentId, span.Quote, span.Emphasis, span.ListStart);
}
#endif
