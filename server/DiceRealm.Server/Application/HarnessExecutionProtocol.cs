using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// Private per-model-slot projection, not a client command, a model assertion or a new game
// state store. Saved with started before outbound I/O; replay never reacquires its references.
public sealed record HarnessExecutionFrame(string Kind, int Contract, int Version, string Phase,
    AdventureContext Context, JsonElement? Combat, string[] AvailableTools,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessCharacterContext? Self = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    SceneMapStatus? Map = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessSceneContext? WorkingContext = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? DetailedSelf = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessScenePresentation? ScenePresentation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? HasImportedSkills = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessSupplyContext? Supplies = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessBoardContext? Board = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessDmChecklist? DmChecklist = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessAgentContext? Agent = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessSharedStories? SharedStories = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? NarrativeContract = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessOpeningContext? Opening = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessKnownInformation? KnownInformation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessHistoryContext? History = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessReadPreload? ReadPreload = null,
    // v62: the acting character's living teammates, so a hazard can name who it catches.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessPartyMember[]? Party = null,
    // The dead members and how the adventure can still bring them back (Revivals.Way); null when nobody has died.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessFallen[]? Fallen = null,
    // Set once a run is nearly out of requests: this many are left, this one included.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? CallsLeft = null,
    // The adventure's own text for where the party is; null for an adventure that brings none.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessAdventureBook? Book = null,
    // What else was said at the table, to be answered in the same round; null when only the input was.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessTable? Table = null,
    // What the players read as the name of this place where it is not the adventure's title (Revealed.Place).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? PlaceName = null,
    // What the party is known for (world memory of kind deed).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string[]? Deeds = null,
    // What everybody read before setting out (AdventureOpenings.Brief): who hired them, the pay, what the cart carries.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ContentBrief[]? Brief = null,
    // Somebody presses the party here (ScenePressure): each passage says how that stands.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Pressed = false,
    // The travel candidates that lead where the players have no name for yet (Revealed.Nameless).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string[]? NamelessWays = null,
    // Who has a piece on the squares of this map outside a fight: each passage says who of them walks, and where to (GameService.Walk).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string[]? Walkers = null,
    // Where they stand at this moment.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessStanding[]? Standing = null,
    // Whether a candidate starts a fight here: "open", or "ambush" where the foes lie in wait for the party (ContentEncounter.Hidden).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Fight = null,
    // What this very round has to begin with: the last words the model reads.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Next = null,
    // What the foes here are called, and names free for whoever comes in.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessNames? Names = null,
    // Where the party keeps what it does not carry (StoryStores); what lies in those that are here is in Supplies.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    HarnessStore[]? Stores = null)
{
    // Same-gate sources/catalog for preparation only. The final selection above is persisted.
    [System.Text.Json.Serialization.JsonIgnore]
    public HarnessHistoryCapture? HistoryCapture { get; init; }}

public sealed record HarnessStore(string Id, string Name, bool WithParty, bool Here, string At)
{
    public static HarnessStore[]? Capture(Campaign c) => StoryStores.All(c).Select(x => new HarnessStore(x.Place.Id, x.Place.Name, x.Place.WithParty, StoryStores.IsHere(c, x.Place, x.Written),
        x.Place.WithParty ? c.SceneId : x.Place.SceneId.Length > 0 ? x.Place.SceneId : string.Join("、", x.Written!.SceneIds))).ToArray() is { Length: > 0 } stores ? stores : null;
}

// Only the current visited scene's public presentation, never source text or image prompts.
public sealed record HarnessScenePresentation(string SceneId, string Title, string CurrentSummary, string Arrival, string Notice,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ArrivalStatus = null, bool SafeRest = false,
    // The world clock and the place's weather (WorldClock), when the script keeps them.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Clock = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Weather = null);

// Gear: what they hold now and the armor they wear, so that no telling puts a shield in a hand that has none.
public sealed record HarnessPartyMember(string ActorId, string Name, int HitPoints, int MaxHitPoints, string[] Conditions,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Gear = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Pronouns = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Darkvision = null,
    // How long someone lying stable at 0 HP still sleeps, once that is settled.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? WakesInHours = null)
{
    // What they are, in a word (半身人游荡者), so that nobody is taken for somebody else.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Kind { get; init; }
    // The potions, scrolls and other magic in their pack: what they could hand over or use.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string[]? Magic { get; init; }
    public static HarnessPartyMember[] Capture(Campaign c) => PartyEngine.Characters(c)
        .Where(p => p.Id != c.ActingActorId && !GameLifecycle.Dead(p.Character))
        .Select(p => new HarnessPartyMember(p.Id, p.Character.Name, p.Character.HitPoints, p.Character.MaxHitPoints, p.Character.Conditions, GearOf(p.Character),
            PronounsOf(p.Character), SeesInDark(p.Character),
            ExplorationDying.Stable(p.Character) && p.Character.Dying!.WakesAt is { } wakes ? Math.Round(Math.Max(0, wakes - c.ElapsedSeconds) / 3600.0, 1) : null)
            { Kind = RuleNames.Name(p.Character.Species) + RuleNames.Name(p.Character.ClassName), Magic = p.Character.Inventory.Where(i => i.Quantity > 0 && i.Magic is not null).Select(i => RuleNames.Name(i.Name) + (i.Quantity > 1 ? " ×" + i.Quantity : "")).ToArray() is { Length: > 0 } magic ? magic : null }).ToArray();
    public static bool SeesInDark(Character ch) => ch.Features.Contains("Darkvision");
    // Nothing in hand and nothing worn are said outright; left out, the host fills them in.
    public static HarnessOpeningMember Introduce(Character ch) => new(ch.Name, RuleNames.Name(ch.Species) + RuleNames.Name(ch.ClassName),
        PronounsOf(ch));
    // Left open by the player, the telling keeps to the name: an empty field would have the host guess, once one way and once the other.
    private static string PronounsOf(Character ch) => ch.Build?.Identity.Pronouns is { Length: > 0 } pronouns ? pronouns : NameOnly;
    public const string NameOnly = "没写：一律用名字，不写「他」「她」";
    private static string[] GearOf(Character ch)
    {
        string[] Names(IEnumerable<Item> items, string none) => items.DistinctBy(i => i.Id).Select(i => RuleNames.Name(i.Name)).DefaultIfEmpty(none).ToArray();
        bool out_ = ch.Conditions.Contains("Unconscious");
        return [.. Names(out_ ? [] : EquipmentLoadout.Held(ch).Select(h => h.Item), out_ ? "手里的东西掉在身边" : "两手空着"),
            .. Names(ch.Inventory.Where(i => i.Equipped && PlayCatalog.Equipment(i.Id)?.Kind is "LA" or "MA" or "HA"), "没穿护甲")];
    }
}

public sealed record HarnessFallen(string ActorId, string Name, string Revival)
{
    // Where the body lies when it is not with the party.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Remains { get; init; }
    public static HarnessFallen[]? Capture(Campaign c) => PartyEngine.Characters(c).Where(p => GameLifecycle.Dead(p.Character))
        .Select(p => new HarnessFallen(p.Id, p.Character.Name, Revivals.Way(c, p.Character)) { Remains = Domain.Remains.Place(c, p.Id) }).ToArray() is { Length: > 0 } fallen ? fallen : null;
}

public static class HarnessExecutionProtocol
{
    private const string Pressing = "眼前有人在逼队伍、等答复，或正在靠近，上一段起就是这样。这一段写完，那件事怎么样了：held 还僵在原处，moved 往前走了一步，over 已经了结（人走了、放行了、答复给过了，或队伍已经不在他们跟前）。";
    public const int Version = 15;
    public static HarnessExecutionFrame Capture(int version, AdventureContext context, JsonElement? combat,
        HarnessCharacterContext? self = null, SceneMapStatus? map = null,
        HarnessSceneContext? workingContext = null, bool? detailedSelf = null,
        HarnessScenePresentation? scenePresentation = null, bool? hasImportedSkills = null, HarnessSupplyContext? supplies = null, HarnessBoardContext? board = null, HarnessAgentContext? agent = null, bool hasChapters = false) =>
        new("execution_state", Version, version, "ready", context, combat,
            HarnessTools.All.Where(t => HarnessAgentContexts.Allows(t.Name, agent?.Role == "combat") &&
                (agent?.Command is null || HarnessCombatCommands.Allows(t.Name)) && (t.Name switch
            {
                "opening_commit" => false,
                "combat_delegate" => agent?.CombatPromptReady == true && agent.EncounterId is not null,
                "skills_list" or "skills_read" => hasImportedSkills == true,
                "actions_propose" => context.Intent.Candidates.Length > 0,
                // A foe the adventure has give up once their leader is down does so when that is told, whether or not anybody asks them to.
                "combat_yield" when agent?.Command is not null => Fighting(combat),
                "combat_yield" or "combat_condition" => agent?.Narration is not { Pending: true },
                "combat_truce" => Fighting(combat),
                "combat_return" => !Fighting(combat),
                "ask_player" => agent?.Narration is not { Pending: true },
                "world_record" => context.CanNarrate,
                "adventure_read" => hasChapters,
                "map_request" => map is { GenerationEnabled: true, SceneId.Length: > 0 },
                "map_select" => board?.Maps is { Length: > 0 },
                HarnessToolShelf.Look or "token_read" or "token_spawn" or "token_move" or "token_update" or "token_remove" => board?.State is not null,
                _ => true
            })).Select(t => t.Name).ToArray(), self, map, workingContext, detailedSelf, scenePresentation, hasImportedSkills, supplies, board, Agent: agent);

    private static bool Fighting(JsonElement? combat) => combat is { } fight && fight.TryGetProperty("status", out var status) && status.GetString() == "active";

    // A host that circles on preparations would run out of requests and leave the players with nothing: near the end only what finishes the round is on offer.
    public static HarnessExecutionFrame Closing(HarnessExecutionFrame frame, int left)
    {
        if (left > 3) return frame;
        string[] finishing = frame.AvailableTools.Where(t => t is "world_record" or "opening_commit" or "actions_propose" or "ask_player").ToArray();
        return frame with { CallsLeft = left, AvailableTools = frame.Agent?.Role != "combat" && finishing.Any(t => t is "world_record" or "opening_commit") ? finishing : frame.AvailableTools };
    }

    public static HarnessModelRequest Project(HarnessModelRequest request, HarnessExecutionFrame frame)
    {
        Validate(frame, frame.Version);
        var allowed = request.Tools.Where(t => frame.AvailableTools.Contains(t.Name, StringComparer.Ordinal)).Select(t => HarnessAgentContexts.Present(t, frame.Agent?.Role == "combat")).ToArray();
        bool showsMap = HarnessToolShelf.ShowsMap(frame, request.Messages);
        // A place without a name yet is named with the passage that shows it; one named by its looks takes its real name once the story tells it.
        // Where everybody on the squares is after a passage. It is asked of each of them by name: who walked is easily left out.
        static void Places(JsonObject schema, string[]? walkers)
        {
            var fields = schema["properties"]!.AsObject();
            if (walkers is null) { fields.Remove("moved"); return; }
            var step = fields["moved"]!["items"]!["properties"]!;
            step["who"]!["items"]!["enum"] = new JsonArray(walkers.Select(n => JsonValue.Create(n)).ToArray<JsonNode?>());
            step["to"]!["enum"] = new JsonArray([.. GameService.Directions.Concat(walkers).Select(n => JsonValue.Create(n))]);
            var required = schema["required"] as JsonArray ?? []; required.Add("moved"); schema["required"] = required;
        }
        void Named(JsonObject schema)
        {
            if (schema["properties"]?["placeName"] is null) return;
            if (frame.PlaceName is null) { schema["properties"]!.AsObject().Remove("placeName"); return; }
            if (frame.PlaceName != Revealed.Unfamiliar)
            {
                schema["properties"]!["placeName"]!["description"] = $"这里现在叫「{frame.PlaceName}」，是照样子起的。这段正文让玩家知道了它真正叫什么（有人说出、牌子上写着），才写真名，地图和记录跟着改；其余时候不写。";
                return;
            }
            var required = schema["required"] as JsonArray ?? []; required.Add("placeName"); schema["required"] = required;
        }
        var tools = HarnessToolShelf.Show(allowed, frame, request.Messages).Select(t =>
        {
            // v62: the teammates a hazard can name are exactly this frame's party.
            if (t.Name == "check_request")
            {
                var check = JsonNode.Parse(t.InputSchema.GetRawText())!.AsObject(); var fields = check["properties"]!.AsObject();
                if (frame.Party is { Length: 0 }) fields.Remove("teammates");
                else if (frame.Party is { } party) fields["teammates"]!["items"]!["enum"] = new JsonArray(party.Select(p => JsonValue.Create(p.ActorId)).ToArray<JsonNode?>());
                // Whether it is the foes in hiding that are looked for is asked only where some hide.
                if (frame.Fight == "ambush") check["required"]!.AsArray().Add("finds"); else fields.Remove("finds");
                return t with { InputSchema = HarnessJson.Element(check) };
            }
            if (t.Name == "world_record")
            {
                // Only who is at the table this round can be named, and where nobody is the fields are not there.
                var record = JsonNode.Parse(t.InputSchema.GetRawText())!.AsObject(); var fields = record["properties"]!.AsObject();
                var speakers = (frame.Table?.Words?.Select(w => w.Name) ?? []).Concat(frame.Agent is { Role: "combat", Command: null } || frame.Table is { Beside: true } or { Rolling: not null } ? [frame.Self!.Name] : [])
                    .Where(name => frame.Agent?.Role == "combat" || frame.Table is { Beside: true } or { Rolling: not null } || name != frame.Self!.Name).Distinct(StringComparer.Ordinal).ToArray();
                foreach (var (field, names) in new[] { ("left", speakers), ("answered", frame.Table?.Asked?.Where(a => a.Table).Select(a => a.Name).Distinct(StringComparer.Ordinal).ToArray() ?? []) })
                    if (names.Length == 0) fields.Remove(field);
                    else if (fields[field]?["items"] is JsonObject items) items["enum"] = new JsonArray(names.Select(n => JsonValue.Create(n)).ToArray<JsonNode?>());
                Named(record);
                // With somebody already pressing the party the field is asked for, and says so itself: a field that must be there cannot also be left out.
                if (frame.Pressed && fields["pressure"] is JsonObject pressure) { pressure["description"] = Pressing; var required = record["required"] as JsonArray ?? []; required.Add("pressure"); record["required"] = required; }
                Places(record, frame.Table?.Beside == true ? null : frame.Walkers);
                if (frame.Table?.Proposal is null) fields.Remove("agree");
                // Only an answer to somebody's words in their own turn says whether those words end it.
                if (fields["endsTurn"] is not null)
                    if (frame.Agent?.Command is null && frame.Combat is { } fight && fight.TryGetProperty("status", out var status) && status.GetString() == "active" &&
                        fight.TryGetProperty("activeActorId", out var active) && active.GetString() == frame.Self?.ActorId)
                    { var required = record["required"] as JsonArray ?? []; required.Add("endsTurn"); record["required"] = required; }
                    else fields.Remove("endsTurn");
                if (HarnessProviderContext.Telling(frame))
                {
                    foreach (string field in new[] { "talk", "complete" }) fields.Remove(field);
                    var block = fields["narrative"]!["items"]!["properties"]!;
                    block["speaker"]!["description"] = "这一段里开口的人，写他在 units 或资料里的名字。没人开口就不写这一项。";
                    block["text"]!["description"] = "一段正文，动作和说出口的话顺着写在一起，话放在“”里。";
                    return t with { Description = "写下这一回合的经过，结束这一次：tell.deeds 里每一件都按先后写到。narrative 公共，privateMessages 只给实际知情的人。", InputSchema = HarnessJson.Element(record) };
                }
                if (frame.Table?.Beside == true) foreach (string field in new[] { "items", "supplies", "companions", "settled", "complete", "seen", "heard" }) fields.Remove(field);
                return t with { InputSchema = HarnessJson.Element(record) };
            }
            if (t.Name == "party_award")
            {
                // A thing comes from the goods that are here, off a member, or is newly found; its picture is one there is.
                var award = JsonNode.Parse(t.InputSchema.GetRawText())!.AsObject(); var item = award["properties"]!["items"]!["items"]!["properties"]!;
                item["from"]!["enum"] = new JsonArray([JsonValue.Create(PartyAwards.Loot), .. (frame.Supplies?.Entries ?? []).Select(s => JsonValue.Create(s.Id)),
                    .. (frame.Party ?? []).Select(p => p.ActorId).Append(frame.Self?.ActorId).OfType<string>().Distinct(StringComparer.Ordinal).Select(id => JsonValue.Create(id))]);
                item["look"]!["enum"] = new JsonArray([.. ItemLooks.All.Select(look => JsonValue.Create(look))]);
                return t with { InputSchema = HarnessJson.Element(award) };
            }
            if (t.Name is not ("actions_propose" or "party_rest")) return t;
            var schema = JsonNode.Parse(t.InputSchema.GetRawText())!.AsObject();
            string[] along = frame.Table?.Words?.Select(w => w.Name).Where(name => name != frame.Self!.Name).Distinct(StringComparer.Ordinal).ToArray() ?? [];
            if (along.Length == 0) schema["properties"]!.AsObject().Remove("agreed");
            else if (schema["properties"]!["agreed"]?["items"] is JsonObject agreed) agreed["enum"] = new JsonArray(along.Select(n => JsonValue.Create(n)).ToArray<JsonNode?>());
            if (t.Name == "party_rest") return t with { InputSchema = HarnessJson.Element(schema) };
            if (frame.NamelessWays is null) schema["properties"]!.AsObject().Remove("placeName");
            Places(schema, frame.Agent?.Role == "combat" ? null : frame.Walkers);
            // What only the start of a fight asks for is there when one can start; foes who lie in wait for the party are never taken unawares.
            var offered = schema["properties"]!.AsObject(); bool starts = frame.Fight is not null;
            string[] arms = starts ? [.. (frame.Self?.Inventory ?? []).Where(i => i.Quantity > 0 && PlayCatalog.Equipment(i.Id)?.WeaponCategory is { Length: > 0 }).Select(i => i.Id)] : [];
            if (arms.Length == 0) offered.Remove("drawn"); else if (offered["drawn"] is JsonObject drawn) drawn["enum"] = new JsonArray(arms.Select(i => JsonValue.Create(i)).ToArray<JsonNode?>());
            foreach (string field in starts ? frame.Fight == "ambush" ? new[] { "unseen", "asleep", "surprised" } : [] : ["unseen", "asleep", "surprised", "afflicted"]) offered.Remove(field);
            // What an ambush is made of shows as its foes show themselves; the engine finds out who that is.
            if (frame.Fight == "ambush" && offered["before"] is JsonObject before) before["description"] = "开战时必填：全桌先读到的一两段。只写动静：哪边的灌木在晃，哪里一声弓弦响；不写人影冲出来，不写有几个、是谁、叫什么、长什么样，也不写谁看见了他们。谁被发现、谁还藏着，由服务器比出来，先攻之后再写。";
            schema["properties"]!["candidateId"]!["enum"] = new JsonArray(frame.Context.Intent.Candidates.SelectMany(c => c.Ids).Select(id => JsonValue.Create(id)).ToArray<JsonNode?>());
            return t with { InputSchema = HarnessJson.Element(schema) };
        }).ToArray();
        // The opening is an errand of its own: its few rules, the public facts it is made of and the one tool that saves it. The
        // host's book, the chapter and the state of play would only offer it moves it does not have and secrets it must not tell.
        // What it was answered for an earlier try stays, so that it can put it right.
        if (frame.Opening is { Generating: true, Task: { } task })
            return request with { System = HarnessRuleBook.Opening, Rules = "", Writing = true, Messages = [new("user", HarnessProviderJson.Serialize(new { opening = task, names = frame.Names?.Spare })), .. request.Messages.Skip(1)],
                Tools = tools.Where(t => t.Name == "opening_commit").Select(t => { var schema = JsonNode.Parse(t.InputSchema.GetRawText())!.AsObject(); Named(schema); return t with { InputSchema = HarnessJson.Element(schema) }; }).ToArray() };
        // This frame is appended only to this provider request, never to the SDK transcript.
        // It is a structured server projection, not a replacement system prompt.
        var messages = HarnessProviderContext.Messages(request.Messages, frame);
        // The standing rules follow the adventure's system prompt; they are fixed for the run's role.
        bool report = HarnessProviderContext.Telling(frame);
        var rules = (report ? HarnessRuleBook.Report : HarnessRuleBook.For(frame.Agent?.Role == "combat")) + (frame.Book is { } book ? (frame.Agent?.Role == "combat" ? "" : "\n\n" + HarnessRuleBook.Book) + "\n\n" + book.Text : "");
        return request with { Rules = rules, Tools = tools, Combat = frame.Agent?.Role == "combat", Report = report, Writing = report || frame.Agent?.Narration is { Pending: true }, Messages = [.. messages, new("user", HarnessProviderJson.Serialize(HarnessProviderContext.Frame(frame, showsMap)))
            // A fight is told from positions and terrain in the frame; the painted map would read as cover that is not there.
            { Images = showsMap ? frame.Board?.Images.Select(i => new HarnessImage(i.MediaType, i.Base64)).ToArray() ?? [] : [] }] };
    }

    // The writes that rest on what the frame showed (positions, offered ids, dice). What was done to the party (bound, disarmed,
    // led off, paid, rewarded, rested), a cast put on record and an encounter settled by its id name members and things that do not go stale, so those may follow one another in a single reply.
    public static bool RequiresFrame(string tool) => tool is "combat_yield" or "combat_condition" or "combat_truce" or "combat_return" or "opening_commit" or "combat_delegate" or "encounter_prepare" or "encounter_engage" or "check_request" or "actions_propose" or "world_record" or "world_route_set" or "story_advance" or "item_enhance" or "map_request" or "map_select" or "token_spawn" or "token_move" or "token_update" or "token_remove";

    // Outside a fight, what the host settled on in one reply goes through in order: its own steps are no news to it. What tells or
    // tests the outcome (the narration, a check, a map, a fight) still waits for the receipts.
    public static bool GoesOn(string tool) => tool is "actions_propose" or "story_advance" or "world_route_set" or "item_enhance" or
        "token_spawn" or "token_move" or "token_update" or "token_remove";

    // What the host does to the party's own purse, packs and bonds, a fact it puts on record and a way it opens happen as asked or
    // are refused: the passage that tells it may come in the same reply.
    public static bool Sure(string tool) => tool is "party_award" or "party_pay" or "party_gear" or "party_condition" or "party_taken" or "party_store" or "handout_give" or "encounter_settle" or
        "story_advance" or "world_route_set" or "token_spawn" or "token_move" or "token_update" or "token_remove";

    public static HarnessToolOutcome RefreshRequired(int version) => new(version, new(HarnessJson.Serialize(new
    {
        reason = "这一步没有执行：它要看的状态刚被前一步改变。看下一份状态，还需要就重新提交，不要漏掉。",
        protocol = new { contract = Version, phase = "refresh_required", version, applied = false, next = "model", wait = (HarnessWait?)null }
    })));

    public static HarnessToolOutcome WorldRecordRejected(int version, string reason) => new(version, new(HarnessJson.Serialize(new
    {
        code = "invalid_world_memory", reason,
        guidance = "This world_record saved nothing. Correct the proposal and submit a new tool call. For new objects use id:\"\"; never invent IDs. Updates require a supplied current public ID of the same kind; do not recreate known objects. Use only known public sceneIds, or leave sceneId empty for unknown locations. Do not repeat completed actions.",
        protocol = new { contract = Version, phase = "ready", version, applied = false, next = "model", wait = (HarnessWait?)null }
    }), IsError: true));

    // The table moved while the host was thinking: nothing was done, and the next frame shows where things stand.
    public static HarnessToolOutcome Overtaken(int version) => new(version, new(HarnessJson.Serialize(new
    {
        code = "overtaken",
        reason = "你思考时队友推进了局面，这次调用没有执行，什么都没改变。",
        guidance = "按下一份最新状态重新判断玩家这句话：还成立就重新调用；地点或人物已经变了，就按现在的处境处理他想做的事。",
        protocol = new { contract = Version, phase = "ready", version, applied = false, next = "model", wait = (HarnessWait?)null }
    }), IsError: true));

    public static HarnessToolOutcome ArgumentsRejected(int version, string tool, string code, string reason) => new(version, new(HarnessJson.Serialize(new
    {
        code, reason,
        guidance = code == "encounter_is_written"
            ? "Nothing saved or rolled. Do as the reason says."
            : tool == "combat_delegate"
            ? "Nothing delegated, saved or rolled. Preserve the attack intent and all settled checks. Read the current encounter: layout=null requires a ready calibrated local map, actual party placements and encounter_prepare with the SAME encounterId/roster before delegation. Reuse an existing suitable board.maps entry, map_select it and use its next exact image. Only if no suitable map exists request one tactical map; the server awaits that same job. Do not rebuild enemies, reroll perception/Stealth, poll pending images with model calls or claim combat began."
            : tool == "check_request" && code == "check_already_requested"
            ? "Nothing saved or rolled. This actor already has this task's result. Use checks_result scope=scene and encounter_read, then continue from that result. A new input, rephrased citation, ability/DC/mode change, map switch or layout binding does not permit another attempt. Do not substitute an unopposed check to reveal concealed creatures. Independent saving throws and combat Search keep their own rules."
            : tool == "encounter_prepare" && code == "encounter_source_unavailable"
            ? "Nothing saved or rolled. Fix the source citation, not the map scale: use the exact supplied current scene/evidence ID and ONE continuous verbatim substring from that source. Do not join separate sentences, add ellipses, paraphrase, invent an ID or cite model narration. Keep any valid selected map and placements; only prepare after the corrected non-model evidence actually supports this encounter. Do not repeat settled setup or dice."
            : tool == "map_select"
            ? "Nothing saved or moved. Select a current-scene published player map from the next fresh board.maps using its exact id/version. Active combat keeps its frozen map. Never move units or guess another image to bypass this rejection."
            : tool == "encounter_prepare"
            ? "Nothing saved or rolled. For initial perception setup OMIT encounterId, use terrain=[], and retain the supplied current map even if uncalibrated/non-tactical. Use actual scene evidence, grounded normalized positions and hidingCover/hidingReason; map calibration is not required. Never skip required perception or reroll settled NPCs. Only an existing encounterId requests tactical binding: retain the original source/quote and roster order/name/rulesId/tactic, omit hiding fields, use a calibrated tactical map and explicit terrain/grounded positions for the same instances. Read encounter_read for saved state."
            : tool == "context_read"
            ? "Nothing saved. context/scene/character reads accept no nonempty query or pagination. Query filters items only. The current scene/DM evidence is already in the frame; inspect it before another read. Correct the arguments in a new call; do not end the player action because of this rejected read."
            : tool == "check_request"
            ? "Nothing saved. Use checkType ability/save (save requires empty skill), a matching standard ability/skill and an exact continuous quote/sourceId from current non-model scene evidence. An explicit quoted DC must match. Otherwise choose an ordinary narrative DC 5..30 before rolling with a private reason (max500); no human ruling is required merely because a DC was not prewritten. Omit DC only for a useful raw number, never to defer deciding success/failure. Runtime opposition instead requires the saved encounterId and its exact sourceId/quote, ability wisdom/Perception and NO dc; ordinary checks cannot discover its hidden units. Only ability Perception supports passive. check_already_requested means keep the saved result, never alter reason/DC/mode or active/passive to reroll. Respect pending/state restrictions and the actual actor's confirmation."
            : "Nothing saved. Correct only the invalid tool arguments against the supplied schema and current evidence, then issue a new call. Do not repeat settled actions or invent identifiers.",
        protocol = new { contract = Version, phase = "ready", version, applied = false, next = "model", wait = (HarnessWait?)null }
    }), IsError: true));

    public static HarnessToolOutcome BoardProposalRejected(int version, string code, string reason) => new(version, new(HarnessJson.Serialize(new
    {
        code, reason,
        guidance = "Nothing was saved. Correct the board command and send a NEW call. Do not invent identifiers, duplicate settled steps or claim arrival from this failed proposal.",
        protocol = new { contract = Version, phase = "ready", version, applied = false, next = "model", wait = (HarnessWait?)null }
    }), IsError: true));

    public static HarnessToolOutcome InventoryRejected(int version, string reason) => new(version, new(HarnessJson.Serialize(new
    {
        code = "invalid_story_items", reason,
        guidance = "Nothing saved, including narrative and memories. Use ranked item search for identity only, not local presence. Stock/immediate acquisition source.detail must quote pre-existing imported current scene or offered public preparation/dm evidence; model narration cannot prove itself. Do not rewrite cited source records. Remove unsupported item claims instead of inventing evidence. Existing stock still requires its supply id, permission and balance; no historical backfill.",
        protocol = new { contract = Version, phase = "ready", version, applied = false, next = "model", wait = (HarnessWait?)null }
    }), IsError: true));

    public static HarnessToolOutcome Describe(HarnessToolOutcome result, int priorVersion)
    {
        // Object results retain their established fields. Plain arrays are read-only data,
        // not transitions, and need no duplicated status envelope.
        var root = JsonNode.Parse(result.Reply.Content);
        if (root is not JsonObject obj) return result;
        obj["protocol"] = JsonSerializer.SerializeToNode(new
        {
            contract = Version,
            phase = result.DelegatedSessionId is not null ? "delegated" : result.CompletedNarrative is not null ? "completed" : result.Wait is not null ? "awaiting_player" : result.Version != priorVersion ? "refresh_required" : "ready",
            version = result.Version, applied = true,
            next = result.DelegatedSessionId is not null ? "combat" : result.CompletedNarrative is not null ? "done" : result.Wait is not null ? "player" : "model", wait = result.Wait
        }, HarnessJson.Options);
        return result with { Reply = result.Reply with { Content = HarnessJson.Serialize(obj) } };
    }

    // A saved frame is a record of what the host was shown. Its shape is checked; the wording of our own instructions and the
    // tools of its day are not, or rewording a rule or dropping a tool would make every room under way unreadable.
    public static void Validate(HarnessExecutionFrame frame, int cursor)
    {
        bool combatAgent = frame.Agent?.Role == "combat";
        if (frame.Opening is { } opening)
        {
            if (opening.Generating && combatAgent || opening.SceneId != (frame.WorkingContext?.SceneId ?? frame.Map?.SceneId))
                throw new InvalidDataException("Invalid opening context.");
        }
        if (frame.SharedStories is not { } shared || string.IsNullOrEmpty(frame.NarrativeContract) ||
            (shared.Entries is null || shared.Entries.Length > 12 || shared.Total < shared.Entries.Length ||
                shared.Entries.Any(s => s is null || s.Sequence < 1 || s.Sequence > shared.Total || s.AtVersion > frame.Version || s.AtVersion < 1 ||
                    string.IsNullOrEmpty(s.ActorId) || string.IsNullOrEmpty(s.Text) || !PrivateStories.ValidSource(s.Source) ||
                    s.Publication is not (null or "retelling") || s.Publication is null && s.Source.Revision != PrivateStories.Revision(s.Text) ||
                    s.Publication == "retelling" && s.Text.Length > PrivateStories.MaximumText)))
            throw new InvalidDataException("Invalid shared story context.");
        if (frame.Party is { } party && (party.Length > 8 ||
            party.Any(p => p is null || string.IsNullOrEmpty(p.ActorId) || p.ActorId.Length > 80 || p.Name is null || p.Conditions is null) ||
            party.Select(p => p.ActorId).Distinct(StringComparer.Ordinal).Count() != party.Length))
            throw new InvalidDataException("Invalid party context.");
        if (frame.Fallen is { } fallen && (fallen.Length is < 1 or > 8 || fallen.Any(f => f is null || string.IsNullOrEmpty(f.ActorId) || f.Name is null || f.Revival is null)))
            throw new InvalidDataException("Invalid fallen context.");
        if (frame.Book is { } book && (string.IsNullOrEmpty(book.ChapterId) || string.IsNullOrEmpty(book.Text) || book.Facts is null))
            throw new InvalidDataException("Invalid adventure text.");
        if (frame.Agent?.CombatPromptReady is null)
            throw new InvalidDataException("Invalid combat prompt availability.");
        if (frame.Agent is not { } agent ||
            agent.Role is not ("exploration" or "combat") || combatAgent != (agent.SessionId is not null) ||
            combatAgent && (!Guid.TryParseExact(agent.SessionId, "D", out _) || string.IsNullOrEmpty(agent.EncounterId)) ||
            !combatAgent && agent.Handoff is not null) throw new InvalidDataException("Invalid agent ownership.");
        if (frame.Agent?.Command is { } command && (!combatAgent ||
            command.Source is null || !command.Source.Valid(frame.Version) || string.IsNullOrEmpty(command.Instruction) ||
            frame.Context.Intent.Candidates.Length != 0)) throw new InvalidDataException("Invalid command narration association.");
        if (frame.Agent?.AfterCombat is { } aftermath && (combatAgent ||
            !Guid.TryParseExact(aftermath.SessionId, "D", out _) || !Guid.TryParseExact(aftermath.ReturnId, "D", out _) ||
            aftermath.Version < 1 || aftermath.Version > frame.Version || string.IsNullOrEmpty(aftermath.Instruction)))
            throw new InvalidDataException("Invalid combat aftermath.");
        if (frame.Self is null || frame.Map is null ||
            !combatAgent != (frame.WorkingContext is not null) ||
            frame.DetailedSelf is null || frame.History is null ||
            !combatAgent != (frame.ScenePresentation is not null) ||
            frame.HasImportedSkills is null ||
            !combatAgent != (frame.Supplies is not null) ||
            frame.Board is null || frame.KnownInformation is null || frame.DmChecklist is null ||
            frame.Kind != "execution_state" || frame.Contract != Version || frame.Phase != "ready" || frame.Version < 1 || frame.Version > cursor ||
            frame.Context?.Intent?.Context?.Character is null || frame.Context.Intent.Candidates is null || frame.Context.KnownMemory is null || frame.Context.KnownScenes is null ||
            frame.Context.Intent.Candidates.Length > 32 || frame.Context.KnownMemory.Length > 32 || frame.Context.KnownScenes.Length > 64 ||
            frame.Context.Intent.Candidates.Any(c => c is null || c.Choices is { } forms && (c.Id != "" || forms.Count is 0 or > 64) || c.Ids.Any(id => string.IsNullOrEmpty(id) || id.Length > 64)) ||
            frame.Context.Intent.Candidates.SelectMany(c => c.Ids).Distinct(StringComparer.Ordinal).Count() != frame.Context.Intent.Candidates.Sum(c => c.Ids.Count) ||
            frame.Context.KnownMemory.Any(m => m is null || string.IsNullOrEmpty(m.Id)) || frame.Context.KnownScenes.Any(s => s is null || string.IsNullOrEmpty(s.Id)) ||
            frame.Combat is { ValueKind: not JsonValueKind.Object } || frame.AvailableTools is null ||
            // The tools a saved step was offered are its record; adding a tool later must not make history unreadable.
            frame.AvailableTools.Length > 64 || frame.AvailableTools.Any(t => string.IsNullOrEmpty(t) || t.Length > 64) ||
            frame.AvailableTools.Distinct(StringComparer.Ordinal).Count() != frame.AvailableTools.Length)
            throw new InvalidDataException("Invalid execution frame.");
        if (frame.Map is { } map && (map.SceneId is null || map.SceneId.Length > 160 || map.SceneId.Any(char.IsControl) ||
            map.Status is not ("unavailable" or "missing" or "pending" or "generating" or "ready" or "failed" or "withheld") ||
            map.Status == "unavailable" && map.GenerationEnabled ||
            (map.SceneId.Length == 0 ? map.Status != "unavailable" || map.GenerationEnabled
                : !frame.Context.KnownScenes.Any(scene => scene.Id == map.SceneId))))
            throw new InvalidDataException("Invalid execution map state.");
        if (frame.ScenePresentation is { } scene && (scene.SceneId is null || scene.Title is null || scene.CurrentSummary is null ||
            scene.Arrival is null || scene.Notice is null || scene.Title.Length > 160 || scene.CurrentSummary.Length > 8000 || scene.Arrival.Length > 8000 ||
            scene.Notice.Length > 600 || (scene.SceneId.Length == 0
                ? scene.Title.Length != 0 || scene.CurrentSummary.Length != 0 || scene.Arrival.Length != 0
                : scene.SceneId != frame.WorkingContext?.SceneId || !frame.Context.KnownScenes.Any(s => s.Id == scene.SceneId))))
            throw new InvalidDataException("Invalid scene presentation.");
        HarnessReadPreloads.Validate(frame);
        if (frame.DmChecklist is { } checklist) checklist.Validate(frame);
        if (frame.Board is { } board) HarnessBoardContext.Validate(board, frame.Version, frame.WorkingContext?.SceneId ?? frame.Map?.SceneId ?? "", allowPersonal: true);
        if (frame.Supplies is { } supplies)
            HarnessSupplyContext.Validate(supplies, frame.Version, frame.WorkingContext!.SceneId);
        if (frame.WorkingContext is { } working)
        {
            HarnessSceneContexts.Validate(working);
            if (working.Version != frame.Version || frame.Map is { } currentMap && currentMap.SceneId.Length > 0 && working.SceneId != currentMap.SceneId)
                throw new InvalidDataException("Invalid working context version or scene.");
        }
        if (frame.History is { } history) HarnessHistoryContexts.Validate(history, frame.Version, frame.Self!.ActorId, HarnessHistoryContexts.Scope(frame.Agent?.SessionId));
        if (frame.KnownInformation is { } knowledge) HarnessKnownInformations.Validate(knowledge, frame.Version, frame.Self?.ActorId);
        if (frame.Self is { } self) HarnessCharacterContext.Validate(self, frame.Context.Intent.Context.Character);
        // The frame stores complete self and source evidence, including deliberate duplicates
        // removed only in provider presentation. This is not the outbound request limit.
        HarnessJson.Bound(frame, HarnessContextCompactor.MaximumPreparedBytes);
    }
}
