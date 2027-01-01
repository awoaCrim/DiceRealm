using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// The board of the party's journal, the players' own page: what they write there (note), a record of the story they keep in
// sight (clue, MemoryId), and what somebody was handed to read or look at (handout: a letter, a map). The host's rounds are not
// told of the players' notes; they are talk among themselves. To: whom alone a handout was shown; null once it is everybody's, never empty.
public sealed record TableNote(string Id, string Kind, string Title, string Text, string AuthorId, string Author, DateTimeOffset At, int Revision = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Pinned = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? To = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MemoryId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MapId = null);
// Private: only this seat and those named have it.
public sealed record TableNoteView(string Id, string Kind, string Title, string Text, string Author, bool Mine, DateTimeOffset At, int Revision, bool Pinned,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Private = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MemoryId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MapId = null);
// One taken off the board, and by whom; the last of them are kept to be put back.
public sealed record TakenNote(TableNote Note, string By, DateTimeOffset At);
public sealed record TakenNoteView(string Id, string Kind, string Title, string Text, string By, DateTimeOffset At);
// Operation: write (NoteId and its Revision to change one), remove, restore (one that was removed), pin (On), clue (MemoryId, On), show (a handout of one's own to
// everybody), give (the host's: a handout, To whom).
public sealed record TableNoteRequest(string RequestId, string Operation, string? NoteId = null, int Revision = 0, string? Title = null, string? Text = null,
    bool On = true, string? MemoryId = null, string? MapId = null, string[]? To = null);

public static class TableNotes
{
    public const string Kind = "party.note", Note = "note", Clue = "clue", Handout = "handout";
    public const int LongestText = 4000, LongestTitle = 60;
    private const int Most = 200, MostTaken = 30;

