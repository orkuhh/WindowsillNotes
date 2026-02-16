namespace WindowsillNotes.Data;

internal sealed record NoteSummary(long Id, string Title, DateTimeOffset UpdatedUtc);

internal sealed record NoteDetail(long Id, string Title, string Markdown, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc);

internal sealed record NotesPage(
    IReadOnlyList<NoteSummary> Items,
    long? NextCursorId,
    DateTimeOffset? NextCursorUpdatedUtc,
    bool HasMore);