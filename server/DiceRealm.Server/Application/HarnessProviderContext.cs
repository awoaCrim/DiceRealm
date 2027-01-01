using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// Provider presentation only. Full self and native provider continuations stay in the
// persisted frame/journal; detail reads remain available with no new execution rights.
public static class HarnessProviderContext
{
    public static HarnessChatMessage[] Messages(HarnessChatMessage[] messages, HarnessExecutionFrame frame)
    {
        // This is the parent-owned first-turn envelope, never arbitrary user prose or a
        // native assistant part. Preserve all later messages and provider continuations.
        if (messages.Length == 0 || messages[0].Role != "user" || frame.History is not { } history)
            throw HarnessJson.Conflict("harness_model_contract");
        JsonObject? initial;
        try { initial = JsonNode.Parse(messages[0].Content) as JsonObject; }
        catch (System.Text.Json.JsonException) { throw HarnessJson.Conflict("harness_model_contract"); }
        if (initial?.Count != 3 || initial["input"]?.GetValue<string>() != frame.Context.Intent.Text ||
            initial["ruleset"]?.GetValue<string>() != "dnd2024" || initial["memory"] is not JsonObject)
            throw HarnessJson.Conflict("harness_model_contract");
        initial["memory"] = History(history);
        if (Telling(frame))
        {
            initial["input"] = NoInput;
            // What this fight settled is either told already, in the passage beside it, or is what tell.deeds asks for now.
            foreach (var audience in (initial["memory"]!["audiences"] as JsonArray ?? []).OfType<JsonObject>())
                if (audience["raw"] is JsonArray raw)
                    foreach (var settled in raw.OfType<JsonObject>().Where(f => f["kind"]?.GetValue<string>() == "settled_result" && f["round"] is not null).ToArray()) raw.Remove(settled);
        }
        var later = messages.Skip(1).Select(m => ReadHere(Result(m, frame.Agent?.Role == "combat"), frame.WorkingContext?.SceneId));
        return [messages[0] with { Content = HarnessProviderJson.Serialize(initial) }, .. later];
    }

    // A turn that has passed, to be written down: nothing is chosen or ruled on in it.
    public static bool Telling(HarnessExecutionFrame frame) => frame.Agent is { Role: "combat", Command: not null };

    // The rule book says that what is not listed is empty: so what is empty is not listed.
    public static JsonObject Frame(HarnessExecutionFrame frame, bool showsMap) { var json = Listed(frame, showsMap); Empty(json); return json; }

