namespace Skykeep.Sdk;

public enum SessionRoute { Library, VerificationCode, SignIn }
public enum ReadAccessState { Open, Waiting, Needed }
public enum ReminderView { All, Today, Scheduled, Flagged, Completed }
public enum SyncPhase { Idle, Running, Completed, Paused, Failed }
public enum SessionHealth { Alive, Away, Code, SignIn, SignedOut }
public enum SessionStanding { Open, WebAccessOff, Terms, Repair, Unknown }
public enum PushWindowPresence { Focused, Open, Hidden }
public enum PushEventKind { Changed, ChannelUp, ChannelDown, ReauthRequired, Timeout, Stopped }

public sealed record TrustedPhone(ulong Id, string MaskedNumber);
public sealed record VerificationOptions(ulong TrustedDevices, IReadOnlyList<TrustedPhone> Phones,
    bool TooManyCodesSent, bool SecurityKeyRequired);
public sealed record ReadAccess(ReadAccessState State, IReadOnlyList<string> Services, string? Problem);
public sealed record AccountInfo(string? AppleId, string? AccountName, string? AccountEmail,
    string? AccountTag, string WebOrigin, bool IsRegional, SessionStanding Standing);
public sealed record AccountProfileInfo(string? Name, string? Email, string? MeCardId);
public sealed record PendingChange(long Id, string Service, string RecordId, string Kind,
    string What, long Attempts);
public sealed record PushNotification(PushEventKind Kind, string? Service = null, string? Reason = null);

public sealed record NoteFolder(string Id, string Title, string? ParentId, uint Count, bool Trash)
{
    public string? SharedBy { get; init; }
}
public sealed record NoteSummary(string Id, string? FolderId, string Title, string? Snippet,
    long? ModifiedUnixSeconds, bool Pinned, bool Locked)
{
    public long? CreatedUnixSeconds { get; init; }
    public string? SharedBy { get; init; }
}
public sealed record NoteSpan(uint StartUtf16, uint LengthUtf16, uint? Style, uint Indent, bool? Checked,
    bool Bold, bool Italic, bool Underline, bool Strike, string? Link, string? AttachmentId, bool Quote,
    uint? Emphasis)
{
    /// <summary>Explicit starting number of an ordered list, when supplied by the engine.</summary>
    public uint? ListStart { get; init; }
}
public sealed record NoteDocument(string Id, string? FolderId, string Title, string Text,
    IReadOnlyList<NoteSpan> Spans, bool Pinned, bool Locked, bool SdkEditable, long? ModifiedUnixSeconds)
{
    public long? CreatedUnixSeconds { get; init; }
    public string? SharedBy { get; init; }
}
public sealed record NoteUnlockResult(bool Unlocked, NoteDocument? Document = null, string? PasswordHint = null);
public sealed record NoteAttachment(string Id, string Kind, string Name, string Uti, long? Size,
    bool HasPreview, string? Title)
{
    public string? Url { get; init; }
    public long? Width { get; init; }
    public long? Height { get; init; }
}

public sealed record ReminderList(string Id, string Title, string? Colour, uint Open)
{
    public string? Emblem { get; init; }
    public string? GroupId { get; init; }
    public bool Pinned { get; init; }
    public long? PinnedAtUnixMilliseconds { get; init; }
    public string? Sorting { get; init; }
}
public sealed record ReminderItem(string Id, string ListId, string Title, string? Notes,
    long? DueUnixSeconds, bool AllDay, bool Flagged, long Priority, long? CompletedUnixSeconds,
    string? ParentId, bool Repeats)
{
    public long? RecurFrequency { get; init; }
    public long? RecurInterval { get; init; }
    public string? TimeZone { get; init; }
    public string? SectionId { get; init; }
}
public sealed record ReminderCounts(uint Today, uint Scheduled, uint Flagged, uint All, uint Completed);

/// <summary>Only supplied fields change. The clear flags explicitly remove a note, due date, or parent subtask link.</summary>
public sealed record ReminderUpdate(string? Title = null, string? Notes = null, bool ClearNotes = false,
    long? DueUnixSeconds = null, bool? AllDay = null, bool ClearDue = false, bool? Flagged = null,
    long? Priority = null, string? ListId = null, string? ParentId = null, bool ClearParent = false);

public sealed record RefusedChange(long Id, string Service, string Kind, string What, string Reason,
    long MadeAtUnixSeconds);

public sealed record SyncResult(uint Groups, uint Items, uint Waiting, IReadOnlyList<string> Refused,
    bool Paused);
public sealed record SyncStatus(SyncPhase Phase, DateTimeOffset? FinishedAt = null,
    SyncResult? Result = null, string? Error = null);

public sealed class SkykeepException : Exception
{
    internal SkykeepException(string message) : base(message) { }
}
