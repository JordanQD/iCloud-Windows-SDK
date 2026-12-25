namespace Skykeep.Sdk;

public enum NoteAttachmentPart { File, Picture }

public sealed partial class NotesService
{
    /// <summary>Downloads an attachment to a caller-owned cache path. An existing file is reused.</summary>
    public Task DownloadAttachmentAsync(string id, NoteAttachmentPart part, string cachePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        var path = Path.GetFullPath(cachePath);
        var nativePart = part switch
        {
            NoteAttachmentPart.File => uniffi.quince_mobile.NPart.File,
            NoteAttachmentPart.Picture => uniffi.quince_mobile.NPart.Picture,
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
        return client.WriteAsync(account => account.NoteAttachmentFile(id, nativePart, path));
    }

    /// <summary>Queues a checklist change at a UTF-16 offset in the displayed note.</summary>
    public Task SetChecklistItemAsync(NoteDocument original, uint offsetUtf16, bool completed)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(original.Id);
        return client.WriteAsync(account =>
        {
            var current = MapDocument(account.Note(original.Id));
            if (current.Locked || !current.SdkEditable)
                throw new InvalidOperationException("This note is read-only.");
            if (current.Text != original.Text || current.ModifiedUnixSeconds != original.ModifiedUnixSeconds
                || !current.Spans.SequenceEqual(original.Spans))
                throw new InvalidOperationException("The cached note changed. Reload it before saving.");
            if (offsetUtf16 >= current.Text.Length)
                throw new ArgumentOutOfRangeException(nameof(offsetUtf16));
            account.NoteCheck(original.Id, offsetUtf16, completed);
        });
    }

    /// <summary>Queues recovery from Recently Deleted to the specified folder or the default Notes folder.</summary>
    public Task RestoreFromTrashAsync(string id, string? folderId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (folderId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        return client.WriteAsync(account =>
        {
            var folders = account.NoteFolders();
            if (account.Note(id).FolderGuid != "TrashFolder-CloudKit")
                throw new InvalidOperationException("This note is outside Recently Deleted.");
            if (folderId is not null && !folders.Any(folder => !folder.Trash && folder.Guid == folderId))
                throw new InvalidOperationException("The recovery folder is unavailable.");
            account.NoteMove(id, folderId);
        });
    }

    /// <summary>Queues permanent deletion of a note already in Recently Deleted.</summary>
    public Task DeletePermanentlyAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account =>
        {
            if (account.Note(id).FolderGuid != "TrashFolder-CloudKit")
                throw new InvalidOperationException("Permanent deletion requires a note in Recently Deleted.");
            account.NoteDelete(id, "TrashFolder-CloudKit");
        });
    }
}