    private static JsonObject Listed(HarnessExecutionFrame frame, bool showsMap)
    {
        var json = JsonNode.Parse(HarnessJson.Serialize(frame))!.AsObject();
        json.Remove("history");
        // A place the players have another name for goes by it: the script's own title (三猪小径伏击点) stands in the chapter alone,
        // where the host reads it as a heading and not as what to call the place.
        if (frame.PlaceName is { } called)
        {
            // Maps drawn before they went without it carry the title in their own.
            string? written = json["scenePresentation"]?["title"]?.GetValue<string>();
            foreach (var map in (json["board"]?["maps"] as JsonArray ?? []).Append(json["board"]?["state"]?["map"]).OfType<JsonObject>())
                if (written is { Length: > 0 } && map["title"]?.GetValue<string>() is { } titled) map["title"] = titled.Replace(written, called, StringComparison.Ordinal);
            if (json["context"]?["intent"]?["context"] is JsonObject intent && intent["place"] is not null) intent["place"] = called;
            if (json["scenePresentation"] is JsonObject scene && scene["title"] is not null) scene["title"] = called;
            foreach (var known in (json["context"]?["knownScenes"] as JsonArray ?? []).OfType<JsonObject>().Where(s => s["id"]?.GetValue<string>() == frame.Map?.SceneId)) known["title"] = called;
        }
        // The chapter itself is in the system prompt; the round needs only how far the story has come.
        json.Remove("book");
        if (frame.Book is { Facts.Length: > 0 } book) json["storyFacts"] = new JsonArray(book.Facts.Select(f => (JsonNode)JsonValue.Create(f)).ToArray());
        if (json["next"] is { } next) { json.Remove("next"); json["next"] = next; }
        if (frame.History is { } history)
        {
            json.Remove("sharedStories"); // exact attributed bodies are in history
            if (frame.KnownInformation is { } known)
            {
                var supplied = history.Audiences.SelectMany(a => a.Summaries.SelectMany(s => s.Sources).Concat(a.Raw.Select(s => s.Source))).ToHashSet();
                var current = known.Entries.Where(e => e.SharedSequence is { } shared
                    ? !supplied.Any(s => s.Kind == "shared" && s.Id == shared.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    : !supplied.Contains(new(e.Source.Kind, e.Source.Id, e.Source.Sequence,
                        e.Source.PartId is null ? "private" : "private:" + e.Source.PartId, e.Source.Revision))).ToArray();
                json["knownInformation"] = JsonNode.Parse(HarnessProviderJson.Serialize(new { known.ActorId, entries = current }));
            }
        }
        // What the book already says about this place is not said again.
        if (json["scenePresentation"] is JsonObject presented && presented["arrival"]?.GetValue<string>() is { Length: > 0 } arrival && frame.Book?.Text.Contains(arrival, StringComparison.Ordinal) == true)
        { presented.Remove("arrival"); presented.Remove("arrivalStatus"); }
        Board(json["board"] as JsonObject, showsMap, frame.Agent?.Role == "combat");
        Fight(json);
        if (frame.WorkingContext is { } working)
        {
            var supplied = working.PublicEvidence.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            var (told, others) = Recalled(frame.Context.KnownMemory.Where(e => !supplied.Contains(e.Id) && e.Kind != "deed").ToArray(), working.SceneId, frame.Context.Intent.Text);
            json["context"]!["knownMemory"] = JsonNode.Parse(HarnessJson.Serialize(told));
            if (others.Length > 0) json["context"]!["otherRecords"] = JsonNode.Parse(HarnessProviderJson.Serialize(others.Select(e => e is { Status: "active", Kind: "quest" or "clue" } ? (object)new { e.Id, e.Name, e.Status } : new { e.Id, e.Name })));
        }
        foreach (var people in new[] { json["workingContext"]?["people"], json["agent"]?["people"], json["context"]?["intent"]?["context"]?["people"] })
            foreach (var person in (people as JsonArray ?? []).OfType<JsonObject>())
                if (person["knownAs"]?.GetValue<string>() is { Length: > 0 } alias)
                {
                    // The name to write is the one called name; the one never to write says so.
                    person["secretName"] = person["name"]!.GetValue<string>(); person["name"] = alias; person.Remove("knownAs");
                }
        json.Remove("walkers"); // their names are on world_record's own field
        // Where a way leads nobody has a name for, the choice itself asks for one.
        if (frame.NamelessWays is { } nameless)
        {
            json.Remove("namelessWays");
            foreach (var way in (json["context"]?["intent"]?["candidates"] as JsonArray ?? []).OfType<JsonObject>().Where(o => nameless.Contains(o["id"]?.GetValue<string>())))
                way["nameless"] = "玩家还不知道那里叫什么：选它时带上 placeName";
        }
        // What a step took is all its origin has to add: who asked, and where, is this very round.
        foreach (var step in (json["dmChecklist"]?["progress"]?["recordedSteps"] as JsonArray ?? []).OfType<JsonObject>())
            if (step["origin"] is JsonObject origin)
            {
                long took = (origin["elapsedSecondsAfter"]?.GetValue<long>() ?? 0) - (origin["elapsedSecondsBefore"]?.GetValue<long>() ?? 0);
                step.Remove("origin"); if (took > 0) step["tookSeconds"] = took;
            }
        Strip(json);
        Self(json);
        if (frame.CallsLeft is { } left)
        {
            json.Remove("callsLeft");
            json["wrapUp"] = $"这条输入只剩 {left} 次请求。不再做准备：要开战就直接选开战候选；否则马上用 world_record 写出已经发生的事和眼下处境并结束，没做完的留给玩家下一句话。";
        }
        // Last, where it is read last: what this very passage has to tell.
        if (frame.Agent?.Narration is { Pending: true } narration)
        {
            if (Deeds(narration.Records, Fighters(json)) is { Length: > 0 } deeds)
                json["tell"] = JsonNode.Parse(HarnessProviderJson.Serialize(new { instruction = Tell, words = narration.Words?.Select(w => w.Name + "：" + w.Text), deeds }));
            // What it has to tell stands there and nowhere else: not as the raw records, nor square by square as the fight's last lines.
            Drop(json["agent"]?["narration"], "records", "words");
            int first = narration.Records.Select(r => r.Sequence).DefaultIfEmpty(int.MaxValue).Min();
            if (json["combat"]?["recent"] is JsonArray recent)
                foreach (var line in recent.OfType<JsonObject>().Where(r => r["sequence"]?.GetValue<int>() >= first).ToArray()) recent.Remove(line);
            foreach (var step in (json["dmChecklist"]?["progress"]?["recordedSteps"] as JsonArray ?? []).OfType<JsonObject>())
                if (step["result"]?["kind"]?.GetValue<string>().StartsWith("combat.", StringComparison.Ordinal) == true) Drop(step["result"], "summary");
        }
        else if (frame.Agent?.Done is { } done)
        {
            json["agent"]?.AsObject().Remove("done");
            if (Deeds(done.Records, Fighters(json)) is { Length: > 0 } deeds)
                json["tell"] = JsonNode.Parse(HarnessProviderJson.Serialize(new { instruction = TellAlong, deeds }));
        }
        // A passage that only tells what the fight has settled needs who is there and what was done: no sheet, field or offers to choose from.
        if (Telling(frame))
        {
            foreach (var (key, _) in json.ToArray()) if (!Report.Contains(key)) json.Remove(key);
            json["context"] = new JsonObject { ["place"] = json["context"]?["intent"]?["context"]?["place"]?.DeepClone(), ["knownMemory"] = json["context"]?["knownMemory"]?.DeepClone() };
            json["agent"] = new JsonObject { ["role"] = "combat", ["people"] = json["agent"]?["people"]?.DeepClone(), ["narration"] = new JsonObject { ["pending"] = frame.Agent!.Narration?.Pending == true } };
            json["combat"] = new JsonObject
            {
                ["round"] = json["combat"]?["round"]?.DeepClone(),
                ["units"] = new JsonArray((json["combat"]?["units"] as JsonArray ?? []).OfType<JsonObject>().Select(u =>
                    (JsonNode?)new JsonObject(u.Where(p => Reported.Contains(p.Key) && !(p.Value is JsonValue v && v.TryGetValue<bool>(out var flag) && !flag)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())))).ToArray())
            };
            foreach (var (key, _) in (json["self"] as JsonObject ?? []).ToArray()) if (!Teller.Contains(key)) Drop(json["self"], key);
            return json;
        }
        if (frame.DetailedSelf != false || frame.Self is not { } self) { Magic(json["self"]); Resources(json["self"]); return json; }
        string input = frame.Context.Intent.Text;
        var spells = self.Spells.Where(s => input.Contains(s.Name, StringComparison.OrdinalIgnoreCase) ||
            input.Contains(s.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
        var spellIds = spells.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        json["self"] = JsonNode.Parse(HarnessJson.Serialize(new
        {
            self.ActorId, self.Id, self.Name, self.Species, self.ClassName, self.Background, self.Level, self.Classes,
            self.Identity, self.ArmorClass, self.HitPoints, self.MaxHitPoints, self.TemporaryHitPoints,
            self.Speed, self.Size, self.PassivePerception, self.Darkvision, self.Conditions, self.Exhaustion,
            self.Inventory, self.ActiveWeaponId, self.EquipmentStatus,
            resources = self.Resources.Select(r => new { r.Name, r.Current, r.Maximum }),
            skills = self.Skills.Where(s => s.Proficient || s.Expertise),
            relevantFeatures = self.Features.Where(f => input.Contains(f, StringComparison.OrdinalIgnoreCase)),
            relevantSpells = spells, relevantSpellRoutes = self.SpellRoutes.Where(s => spellIds.Contains(s.SpellId)),
            coverage = "精简角色卡：没列出的不等于没有，完整角色卡用 context_read scope=character。"
        }));
        Empty(json["self"]!.AsObject()); Magic(json["self"]); Resources(json["self"]);
        return json;
    }
    private static void Resources(JsonNode? self)
    {
        foreach (var pool in (self?["resources"] as JsonArray ?? []).OfType<JsonObject>()) pool["name"] = RuleNames.Resource(pool["name"]!.GetValue<string>());
        foreach (string list in new[] { "spellRoutes", "relevantSpellRoutes", "spellGrants" })
            foreach (var route in (self?[list] as JsonArray ?? []).OfType<JsonObject>())
                if (route["resource"]?.GetValue<string>() is { Length: > 0 } name) route["resource"] = RuleNames.Resource(name);
        foreach (var skill in (self?["skills"] as JsonArray ?? []).OfType<JsonObject>()) { Drop(skill, "id", "proficient"); skill["name"] = RuleNames.Name(skill["name"]!.GetValue<string>()); }
    }
    // What a fight has on the map, once: those who fight are combat.units, and board.tokens is left with who else is there, the
    // onlookers and those who fell before this fight began. What was settled reads as the table reads it.
    private static void Fight(JsonObject json)
    {
        if (json["combat"]?["units"] is JsonArray { Count: > 0 } units && json["board"]?["state"]?["tokens"] is JsonArray tokens)
        {
            // A fight on ground of its own is not tied to the pieces on the map of the place: there it is the name that says who is who.
            var fighting = units.OfType<JsonObject>().Select(u => u["id"]?.GetValue<string>()).ToHashSet(); var named = units.OfType<JsonObject>().Select(u => u["name"]?.GetValue<string>()).ToHashSet();
            foreach (var token in tokens.OfType<JsonObject>().Where(t => fighting.Contains(t["id"]?.GetValue<string>()) || t["kind"]?.GetValue<string>() == "creature" && named.Contains(t["name"]?.GetValue<string>()) || t["actorId"] is { } actor && fighting.Contains(actor.GetValue<string>())).ToArray())
                tokens.Remove(token);
        }
        foreach (var entry in (json["combat"]?["recent"] as JsonArray ?? []).OfType<JsonObject>())
            if (entry["text"]?.GetValue<string>() is { } text) entry["text"] = RuleNames.Text(text);
    }
    private static readonly HashSet<string> Report = ["kind", "version", "context", "combat", "self", "agent", "party", "fallen", "tell", "wrapUp"];
    private static readonly HashSet<string> Reported = ["id", "name", "kind", "team", "hitPoints", "maxHitPoints", "conditions", "dead", "stable", "yielded", "fleeing", "fledTo", "withdrawn"];
    private static readonly HashSet<string> Teller = ["actorId", "id", "name", "species", "className", "identity", "hitPoints", "maxHitPoints", "conditions", "equipmentStatus"];
    // What a magic item does; what it does not do is left out.
    private static void Magic(JsonNode? self)
    {
        foreach (var magic in (self?["inventory"] as JsonArray ?? []).OfType<JsonObject>().Select(i => i["magic"]).OfType<JsonObject>())
            foreach (var (key, value) in magic.ToArray())
                if (value is null || value is JsonValue v && (v.TryGetValue<bool>(out var flag) && !flag || v.TryGetValue<double>(out var number) && number == 0)) magic.Remove(key);
    }

    // The records that bear on now in full: this place's, the quests still open, what the words are about and what changed
    // last. The rest by name; world_search opens them. A record is about the words from a likeness of a tenth: in play the ones
    // asked after score .11 to .42, those that merely share a turn of phrase (什么东西, 没有) stay under .09.
    private const int RecalledByWords = 3, RecalledLatest = 3;
    private const double AboutTheWords = .1;
    private static (Domain.WorldMemoryEntry[] Told, Domain.WorldMemoryEntry[] Others) Recalled(Domain.WorldMemoryEntry[] all, string sceneId, string input)
    {
        var relevance = HarnessLongMemory.Relevance(input, all.Select(e => e.Name + "\n" + e.Summary));
        var told = all.Where(e => e.SceneId == sceneId || e.Kind == "quest" && e.Status != "resolved").Select(e => e.Id)
            .Concat(all.Select(e => (e.Id, Score: relevance(e.Name + "\n" + e.Summary))).Where(x => x.Score >= AboutTheWords).OrderByDescending(x => x.Score).ThenBy(x => x.Id, StringComparer.Ordinal).Take(RecalledByWords).Select(x => x.Id))
            .Concat(all.Where(e => e.Status != "resolved").OrderByDescending(e => e.UpdatedSequence).ThenBy(e => e.Id, StringComparer.Ordinal).Take(RecalledLatest).Select(e => e.Id)).ToHashSet(StringComparer.Ordinal);
        return (all.Where(e => told.Contains(e.Id)).ToArray(), all.Where(e => !told.Contains(e.Id)).ToArray());
    }

    // A page of the book read on the way to a place is in the system prompt once the party stands there.
    private static HarnessChatMessage ReadHere(HarnessChatMessage message, string? sceneId)
    {
        if (sceneId is null || message is not { Role: "tool", Name: "adventure_read", IsError: not true } || !message.Content.StartsWith('{')) return message;
        if (JsonNode.Parse(message.Content) is not JsonObject json || json["text"]?.GetValue<string>() is not { } page || !HarnessAdventureBook.About(page, sceneId)) return message;
        json["text"] = HarnessAdventureBook.Known;
        return message with { Content = HarnessProviderJson.Serialize(json) };
    }

    private const string NoInput = "（没有新的玩家输入：把已经结算的战况写成剧情）";
    private const string Tell = "这一段 world_record 要写的就是 deeds：按先后，每一件都写到，不漏、不并掉谁的战果，也不写 deeds 以外的事。句子重新写，不照搬之前的段落。";
    private const string TellAlong = "deeds 是他这一回合已经做完、桌上还没读到的事。你这次写正文，就先按先后把它们写进去，再写他的话引出的反应；写过以后不再另讲。只是 talk、不写正文时不用管。";
    private static Dictionary<string, string> Fighters(JsonObject json) => (json["combat"]?["units"] as JsonArray ?? []).OfType<JsonObject>()
        .Where(u => u["id"] is not null && u["name"] is not null).ToDictionary(u => u["id"]!.GetValue<string>(), u => u["name"]!.GetValue<string>());
    // The settled records as the things to tell: a blow with what came of it, a walk once, and no bookkeeping. Each says who did it.
    public static string[] Deeds(HarnessCombatBeat[] records, Dictionary<string, string> fighters)
    {
        var deeds = new List<(string Actor, string Kind, string Text)>();
        foreach (var record in Steps(records.Where(r => r.Audience == "public").Select(r => new Step(r.Kind, r.ActorId, r.Text, r.Feet))))
        {
            if (record.Kind is "initiative" or "stealth" or "combat.cover") continue;
            // What a blow came to goes with the blow: the wound, the death, and what the weapon's mastery did.
            if ((record.Kind is "damage" or "death" || record.Kind.StartsWith("mastery", StringComparison.Ordinal)) && deeds.Count > 0) deeds[^1] = deeds[^1] with { Text = deeds[^1].Text + record.Text };
            else deeds.Add((record.ActorId, record.Kind, fighters.GetValueOrDefault(record.ActorId) is { } who && !record.Text.Contains(who, StringComparison.Ordinal) ? who + "：" + record.Text : record.Text));
        }
        return deeds.Select((d, i) => (i + 1) + ". " + RuleNames.Text(d.Text)).ToArray();
    }

    // v63: the standing explanations these fields used to carry are in the rule book. The
    // stored frame keeps them for validation; the model gets only state.
    public static JsonObject History(HarnessHistoryContext history)
    {
        var memory = JsonNode.Parse(HarnessProviderJson.Serialize(history))!.AsObject();
        Dehydrate(memory);
        return memory;
    }

    // v63 history for the model: how to read it is in the rule book; ids, versions, groups and
    // the protection list are the server's bookkeeping; a story-only receipt says nothing the
    // narration does not; a settled result is told once; a source is named by its short ref.
    private static void Dehydrate(JsonObject memory)
    {
        string self = memory["actorId"]!.GetValue<string>();
        foreach (string key in new[] { "notice", "protectedOriginals", "actorId" }) memory.Remove(key);
        // What was seen and said is in the passage itself: given the passage, the host's own note of it stays out.
        // A promise or an open question of a fight may say what the passage leaves unsaid, so those go along.
        var told = memory["audiences"]!.AsArray().SelectMany(a => a!["raw"]!.AsArray().Concat(a["relatedOriginalSupplements"]!.AsArray().Select(s => s!["original"])))
            .Where(f => f!["kind"]?.GetValue<string>() == "narration").Select(f => f!["group"]?.GetValue<string>()).ToHashSet();
        // A question and its answer belong to the words they were about: once those are told by a summary, so are they, even
        // where the old words themselves are recalled further down.
        var spoken = memory["audiences"]!.AsArray().SelectMany(a => a!["raw"]!.AsArray())
            .Where(f => f!["kind"]?.GetValue<string>() is "player_input" or "private_player_input").Select(f => f!["source"]!["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        bool Stray(HarnessHistoryFragment f) => f.Kind is "private_question" or "player_answer" or "private_player_answer" && !spoken.Contains(f.Source.Id);
        // What came of an answer is in the passage that tells it.
        bool Answered(HarnessHistoryFragment f) => f.Kind == "player_answer" && told.Contains(f.Group);
        static string Ref(JsonNode source) => HarnessHistorySources.Ref(source.Deserialize<HarnessHistorySource>(HarnessJson.Options)!);
        foreach (var audience in memory["audiences"]!.AsArray().OfType<JsonObject>())
        {
            if (audience["audience"]!.GetValue<string>() == self) audience["audience"] = "private";
            // In the order it happened: by the last thing each one covers.
            audience["summaries"] = new JsonArray(audience["summaries"]!.AsArray().OrderBy(s => s!["sources"]!.AsArray().Max(source => source!["sequence"]!.GetValue<int>())).Select(summary =>
            {
                var sources = summary!["sources"]!.AsArray().Select(source => (Cited: source!["id"] + "/" + source["part"], Ref: Ref(source))).ToArray();
                // The summarizer cites "id/part"; longer citations first so "x/private" never cuts "x/private:1".
                // It may also name the audience by the actor's id, which the history calls private.
                string text = sources.OrderByDescending(s => s.Cited.Length)
                    .Aggregate(summary["text"]!.GetValue<string>(), (text, s) => text.Replace(s.Cited, s.Ref, StringComparison.Ordinal))
                    .Replace(self, "private", StringComparison.Ordinal);
                return (JsonNode)new JsonObject
                {
                    ["tier"] = summary["tier"]!.GetValue<string>(),
                    ["sources"] = new JsonArray(sources.Select(s => s.Ref).Distinct().Take(MaximumRefs).Select(r => (JsonNode)JsonValue.Create(r)).ToArray()),
                    ["text"] = text
                };
            }).ToArray());
            foreach (string list in new[] { "raw", "relatedOriginalSupplements" })
            {
                var rows = audience[list]!.AsArray();
                var lean = HarnessHistorySources.Told(rows.Select(row => (list == "raw" ? row! : row!["original"]!).Deserialize<HarnessHistoryFragment>(HarnessJson.Options)!))
                    .Where(f => !NothingNew(f) && !(list == "raw" && Stray(f)) && !Answered(f) && !(f.Kind is "model_reported_statement" or "model_reported_observation" && told.Contains(f.Group))).Select(f => (JsonNode)HarnessHistorySources.Row(f with { Text = Plain(f) })).ToArray();
                audience[list] = new JsonArray(lean);
            }
        }
    }

    private const int MaximumRefs = 8;
    // A receipt that settled nothing it can name; and a note beside a public telling outside a fight: what is still open
    // is in the world records, which can be closed, and such a note cannot.
    private static bool NothingNew(HarnessHistoryFragment f) => NothingSettled(f.Kind, f.Text) ||
        HarnessHistorySources.Note(f) && f.Audience == "public" && f.Round is null;
    private static bool NothingSettled(string? kind, string text) => kind == "settled_result" &&
        (SettledOnce(text).Length == 0 || text.EndsWith(HarnessHistorySources.NarrationOnlyNote, StringComparison.Ordinal) || text is Domain.StoryAdvance.Unnamed or HarnessHistorySources.BoardNote);

    // What the history summarizer reads in v63: the same lean sources the host sees.
    public static HarnessHistoryFragment[] Lean(HarnessHistoryFragment[] sources)
    {
        var lean = HarnessHistorySources.Told(sources).Where(s => !NothingNew(s)).Select(s => s with { Text = Plain(s) }).ToArray();
        return lean.Length > 0 ? lean : sources;
    }

    // What the engine settled, in the names the players read; what people said and wrote stays as it is.
    private static string Plain(HarnessHistoryFragment f) => f.Kind == "settled_result" ? RuleNames.Text(SettledOnce(f.Text)) : SettledOnce(f.Text);

    // A walk is where it led and how far that was, not each square of it, and whose turn it became is said by who acts.
    private sealed record Step(string Kind, string ActorId, string Text, int? Feet);
    private static Step[] Steps(IEnumerable<Step> log)
    {
        var steps = new List<Step>();
        foreach (var step in log.Where(s => s.Kind is not ("turn" or "combat.end_turn")))
            if (step is { Kind: "combat.move", Feet: { } feet } && steps.LastOrDefault() is { Kind: "combat.move", Feet: { } gone } last && last.ActorId == step.ActorId)
                steps[^1] = step with { Text = step.Text.Replace($"消耗{feet}尺", $"消耗{gone + feet}尺", StringComparison.Ordinal), Feet = gone + feet };
            else steps.Add(step);
        return [.. steps.Select(s => s.Feet is { } feet ? s with { Text = s.Text.Replace($"消耗{feet}尺", $"走了{feet}尺", StringComparison.Ordinal) } : s)];
    }

    // Combat lines already carry every number in the summary text; a check's numbers are
    // only in the structured part, so they become one short line.
    private static string SettledOnce(string text)
    {
        int at = text.IndexOf(HarnessHistorySources.SettledMarker, StringComparison.Ordinal);
        if (at < 0) return text;
        string summary = text[..at];
        JsonNode? settled;
        try { settled = JsonNode.Parse(text[(at + HarnessHistorySources.SettledMarker.Length)..]); }
        catch (System.Text.Json.JsonException) { return text; }
        if (settled?["combatLog"] is JsonArray { Count: > 0 } log && log.OfType<JsonObject>().Select(l => new Step(l["kind"]?.GetValue<string>() ?? "",
                l["actorId"]?.GetValue<string>() ?? "", l["text"]?.GetValue<string>() ?? "", l["feet"]?.GetValue<int>())).ToArray() is var fought && string.Join("\n", fought.Select(l => l.Text)) == summary)
            summary = string.Join("\n", Steps(fought).Select(s => s.Text));
        if (settled?["check"] is not JsonObject check) return summary;
        string skill = check["skill"]?.GetValue<string>() is { Length: > 0 } named ? "/" + named : "";
        int modifier = check["modifier"]?.GetValue<int>() ?? 0;
        string rolls = string.Join(",", check["rolls"]!.AsArray().Select(r => r!.GetValue<int>()));
        string line = $"检定 {check["ability"]}{skill} d20[{rolls}]{(modifier < 0 ? "" : "+")}{modifier}={check["total"]}";
        if (check["hasDc"]?.GetValue<bool>() == true) line += $" 对 DC {check["dc"]}，{(check["success"]?.GetValue<bool>() == true ? "成功" : "失败")}";
        return summary == HarnessHistorySources.CheckedOnlyNote ? line : summary + "\n" + line;
    }

    // Where everyone stands, in words and numbers: hashes, addresses and flags are the server's; the current map is
    // told once, and what already stands on it needs no second listing as something to place.
    private static void Board(JsonObject? board, bool showsMap, bool combat)
    {
        if (board is null) return;
        if (combat) Drop(board, "sources", "maps"); // the engine sets a fight's board; its host places nobody and changes no map
        if (!showsMap) board.Remove("images");
        else foreach (var image in (board["images"] as JsonArray ?? []).OfType<JsonObject>()) Drop(image, "base64", "hash", "mediaType"); // the picture itself goes along as an attachment
        var state = board["state"] as JsonObject; string? current = state?["map"]?["id"]?.GetValue<string>();
        var maps = (board["maps"] as JsonArray ?? []).OfType<JsonObject>().Where(m => m["id"]?.GetValue<string>() != current).ToArray();
        foreach (var map in maps.Append(state?["map"] as JsonObject)) Drop(map, "contentHash", "imageUrl");
        if (!combat) board["maps"] = new JsonArray(maps.Select(m => (JsonNode?)m.DeepClone()).ToArray());
        var tokens = (state?["tokens"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
        foreach (var token in tokens)
        {
            Drop(token, "label", "hasHitPoints", "hasMaxHitPoints");
            foreach (string axis in new[] { "x", "y" }) if (token[axis] is { } at) token[axis] = Math.Round(at.GetValue<double>(), 4);
            Empty(token);
        }
        if (state is not null) { Drop(state, "version", "sceneId"); Empty(state); state["tokens"] ??= new JsonArray(); }
        var placed = tokens.Where(t => t["onMap"]?.GetValue<bool>() != false).Select(t => t["id"]?.GetValue<string>()).ToHashSet();
        if (!combat) board["sources"] = new JsonArray((board["sources"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(s => s["kind"]?.GetValue<string>() != "existing" || !placed.Contains(s["id"]?.GetValue<string>()))
            .Select(s => { Drop(s, "notice"); Empty(s); return (JsonNode?)s.DeepClone(); }).ToArray());
        // The map tells who stands on it; a piece in hand is among the sources.
        if (!combat && state is not null) state["tokens"] = new JsonArray(tokens.Where(t => t["onMap"]?.GetValue<bool>() != false).Select(t => (JsonNode?)t.DeepClone()).ToArray());
    }

    // The sheet as a host reads it: what the character is good at, holds and suffers. An ordinary skill or save is the
    // ability's own modifier, an empty slot says nothing, and the round's context need not introduce the character again.
    private static void Self(JsonObject json)
    {
        if (json["self"] is not JsonObject self) return;
        (json["context"]?["intent"]?["context"] as JsonObject)?.Remove("character");
        foreach (string list in new[] { "skills", "savingThrows" })
            if (self[list] is JsonArray all)
                self[list] = new JsonArray(all.OfType<JsonObject>().Where(s => s["proficient"]?.GetValue<bool>() == true || s["expertise"]?.GetValue<bool>() == true)
                    .Select(s => { Drop(s, "id", "proficient"); return (JsonNode?)s.DeepClone(); }).ToArray());
        foreach (string gear in new[] { "loadout", "wearables" })
            if (self[gear]?["slots"] is JsonArray slots)
            {
                Drop(self[gear], "notice");
                self[gear]!["slots"] = new JsonArray(slots.OfType<JsonObject>().Where(s => s["itemId"]?.GetValue<string>() is { Length: > 0 }).Select(s => (JsonNode?)s.DeepClone()).ToArray());
            }
        Empty(self);
    }

    private static void Empty(JsonObject node)
    {
        foreach (var (key, value) in node.ToArray())
        {
            if (value is JsonObject child) Empty(child);
            else if (value is JsonArray list) foreach (var item in list.OfType<JsonObject>()) Empty(item);
            if (value is null || value is JsonArray { Count: 0 } || value is JsonObject { Count: 0 } || value is JsonValue v && v.TryGetValue<string>(out var text) && text.Length == 0)
                node.Remove(key);
        }
    }

    private static void Strip(JsonObject json)
    {
        foreach (string key in new[] { "contract", "phase", "availableTools", "narrativeContract" }) json.Remove(key);
        if (json["party"] is JsonArray { Count: 0 }) json.Remove("party");
        foreach (var action in (json["context"]?["intent"]?["context"]?["recentActions"] as JsonArray ?? []).OfType<JsonObject>())
            if (action["result"]?.GetValue<string>() is { } result && result.EndsWith(HarnessHistorySources.NarrationOnlyNote, StringComparison.Ordinal))
                action.Remove("result");
            else foreach (string line in new[] { "input", "result" })
                if (action[line]?.GetValue<string>() is { } said) action[line] = RuleNames.Text(said);
        Authored(json, json["agent"]?["role"]?.GetValue<string>() == "combat");
        Drop(json["dmChecklist"], "instructions");
        Drop(json["dmChecklist"]?["progress"], "notice");
        Drop(json["scenePresentation"], "notice");
        Drop(json["board"], "notice", "coordinates");
        Drop(json["supplies"], "notice", "sceneId"); Goods(json["supplies"]);
        Drop(json["workingContext"], "coverage");
        // Every place known is in knownScenes, with the id the tools take.
        Drop(json["context"]?["intent"]?["context"], "knownPlaces");
        // Who is here is told in full in workingContext.
        var described = (json["workingContext"]?["people"] as JsonArray ?? []).Select(p => p?["name"]?.GetValue<string>()).ToHashSet();
        if (json["context"]?["intent"]?["context"]?["people"] is JsonArray near)
            foreach (var person in near.OfType<JsonObject>().Where(p => described.Contains(p["name"]?.GetValue<string>())).ToArray()) near.Remove(person);
        foreach (var candidate in (json["context"]?["intent"]?["candidates"] as JsonArray ?? []).OfType<JsonObject>())
        {
            // Changing gear is its own label; a target the label already names is not named again.
            if (candidate["category"]?.GetValue<string>() == "equipment") Drop(candidate["details"], "range", "note");
            if (candidate["details"]?["targetLabel"]?.GetValue<string>() is { } target && candidate["label"]!.GetValue<string>().Contains(target, StringComparison.Ordinal)) Drop(candidate["details"], "targetLabel");
            if (candidate["details"]?["cost"]?.GetValue<string>() is "无" or "0 秒") Drop(candidate["details"], "cost");
            // That a trip takes everyone and stops for what happens on the way is in the rule book.
            if (candidate["details"]?["note"]?.GetValue<string>() is { } note)
                candidate["details"]!["note"] = note.EndsWith(ActionInformation.Stops, StringComparison.Ordinal) ? note[..^("，" + ActionInformation.Together + ActionInformation.Stops).Length] : note == ActionInformation.Together + "。" ? "" : note;
            Empty(candidate);
        }
        Drop(json["readPreload"]?["encounter"], "notice", "tactics");
        Drop(json["readPreload"], "rulesScope");
        Records(json);
        foreach (var person in (json["workingContext"]?["people"] as JsonArray ?? []).OfType<JsonObject>())
        {
            Drop(person, "summaryLength", "sourceTotal");
            if (person["summaryTruncated"]?.GetValue<bool>() == false) person.Remove("summaryTruncated");
        }
        // Every recorded step belongs to this input: its id, actor and words are said once.
        if (json["dmChecklist"]?["progress"] is JsonObject progress)
        {
            string input = json["context"]?["intent"]?["text"]?.GetValue<string>() ?? "";
            progress.Remove("actorId");
            foreach (var step in (progress["recordedSteps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                // The lines of a fight are its summary over again, with every square and hit point beside them.
                Drop(step["result"], "intentId", "combatLog"); Named(step["result"]);
                if (step["origin"]?["input"]?.GetValue<string>() == input) Drop(step["origin"], "input");
                Empty(step);
            }
            foreach (var receipt in (progress["toolReceipts"] as JsonArray ?? []).OfType<JsonObject>()) Empty(receipt);
        }
    }

    // v63: a context read is the same state as the frame, so it reads the same way.
    // What came back between two steps (a roll, an answer, a finished battle). The run keeps the whole packet; the model reads
    // what it cannot find in the latest state: how it ended and what was said, not positions, layouts and hashes.
    private static HarnessChatMessage Packet(HarnessChatMessage message)
    {
        JsonObject? json;
        try { json = JsonNode.Parse(message.Content) as JsonObject; }
        catch (JsonException) { return message; }
        if (json is null) return message;
        if (json["confirmedResult"] is JsonObject confirmed) Drop(confirmed, "rollId", "intentId", "rulingId", "contentActionId");
        if (json["combatReturn"] is JsonObject battle)
        {
            var units = (battle["units"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
            string Name(string? id) => units.FirstOrDefault(u => u["id"]?.GetValue<string>() == id)?["name"]?.GetValue<string>() ?? "";
            static bool Public(JsonNode node) => node["audience"]?.GetValue<string>() == "public";
            var story = (battle["story"] as JsonArray ?? []).OfType<JsonObject>().Where(s => !NothingSettled(s["kind"]?.GetValue<string>(), s["text"]?.GetValue<string>() ?? ""))
                .Select(s => (JsonNode)new JsonObject { ["actorName"] = Name(s["actorId"]?.GetValue<string>()), ["kind"] = s["kind"]?.DeepClone(),
                    ["audience"] = Public(s) ? null : "private", ["text"] = s["text"]?.DeepClone() }).ToArray();
            string? ending = battle["ending"]?["entry"]?["text"]?.GetValue<string>();
            battle["units"] = new JsonArray(units.Select(u => (JsonNode)new JsonObject { ["name"] = u["name"]?.DeepClone(), ["team"] = u["team"]?.DeepClone(), ["hitPoints"] = u["hitPoints"]?.DeepClone(),
                ["conditions"] = u["conditions"]?.DeepClone(), ["withdrawn"] = u["withdrawn"]?.GetValue<bool>() == true ? true : null, ["fledTo"] = u["fledTo"]?.DeepClone(), ["audience"] = Public(u) ? null : "private" }).ToArray());
            battle["story"] = new JsonArray(story);
            battle["ending"] = ending;
            Drop(battle, "id", "battleId", "actor", "boardLayout", "course", "elapsedSeconds", "sceneId");
        }
        Empty(json);
        return message with { Content = HarnessProviderJson.Serialize(json) };
    }

    private const string Echo = "\n\nReceived arguments:\n";
    private static HarnessChatMessage Result(HarnessChatMessage message, bool combat)
    {
        if (message.Role == "user" && message.Content.StartsWith('{')) return Packet(message);
        // The arguments that did not fit the tool stand in the call just before.
        if (message is { Role: "tool", IsError: true } && message.Content.IndexOf(Echo, StringComparison.Ordinal) is > 0 and var echo) return message with { Content = message.Content[..echo] };
        if (message.Role != "tool" || !message.Content.StartsWith('{')) return message;
        JsonObject? json;
        try { json = JsonNode.Parse(message.Content) as JsonObject; }
        catch (JsonException) { return message; }
        if (json is null) return message;
        if (message.Name != "context_read")
        {
            // What was done is its summary; the lines of the fight say it again with every square and hit point.
            bool logged = (json["resolution"] as JsonObject)?["combatLog"] is not null; Drop(json["resolution"], "combatLog");
            return Named(json["resolution"]) || logged ? message with { Content = HarnessProviderJson.Serialize(json) } : message;
        }
        Authored(json, combat);
        Records(json);
        if ((json["entries"] as JsonArray)?.FirstOrDefault()?["claimed"] is not null) Goods(json);
        Notices(json);
        if (json["self"] is JsonObject self) { Empty(self); Magic(self); }
        return message with { Content = HarnessProviderJson.Serialize(json) };
    }

    // A result's line in the names the players read.
    private static bool Named(JsonNode? result)
    {
        if ((result as JsonObject)?["summary"]?.GetValue<string>() is not { } summary || RuleNames.Text(summary) is var text && text == summary) return false;
        result!["summary"] = RuleNames.Text(summary); return true;
    }

    private static void Notices(JsonNode? node)
    {
        if (node is JsonObject o) { o.Remove("notice"); foreach (var (_, child) in o) Notices(child); }
        else if (node is JsonArray a) foreach (var child in a) Notices(child);
    }

    // What can be taken here, as whoever takes it needs it: what it is called, how much is left and where it lies. Goods the host put
    // on record itself keep the rest as well, for it is by that they are changed (world_record.supplies).
    public static JsonObject Good(Domain.StorySupply s)
    {
        bool own = s.Source.Kind is Domain.StorySupplies.Stock or Domain.StorySupplies.Left;
        var row = new JsonObject { ["id"] = s.Id, ["itemId"] = s.ItemId, ["name"] = RuleNames.Name(s.Called), ["remaining"] = s.Remaining, ["unit"] = s.Unit, ["look"] = s.Look };
        if (s.Source.Kind == Domain.StorySupplies.Stock) row["store"] = s.Source.Id;
        if (!own) { row["quantity"] = s.Quantity; row["permission"] = s.Permission; row["source"] = JsonNode.Parse(HarnessJson.Serialize(s.Source)); }
        Empty(row);
        return row;
    }
    private static void Goods(JsonNode? supplies)
    {
        if (supplies?["entries"] is JsonArray entries)
            supplies["entries"] = new JsonArray(entries.Select(e => (JsonNode)Good(e.Deserialize<Domain.StorySupply>(HarnessJson.Options)!)).ToArray());
    }

    // The scene's authored entry text does not follow the story; its names say so.
    private static void Authored(JsonObject json, bool combat)
    {
        if (combat) return;
        // The scene's summary is there once: with its presentation when the frame has one.
        if (json["scenePresentation"]?["currentSummary"]?.GetValue<string>() is { Length: > 0 }) Drop(json["context"]?["intent"]?["context"], "situation");
        Rename(json["context"]?["intent"]?["context"], "situation", "authoredSituation");
        Rename(json["scenePresentation"], "currentSummary", "authoredSummary");
        static void Rename(JsonNode? node, string from, string to)
        {
            if (node is JsonObject o && o[from] is { } value) { o.Remove(from); o[to] = value; }
        }
    }

    // A world record's revision counters, author and origin are the server's; the model
    // needs its id, what it says, where, and who may know it.
    private static void Records(JsonObject json)
    {
        var records = new[] { json["context"]?["knownMemory"], json["workingContext"]?["publicEvidence"], json["workingContext"]?["dmOnly"] }
            .Concat((json["workingContext"]?["people"] as JsonArray ?? []).Select(person => person?["sources"]));
        foreach (var record in records.OfType<JsonArray>().SelectMany(list => list).OfType<JsonObject>())
        {
            Drop(record, "revision", "originSequence", "updatedSequence", "actorId");
            if (record["source"] is JsonValue) record.Remove("source");
            if (record["hidden"]?.GetValue<bool>() == false) record.Remove("hidden");
            if (record["revealSceneId"]?.GetValue<string>() == "") record.Remove("revealSceneId");
        }
    }

    private static void Drop(JsonNode? node, params string[] keys) { if (node is JsonObject o) foreach (var key in keys) o.Remove(key); }
}