    public static TableNoteView[]? View(Campaign c) => (c.Notes ?? []).Where(n => Reads(c, n)).Select(n => Shown(c, n)).OfType<TableNoteView>()
        .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.At).ToArray() is { Length: > 0 } notes ? notes : null;
    // What this seat could put back, the last taken off first.
    public static TakenNoteView[]? Taken(Campaign c) => (c.NotesTaken ?? []).Where(t => Returns(c, t.Note)).Reverse().Select(t => Shown(c, t.Note) is { } n ? new TakenNoteView(n.Id, n.Kind, n.Title, n.Text, t.By, t.At) : null)
        .OfType<TakenNoteView>().ToArray() is { Length: > 0 } taken ? taken : null;
    private static bool Returns(Campaign c, TableNote n) => Reads(c, n) && (n.Kind != Handout || PartyEngine.IsHost(c));
    private static bool Reads(Campaign c, TableNote n) => n.To is null || PartyEngine.IsHost(c) || n.To.Contains(c.ActingActorId, StringComparer.Ordinal);
    private static TableNoteView? Shown(Campaign c, TableNote n)
    {
        // A clue reads as its record does now; one that is no longer the players' to read is off the board.
        if (n.MemoryId is { } id)
        {
            if (WorldMemories.Find(c, id) is not { } record || !WorldMemories.IsPublic(c, record)) return null;
            n = n with { Title = record.Name, Text = record.Summary };
        }
        return new(n.Id, n.Kind, n.Title, n.Text, n.Author, n.AuthorId == c.ActingActorId, n.At, n.Revision, n.Pinned,
            n.To?.Select(a => PartyEngine.Characters(c).FirstOrDefault(p => p.Id == a).Character?.Name).OfType<string>().ToArray(), n.MemoryId, n.MapId);
    }

    public static Resolution Settle(Campaign c, TableNoteRequest request)
    {
        var notes = c.Notes ??= [];
        switch (request.Operation)
        {
            case "write" when request.NoteId is { Length: > 0 }:
            {
                var (at, note) = Find(c, request.NoteId);
                if (note.Kind != Note) throw Refuse("这一条不是手写的，不能改。");
                if (note.Revision != request.Revision) throw Refuse("这条刚被别人改过，看过新的再改。");
                var (title, text) = Words(request); notes[at] = note with { Title = title, Text = text, Revision = note.Revision + 1, At = DateTimeOffset.UtcNow };
                return Done("改了一条笔记。");
            }
            case "write":
            {
                var (title, text) = Words(request); Add(c, new(Guid.NewGuid().ToString(), Note, title, text, c.ActingActorId, Writer(c), DateTimeOffset.UtcNow));
                return Done("记下了一条笔记。");
            }
            case "remove":
            {
                var (at, note) = Find(c, request.NoteId);
                // What was handed over stays in their hands; the board only lets go of what the players put there.
                if (note.Kind == Handout && !PartyEngine.IsHost(c)) throw Refuse("交到手里的东西一直留着。");
                TakeOff(c, at); return Done("拿掉了一条。");
            }
            case "restore":
            {
                int at = c.NotesTaken?.FindIndex(t => t.Note.Id == request.NoteId && Returns(c, t.Note)) ?? -1;
                if (at < 0) throw Refuse("这条已经放回去了，或者太久以前拿掉的。");
                var note = c.NotesTaken![at].Note;
                // Pinned up anew meanwhile, the record is there already.
                if (note.MemoryId is null || notes.All(n => n.MemoryId != note.MemoryId)) Add(c, note);
                c.NotesTaken.RemoveAt(at); if (c.NotesTaken.Count == 0) c.NotesTaken = null;
                return Done("放回去了。");
            }
            case "pin":
            {
                var (at, note) = Find(c, request.NoteId); notes[at] = note with { Pinned = request.On };
                return Done(request.On ? "钉住了。" : "取下来了。");
            }
            case "clue":
            {
                int at = notes.FindIndex(n => n.MemoryId == request.MemoryId);
                if (!request.On) { if (at >= 0) TakeOff(c, at); return Done("取下来了。"); }
                if (request.MemoryId is not { Length: > 0 } || WorldMemories.Find(c, request.MemoryId) is not { } record || !WorldMemories.IsPublic(c, record)) throw Refuse("找不到这条记录。");
                // Taken down before, it is the same one again.
                if (at < 0 && c.NotesTaken?.FindLast(t => t.Note.MemoryId == record.Id) is { } before) { Add(c, before.Note); c.NotesTaken.Remove(before); if (c.NotesTaken.Count == 0) c.NotesTaken = null; }
                else if (at < 0) Add(c, new(Guid.NewGuid().ToString(), Clue, record.Name, "", c.ActingActorId, Writer(c), DateTimeOffset.UtcNow, Pinned: true, MemoryId: record.Id));
                return Done("钉住了。");
            }
            case "show":
            {
                var (at, note) = Find(c, request.NoteId); if (note.To is not null) notes[at] = note with { To = null };
                return Done("给大家看了。");
            }
            case "give":
                PartyEngine.RequireHost(c); Give(c, request.Title, request.Text, request.To, request.MapId);
                return Done("发出去了。");
            default: throw new GameException("invalid_input", "没有这种操作。", 400);
        }
    }
    // Into the players' hands: the words as they stand on the paper, and the map that comes with it.
    public static TableNote Give(Campaign c, string? title, string? text, string[]? to, string? mapId)
    {
        title = title?.Trim() ?? ""; text = text?.Trim() ?? "";
        if (title.Length is < 1 or > LongestTitle || title.Any(char.IsControl) || text.Length > LongestText || Broken(text) || text.Length == 0 && mapId is null) throw Refuse($"写上名称（{LongestTitle} 字内）和原文（{LongestText} 字内），或者附一张地图。");
        var members = PartyEngine.Characters(c).Select(p => p.Id).ToArray(); // Nobody named is no word for everybody: that is said by leaving it out.
        if (to is { Length: 0 }) throw Refuse("没有写交给谁：至少写一个人；全桌都给就不写 to。");
        to = to is null ? null : [.. to.Distinct(StringComparer.Ordinal)];
        if (to?.Any(a => !members.Contains(a)) == true) throw Refuse("只能交给队伍里的人。");
        var note = new TableNote(Guid.NewGuid().ToString(), Handout, title, text, PartyEngine.HostId, "", DateTimeOffset.UtcNow, To: to?.Length == members.Length ? null : to, MapId: mapId);
        // The same letter handed over once more is the letter they have.
        if ((c.Notes ??= []).FindIndex(n => n.Kind == Handout && n.Title == note.Title && n.Text == note.Text && n.MapId == note.MapId) is >= 0 and var at)
            return c.Notes[at] = c.Notes[at] with { To = note.To is null || c.Notes[at].To is null ? null : [.. c.Notes[at].To!.Union(note.To)] };
        Add(c, note); return note;
    }

    private static void TakeOff(Campaign c, int at)
    {
        var note = c.Notes![at]; c.Notes.RemoveAt(at); var taken = c.NotesTaken ??= []; taken.Add(new(note, Writer(c), DateTimeOffset.UtcNow));
        if (taken.Count > MostTaken) taken.RemoveAt(0);
    }
    private static void Add(Campaign c, TableNote note)
    {
        if (c.Notes!.Count >= Most) throw Refuse("手记写满了，先拿掉几条。");
        c.Notes.Add(note);
    }
    private static (int At, TableNote Note) Find(Campaign c, string? id) =>
        c.Notes!.FindIndex(n => n.Id == id) is >= 0 and var at && Reads(c, c.Notes[at]) ? (at, c.Notes[at]) : throw Refuse("这条已经不在了。");
    private static (string Title, string Text) Words(TableNoteRequest request)
    {
        string title = request.Title?.Trim() ?? "", text = request.Text?.Trim() ?? "";
        if (title.Length > LongestTitle || title.Any(char.IsControl) || text.Length > LongestText || Broken(text) || title.Length + text.Length == 0) throw Refuse($"标题 {LongestTitle} 字内，正文 {LongestText} 字内。");
        return (title, text);
    }
    private static bool Broken(string text) => text.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\r' or '\t'));
    private static string Writer(Campaign c) => PartyEngine.HasCharacter(c) ? c.ActingCharacter.Name : "主持";
    private static Resolution Done(string summary) => new("resolved", Kind, summary, null, []);
    private static GameException Refuse(string message) => new("table_note_refused", message, 409);
}
