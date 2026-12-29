using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using Microsoft.Data.Sqlite;

namespace DiceRealm.Server.Infrastructure;

// A per-campaign SQLite database keeps state, append-only events and actor-scoped receipts
// in one durable commit. Only the latest 100 events are hydrated for ordinary gameplay.
// The directory lease still enforces a single server writer; this is not scale-out storage.
public sealed partial class CampaignStore(DataDirectory directory, AccountStore? accounts = null)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new();
    private readonly RoomDirectory rooms = new(directory);
    private string DatabasePath(string id) => Path.Combine(directory.Root, "campaigns", id + ".sqlite");
    private SqliteConnection Open(string id) => OpenPath(DatabasePath(id));
    private static SqliteConnection OpenPath(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        // DELETE mode leaves a self-contained file after a commit. FULL fsync is deliberate.
        command.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";
        command.ExecuteNonQuery();
        return db;
    }
    private static void Schema(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS state (id INTEGER PRIMARY KEY CHECK(id=1), json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS events (sequence INTEGER PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS receipts (actor TEXT NOT NULL, request TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY(actor,request));
            PRAGMA user_version=1;
            """;
        command.ExecuteNonQuery();
    }
    public void Create(Campaign campaign)
    {
        JsonFiles.CampaignId(campaign.Id);
        if (File.Exists(DatabasePath(campaign.Id)))
            throw new InvalidOperationException("Duplicate campaign ID.");
        Import(campaign);
    }
    private void Import(Campaign campaign)
    {
        var target = DatabasePath(campaign.Id);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var db = OpenPath(temp)) { Schema(db); Save(db, campaign, 0, importing: true); }
            File.Move(temp, target); // Publish only a fully committed database, never overwrite one.
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    // Only inside an authenticated Access gate, before the first workspace directory write.
    // This metadata-only checkpoint deliberately survives a later catalog failure. It prevents
    // lost/partial initialization from ever being mistaken for an untouched bootstrap profile.
    public void CheckpointWorkspaceInitialization(Campaign c)
    {
        if (c.HarnessWorkspaceInitialized) return;
        if (c.Harness is null || c.Receipts.Count != 0) throw new InvalidOperationException("Invalid workspace checkpoint context.");
        c.HarnessWorkspaceInitialized = true;
        using var db = Open(c.Id); Save(db, c, c.Version, importing: false);
    }

    public Task<T> Access<T>(string id, string token, bool write,
        Func<Campaign, Task<T>> operation, CancellationToken cancellationToken = default) =>
        Transaction(id, write, c =>
        {
            if (accounts?.TryAuthenticate(token) is { } account) AuthorizeAccount(c, account);
            else if (Matches(token, c.TokenHash)) c.ActingActorId = PartyEngine.HostId;
            else
            {
                var seat = c.PartyMembers.FirstOrDefault(m => !m.Revoked && Matches(token, m.TokenHash));
                if (seat is null) throw new GameException("unauthorized", "战役凭证无效或席位已撤销。", 401);
                c.ActingActorId = seat.Id;
            }
        }, operation, cancellationToken);

    // Only a saved battle return may resume its original parent. Revalidate the original
    // account/seat credential every time; another combatant's token never impersonates it.
    internal Task<T> AccessCombatParent<T>(string id, string sessionId, string parentRunId, string? returnId, bool write,
        Func<Campaign, Task<T>> operation, CancellationToken ct = default) => Transaction(id, write, c =>
        {
            ValidateCombatSessions(c);
            var session = CombatAgentSessions.Require(c, sessionId);
            if (session.ParentRunId != parentRunId ||
                (returnId is not null ? session.Return?.Id != returnId : session.Return is null && !CombatAgentSessions.Averted(c, session) &&
                    (c.Combat?.Id != session.BattleId || CombatEngine.InCombat(c) || StandardCombatEngine.NarrationPending(c) || c.Combat?.Status is not ("victory" or "defeated" or "retreated" or "truce"))))
                throw new GameException("combat_return_unavailable", "尚无此父运行的权威战斗结果。", 409);
            AuthorizeCombatCredential(c, session);
        }, operation, ct);

    // Delegation itself authorized this exact first input before initiative. This grant
    // cannot create a later input, use another seat or survive credential revocation.
    internal Task<T> AccessCombatFirstInput<T>(string id, string sessionId, string runId, bool write,
        Func<Campaign, Task<T>> operation, CancellationToken ct = default) => Transaction(id, write, c =>
        {
            ValidateCombatSessions(c);
            var session = CombatAgentSessions.Require(c, sessionId);
            if (session.Phase != "active" || session.Inputs[0].RunId != runId || session.Inputs[0].ActorId != session.ParentActorId)
                throw new GameException("combat_session_owned", "此运行不是当前战斗的原委派输入。", 409);
            AuthorizeCombatCredential(c, session);
        }, operation, ct);

    private void AuthorizeCombatCredential(Campaign c, CombatAgentSession session)
    {
        if (accounts?.TryAuthenticateHash(session.ParentCredentialHash) is { } account) AuthorizeAccount(c, account);
        else if (HashMatches(session.ParentCredentialHash, c.TokenHash)) c.ActingActorId = PartyEngine.HostId;
        else
        {
            var seat = c.PartyMembers.FirstOrDefault(m => !m.Revoked && HashMatches(session.ParentCredentialHash, m.TokenHash));
            if (seat is null) throw new GameException("unauthorized", "原委派凭证已失效，战斗结果保留待原席位恢复。", 401);
            c.ActingActorId = seat.Id;
        }
        if (c.ActingActorId != session.ParentActorId) throw new GameException("unauthorized", "战斗返回的原席位身份不符。", 401);
        if (c.Archived) throw new GameException("campaign_archived", "已归档战役不能恢复主持。", 409);
        CharacterReviews.RequireApproved(c);
    }

    // The admin hosts every room; a player account acts only through its own seat.
    private void AuthorizeAccount(Campaign c, AccountUser account)
    {
        if (account.IsAdmin)
        {
            c.ActingActorId = PartyEngine.HostId;
            c.AccountRoomFingerprintKey = accounts!.RoomFingerprintKey(account.Id, c.Id);
            return;
        }
        c.ActingActorId = c.PartyMembers.FirstOrDefault(m => !m.Revoked && m.UserId == account.Id)?.Id
            ?? throw new GameException("forbidden", "你不在这个房间里。", 403);
    }

    private static bool HashMatches(string hash, string expected) => hash.Length == 64 &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(expected));

    internal string RequireAccountOwner(string token) => (accounts ?? throw new InvalidOperationException("Account storage is unavailable.")).Require(token).Id;

    public async Task<AccountCampaign[]> ListForAccount(string token, CancellationToken ct = default)
    {
        var accountStore = accounts ?? throw new InvalidOperationException("Account storage is unavailable.");
        var account = accountStore.Require(token);
        var usernames = accountStore.Usernames();
        ct.ThrowIfCancellationRequested();
        string folder = Path.Combine(directory.Root, "campaigns");
        // Directory-level failures stay real: only individual records are isolated below. The room last played comes first.
        var ids = Directory.EnumerateFiles(folder, "*.sqlite").OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(path => path, StringComparer.Ordinal)
            .Select(path => Path.GetFileNameWithoutExtension(path)).ToArray();
        var result = new List<AccountCampaign>();
        foreach (string id in ids)
        {
            ct.ThrowIfCancellationRequested();
            // A name that cannot identify a campaign is reported as unusable, never renamed or deleted.
            if (!Guid.TryParseExact(id, "D", out var guid) || guid.ToString() != id)
            {
                if (account.IsAdmin) result.Add(Unavailable(id));
                continue;
            }
            var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                var summary = TryReadSummary(id, usernames, account.IsAdmin ? null : account.Id);
                if (summary is null)
                {
                    // Seats in a damaged record cannot be confirmed, so only an admin sees it.
                    if (account.IsAdmin) result.Add(Unavailable(id));
                    continue;
                }
                // The admin sees every room; a player sees the rooms they have a seat in.
                if (account.IsAdmin || summary.Character is not null) result.Add(summary);
            }
            finally { gate.Release(); }
        }
        return result.ToArray();
    }
    // One unreadable file must never abort the whole list, and its bytes are never modified.
    private AccountCampaign? TryReadSummary(string id, Dictionary<string, string> usernames, string? player)
    {
        try { return ReadSummary(id, usernames, player); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or SqliteException or FormatException
            or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { return null; }
    }
    private AccountCampaign ReadSummary(string id, Dictionary<string, string> usernames, string? player)
    {
        string json;
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = DatabasePath(id), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            if (Convert.ToInt32(command.ExecuteScalar()) is not (1 or 2 or 3)) throw InvalidSummary();
            command.CommandText = "SELECT json FROM state WHERE id=1";
            json = command.ExecuteScalar() as string ?? throw InvalidSummary();
        }
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("id").GetString() != id || root.GetProperty("schemaVersion").GetInt32() != 1 ||
            root.GetProperty("ruleset").GetString() != "dnd2024") throw InvalidSummary();
        string name = root.GetProperty("name").GetString() ?? throw InvalidSummary();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80) throw InvalidSummary();
        bool archived = root.TryGetProperty("archived", out var archive) && archive.GetBoolean();
        string? owner = root.TryGetProperty("ownerUserId", out var ownerProperty) ? ownerProperty.GetString() : null;
        string? ownerName = null;
        if (owner is not null && !usernames.TryGetValue(owner, out ownerName)) throw InvalidSummary();
        var seated = root.GetProperty("partyMembers").EnumerateArray().Where(m => !(m.TryGetProperty("revoked", out var revoked) && revoked.GetBoolean())).ToArray();
        static string Name(JsonElement member) => member.GetProperty("character").GetProperty("name").GetString() ?? "";
        if (player is not null)
        {
            // The player's own seat: its character's name, class and level head the room on the room list.
            var mine = seated.Where(m => m.TryGetProperty("userId", out var user) && user.GetString() == player).Cast<JsonElement?>().FirstOrDefault();
            if (mine is not { } seat) return new(id, name, archived, owner, ownerName);
            var character = seat.GetProperty("character");
            string? classId = character.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.Object &&
                build.TryGetProperty("classId", out var cls) ? cls.GetString() : null;
            int? level = character.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : null;
            return new(id, name, archived, owner, ownerName, Character: Name(seat), CharacterClass: string.IsNullOrEmpty(classId) ? null : classId, CharacterLevel: level);
        }
        string? room = root.TryGetProperty("room", out var roomProperty) && roomProperty.ValueKind == JsonValueKind.Object
            && roomProperty.TryGetProperty("number", out var number) ? number.GetString() : null;
        return new(id, name, archived, owner, ownerName, RoomNumber: room, Players: seated.Select(Name).ToArray());
    }
    // Fixed text only: no path, exception or record body is exposed through the list.
    private static AccountCampaign Unavailable(string id) => new(id.Length == 0 ? "（无战役标识）" : id, "无法读取的战役", false, null, null, true);
    private static InvalidDataException InvalidSummary() => new("Campaign summary is damaged or unsupported; the original record is preserved.");

    // Deleting a room removes its database first: once that is gone the room no longer exists,
    // so an interruption leaves only unreachable leftovers, never half a room. A damaged
    // record is deleted the same way; nothing in it is read.
    internal async Task Delete(string id, CancellationToken ct)
    {
        id = JsonFiles.CampaignId(id);
        var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(DatabasePath(id))) throw new GameException("not_found", "未找到战役。", 404);
            File.Delete(DatabasePath(id));
            foreach (string file in Directory.EnumerateFiles(Path.Combine(directory.Root, "campaigns"), id + ".*")) File.Delete(file);
            rooms.Release(id);
        }
        finally { gate.Release(); }
    }
    // Everything else kept under the room's id: maps, turn journals, references, workspace and saves.
    internal void DeleteLeftovers(string id)
    {
        foreach (string part in new[] { "maps", "harness", "harness-issued", "references", "workspaces", "game-saves" })
        {
            string folder = Path.Combine(directory.Root, part, JsonFiles.CampaignId(id));
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    internal string ReserveRoom(Campaign campaign)
    {
        PartyEngine.RequireHost(campaign);
        if (campaign.Room is { } existing)
        {
            if (rooms.Find(existing.Number) != campaign.Id) throw new InvalidDataException("Room directory no longer matches the campaign.");
            return existing.Number;
        }
        return rooms.Reserve(campaign.Id);
    }
    // A player already seated in the room acts as that seat (a removed one stays out); anyone else needs the room's password.
    internal async Task<T> AccessRoom<T>(JoinRoomRequest request, string userId, Func<Campaign, Task<T>> operation, CancellationToken ct, bool write = true)
    {
        string? id = rooms.Find(request.RoomNumber);
        if (id is null)
        {
            RoomCredentials.Verify(request.Password, null);
            throw RoomCredentials.Denied();
        }
        try { return await Transaction(id, write, c =>
        {
            if (c.Room?.Number != request.RoomNumber) { RoomCredentials.Verify(request.Password, null); throw RoomCredentials.Denied(); }
            if (c.PartyMembers.FirstOrDefault(m => m.UserId == userId) is { } seat)
            {
                if (seat.Revoked) throw RoomCredentials.Denied();
                c.ActingActorId = seat.Id;
            }
            else
            {
                if (!RoomCredentials.Verify(request.Password, c.Room)) throw RoomCredentials.Denied();
                c.ActingActorId = ""; // A password authorizes only new admission, never a host/old seat.
            }
        }, operation, ct); }
        catch (GameException ex) when (ex.Code == "not_found")
        {
            RoomCredentials.Verify(request.Password, null);
            throw RoomCredentials.Denied();
        }
    }

    // Room credentials without joining: lets someone who can join read what a builder needs. Nothing is written.
    internal async Task RequireRoom(string roomNumber, string password, CancellationToken ct)
    {
        string? id = rooms.Find(roomNumber);
        bool ok = false;
        if (id is not null)
            try { ok = await Transaction(id, false, _ => { }, c => Task.FromResult(c.Room?.Number == roomNumber && RoomCredentials.Verify(password, c.Room)), ct); }
            catch (GameException ex) when (ex.Code == "not_found") { }
        else RoomCredentials.Verify(password, null);
        if (!ok) throw RoomCredentials.Denied();
    }

    public static bool Matches(string token, string expected) => !string.IsNullOrEmpty(token) &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(JsonFiles.Hash(token)), Encoding.ASCII.GetBytes(expected));

    // These queries take the already-authorized aggregate, only inside Access's gate;
    // no separate unauthenticated query surface.
    public ActionReceipt? FindReceipt(Campaign c, string requestId)
    {
        var pending = c.Receipts.FirstOrDefault(r => r.ActorId == c.ActingActorId && r.RequestId == requestId);
        if (pending is not null || !File.Exists(DatabasePath(c.Id))) return pending;
        using var db = Open(c.Id); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM receipts WHERE actor=$actor AND request=$request";
        cmd.Parameters.AddWithValue("$actor", c.ActingActorId); cmd.Parameters.AddWithValue("$request", requestId);
        return cmd.ExecuteScalar() is string json ? Deserialize<ActionReceipt>(json) : null;
    }
    public GameEvent[] ReadEvents(Campaign c, int after, int limit, int through = int.MaxValue)
    {
        if (!File.Exists(DatabasePath(c.Id)))
            return c.Events.Where(e => e.Sequence > after && e.Sequence <= through).Take(limit).ToArray();
        using var db = Open(c.Id); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM events WHERE sequence>$after AND sequence<=$through ORDER BY sequence LIMIT $limit";
        cmd.Parameters.AddWithValue("$after", after); cmd.Parameters.AddWithValue("$through", through); cmd.Parameters.AddWithValue("$limit", limit);
        using var rows = cmd.ExecuteReader(); var result = new List<GameEvent>();
        while (rows.Read()) result.Add(Deserialize<GameEvent>(rows.GetString(0)));
        return result.ToArray();
    }
    // Read only events containing this actual seat's story, including cold history.
    // Host authority is deliberately absent. JSON filters avoid hydrating unrelated
    // actions; the caller projects ONLY source/text, never input, origins or mechanics.
    public IEnumerable<GameEvent> ReadPrivateStoryEvents(Campaign c)
    {
        var rulings = c.PendingRulings.Where(r => r.ActorId == c.ActingActorId && r.PrivateText.Length > 0)
            .Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        bool Matches(GameEvent e) => !e.HostOnly && e.ReviewActorId.Length == 0 &&
            (e.ActorId == c.ActingActorId && e.PrivateText.Length > 0 ||
             e.PrivateMessages?.Any(m => m.RecipientIds.Contains(c.ActingActorId, StringComparer.Ordinal)) == true ||
             e.Resolution is { Kind: "ruling.resolve" or "ruling.request_roll" } result && rulings.Contains(result.RulingId));
        if (!File.Exists(DatabasePath(c.Id)))
        {
            foreach (var e in c.Events.Where(Matches)) yield return e;
            yield break;
        }
        using var db = Open(c.Id); using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT e.json FROM events e
            WHERE coalesce(json_extract(e.json,'$.hostOnly'),0)=0
              AND coalesce(json_extract(e.json,'$.reviewActorId'),'')=''
              AND ((json_extract(e.json,'$.actorId')=$actor AND length(coalesce(json_extract(e.json,'$.privateText'),''))>0)
                OR EXISTS (SELECT 1 FROM json_each(e.json,'$.privateMessages') message
                  JOIN json_each(message.value,'$.recipientIds') recipient WHERE recipient.value=$actor)
                OR (json_extract(e.json,'$.resolution.kind') IN ('ruling.resolve','ruling.request_roll')
                  AND json_extract(e.json,'$.resolution.rulingId') IN (SELECT value FROM json_each($rulings))))
            ORDER BY e.sequence
            """;
        cmd.Parameters.AddWithValue("$actor", c.ActingActorId);
        cmd.Parameters.AddWithValue("$rulings", JsonSerializer.Serialize(rulings, JsonFiles.Options));
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
        {
            var e = Deserialize<GameEvent>(rows.GetString(0));
            if (Matches(e)) yield return e;
        }
    }
    private async Task<T> Transaction<T>(string id, bool write, Action<Campaign> authorize,
        Func<Campaign, Task<T>> operation, CancellationToken cancellationToken)
    {
        id = JsonFiles.CampaignId(id);
        var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            GameSaveCatalog.RequireRecovered(directory.Root, id);
            if (!File.Exists(DatabasePath(id))) throw new GameException("not_found", "未找到战役。", 404);
            Campaign campaign;
            using var reading = Open(id);
            {
                using var cmd = reading.CreateCommand();
                cmd.CommandText = "PRAGMA user_version";
                if (Convert.ToInt32(cmd.ExecuteScalar()) is not (2 or 3)) throw new GameException("unsupported_save", "不支持此存储版本。", 409);
                cmd.CommandText = "SELECT json FROM state WHERE id=1";
                // A room saved before a removed field no longer reads; there is no migration, so it is an old save, not a fault to retry.
                try { campaign = Deserialize<Campaign>((string?)cmd.ExecuteScalar() ?? throw new InvalidDataException("Missing campaign state.")); }
                catch (JsonException) { throw new GameException("unsupported_save", "这个房间是旧版本存下的，打不开了。", 409); }
            }
            if (campaign.Id != id || campaign.SchemaVersion != 1 || campaign.Ruleset != "dnd2024")
                throw new GameException("unsupported_save", "存档版本或标识不支持。", 409);
            authorize(campaign);
            CampaignTimeline.ValidateAccess(campaign, write);
            PrivateStories.ValidateState(campaign);
            AdventureOpenings.ValidateState(campaign);
            PartyEngine.ValidateSeats(campaign);
        RuntimeEncounters.ValidateState(campaign);
            ValidateCombatSessions(campaign);
        SharedBoard.ValidateState(campaign);
            if (campaign.WorldMemoryStorageVersion != 1 || campaign.WorldMemory is null || campaign.WorldMemory.Count != 0) throw WorldMemoryIndex.Invalid();
            campaign.WorldMemoryIndex = new SqliteWorldMemory(reading, campaign.Version);
            WorldRoutes.ValidateState(campaign);
            AdvancementEngine.ValidateState(campaign);
            StandardCombatEngine.ValidateState(campaign);
            AdvancementRestChoices.ValidateState(campaign);
            TerrainShelf.Settle(directory.Root, campaign);
            campaign.Events.Clear();
            using (var tail = Open(id))
            using (var recent = tail.CreateCommand())
            {
                recent.CommandText = "SELECT json FROM events ORDER BY sequence DESC LIMIT 100";
                using var rows = recent.ExecuteReader();
                while (rows.Read()) campaign.Events.Add(Deserialize<GameEvent>(rows.GetString(0)));
                campaign.Events.Reverse();
            }
            campaign.Receipts.Clear();
            GameLifecycle.SynchronizeDeaths(campaign);
            CharacterEngine.Sync(campaign);
            int version = campaign.Version;
            campaign.ClockBefore = campaign.ElapsedSeconds;
            if (write) NpcNames.Settle(campaign);
            var result = await operation(campaign);
            if (write) { using var db = Open(id); Save(db, campaign, version, importing: false); }
            return result;
        }
        finally { gate.Release(); }
    }
    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonFiles.Options)
        ?? throw new InvalidDataException("Empty saved document.");
    private static void ValidateCombatSessions(Campaign c)
    {
        CombatAgentSessions.ValidateState(c);
        foreach (var session in c.CombatAgentSessions ?? [])
            if (session.RulesCatalogVersion is not null && !LocalRulesCatalog.Version(session.RulesCatalogVersion) ||
                session.Profile.Hash != HarnessJson.ProfileHash(session.Profile.Preset, session.Profile.Skills))
                throw new GameException("invalid_combat_session", "战斗子会话的冻结合同或提示词身份不符；原记录保留。", 409);
    }

    private static void Save(SqliteConnection db, Campaign c, int previousVersion, bool importing)
    {
        // No SQL transaction spans a model call. The per-campaign gate protects the load/
        // resolve phase; this short transaction atomically appends events+receipts+state.
        var appended = c.Events.Where(e => importing || e.Sequence > previousVersion).ToArray();
        var versions = appended.Select(e => e.Sequence).Concat(c.StateOnlyVersions).Order().ToArray();
        if (c.Version < previousVersion || versions.Length != c.Version - previousVersion ||
            versions.Where((v, i) => v != previousVersion + i + 1).Any() ||
            !appended.Select(e => e.Sequence).SequenceEqual(appended.Select(e => e.Sequence).Order()))
            throw new InvalidDataException("State changes and append-only event versions must agree.");
        GameLifecycle.SynchronizeDeaths(c);
        PrivateStories.ValidateState(c);
        AdventureOpenings.ValidateState(c);
        PartyEngine.ValidateSeats(c);
        RuntimeEncounters.ValidateState(c);
        ValidateCombatSessions(c);
        SharedBoard.ValidateState(c);
        WorldRoutes.ValidateState(c);
        AdvancementEngine.ValidateState(c);
        StandardCombatEngine.ValidateState(c);
        AdvancementRestChoices.ValidateState(c);
        using var schema = db.CreateCommand(); schema.CommandText = "PRAGMA user_version";
        // A new database starts at version 1 and gets its world memory tables in this first save.
        bool migrate = Convert.ToInt32(schema.ExecuteScalar()) == 1;
        if (c.WorldMemoryIndex is not null &&
            (c.WorldMemory is null || c.WorldMemory.Count != 0 || c.WorldMemoryIndex.Count > WorldMemories.MaximumEntries)) throw WorldMemoryIndex.Invalid();
        if (c.WorldMemoryIndex is null) WorldMemoryIndex.ValidateEntries(c.WorldMemory, c.Version);
        using var tx = db.BeginTransaction();
        if (migrate) SqliteWorldMemory.CreateSchema(db, tx);
        if (c.WorldMemoryIndex is SqliteWorldMemory world) world.Save(db, tx, c.Version);
        else SqliteWorldMemory.Write(db, tx, c.WorldMemory, c.Version);
        c.WorldMemoryStorageVersion = 1;
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        var state = JsonSerializer.SerializeToNode(c, JsonFiles.Options)!.AsObject();
        state.Remove("events"); state.Remove("receipts");
        state.Remove("worldMemory");
        cmd.CommandText = "INSERT INTO state(id,json) VALUES(1,$json) ON CONFLICT(id) DO UPDATE SET json=excluded.json";
        cmd.Parameters.AddWithValue("$json", state.ToJsonString(JsonFiles.Options)); cmd.ExecuteNonQuery();
        foreach (var e in appended)
        {
            cmd.Parameters.Clear(); cmd.CommandText = "INSERT INTO events(sequence,json) VALUES($sequence,$json)";
            cmd.Parameters.AddWithValue("$sequence", e.Sequence); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(e, JsonFiles.Options)); cmd.ExecuteNonQuery();
        }
        foreach (var r in c.Receipts)
        {
            cmd.Parameters.Clear(); cmd.CommandText = "INSERT INTO receipts(actor,request,json) VALUES($actor,$request,$json)";
            cmd.Parameters.AddWithValue("$actor", r.ActorId); cmd.Parameters.AddWithValue("$request", r.RequestId);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(r, JsonFiles.Options)); cmd.ExecuteNonQuery();
        }
        tx.Commit();
        CampaignChanges.Signal(c.Id);
    }
}
