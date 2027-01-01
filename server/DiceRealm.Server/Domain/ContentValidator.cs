using System.Diagnostics.CodeAnalysis;

namespace DiceRealm.Server.Domain;

public static class ContentValidator
{
    private const int MaxLongText = 8_000;
    private const int MaxPrompt = 16_000;

    public static void Validate(AdventureDocument document)
    {
        ValidateNotNull(document, "document");
        if (document.FormatVersion != 1) Invalid("formatVersion", "must be 1");

        ValidateId(document.Id, "id");
        ValidateRequiredOneLine(document.Version, 80, "version");
        ValidateRequiredOneLine(document.Name, 120, "name");
        ValidateId(document.StartSceneId, "startSceneId");
        if (document.Clock is < 0 or >= 1440) Invalid("clock", "must be minutes after midnight, 0 to 1439");
        ValidateText(document.SourceText, 200_000, "sourceText");
        ValidateOneLine(document.StyleProfile, 120, "styleProfile");

        var constraints = RequireArray(document.VisualConstraints, "visualConstraints");
        if (constraints.Length > 8) Invalid("visualConstraints", "must contain at most 8 entries");
        for (var i = 0; i < constraints.Length; i++)
            ValidateOneLine(constraints[i], 240, $"visualConstraints[{i}]");

        var scenes = RequireArray(document.Scenes, "scenes");
        var items = RequireArray(document.Items, "items");
        var quests = RequireArray(document.Quests, "quests");
        var npcs = RequireArray(document.Npcs, "npcs");
        var factions = RequireArray(document.Factions, "factions");
        var branches = RequireArray(document.Branches, "branches");

        if (scenes.Length is < 1 or > 200) Invalid("scenes", "must contain 1 to 200 entries");

        var sceneIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < scenes.Length; i++)
        {
            var path = $"scenes[{i}].id";
            ValidateId(scenes[i].Id, path);
            if (!sceneIds.Add(scenes[i].Id)) Invalid(path, "must be unique");
        }
        if (!sceneIds.Contains(document.StartSceneId)) Invalid("startSceneId", "must reference a scene");

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < items.Length; i++)
        {
            var path = $"items[{i}]";
            ValidateId(items[i].Id, path + ".id");
            if (!itemIds.Add(items[i].Id)) Invalid(path + ".id", "must be unique");
            ValidateRequiredOneLine(items[i].Name, 120, path + ".name");
            if (items[i].Magic is { } magic) ValidateMagic(magic, path + ".magic");
        }

        var questIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < quests.Length; i++)
        {
            var path = $"quests[{i}].id";
            ValidateId(quests[i].Id, path);
            if (!questIds.Add(quests[i].Id)) Invalid(path, "must be unique");
        }

        if (document.People is { } people && (people.Length > 200 || people.Any(p => string.IsNullOrWhiteSpace(p) || p.Trim() != p || p.Length > 40 || p.Any(char.IsControl)) || people.Distinct(StringComparer.Ordinal).Count() != people.Length))
            Invalid("people", "must hold at most 200 different names of at most 40 characters");
        var npcIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < npcs.Length; i++)
        {
            var path = $"npcs[{i}].id";
            ValidateId(npcs[i].Id, path);
            if (!npcIds.Add(npcs[i].Id)) Invalid(path, "must be unique");
        }

        var factionIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < factions.Length; i++)
        {
            var path = $"factions[{i}].id";
            ValidateId(factions[i].Id, path);
            if (!factionIds.Add(factions[i].Id)) Invalid(path, "must be unique");
        }

        if (document.Level2Milestone is not null)
            ValidateCondition(document.Level2Milestone, "level2Milestone", sceneIds);
        if (document.PartySize is < 1 or > 8) Invalid("partySize", "must be between 1 and 8");
        if (document.Experience is not null)
        {
            var awards = RequireArray(document.Experience, "experience");
            if (awards.Length > 200) Invalid("experience", "must contain at most 200 entries");
            var awardIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < awards.Length; i++)
            {
                var path = $"experience[{i}]";
                ValidateId(awards[i].Id, path + ".id");
                if (!awardIds.Add(awards[i].Id)) Invalid(path + ".id", "must be unique");
                ValidateRequiredOneLine(awards[i].Reason, 120, path + ".reason");
                if (awards[i].Amount is < 1 or > 100000) Invalid(path + ".amount", "must be between 1 and 100000");
                ValidateCondition(awards[i].When, path + ".when", sceneIds);
                if (awards[i].When is { All.Length: 0, Any.Length: 0 }) Invalid(path + ".when", "must name what earns it");
                if (awards[i].About?.FirstOrDefault(id => !sceneIds.Contains(id) && document.Npcs.All(n => n.Id != id) && scenes.All(s => s.Encounter?.Id != id)) is { } unknown)
                    Invalid(path + ".about", "names nothing in this adventure: " + unknown);
            }
        }

        var actionIds = new HashSet<string>(StringComparer.Ordinal);
        var encounterIds = new HashSet<string>(StringComparer.Ordinal);
        var enemyIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < scenes.Length; i++)
            // Scripted effects hand out only narrative items; magic items are awarded by the host (party_award).
            ValidateScene(scenes[i], $"scenes[{i}]", sceneIds, document.Items.Where(x => x.Magic is null).Select(x => x.Id).ToHashSet(StringComparer.Ordinal),
                actionIds, encounterIds, enemyIds);

        for (var i = 0; i < quests.Length; i++)
            ValidateQuest(quests[i], $"quests[{i}]", sceneIds);

        for (var i = 0; i < npcs.Length; i++)
            ValidateNpc(npcs[i], $"npcs[{i}]", sceneIds, factionIds);
        for (var i = 0; i < scenes.Length; i++)
            if (scenes[i].Encounter is { } encounter)
                for (var j = 0; j < encounter.Enemies.Length; j++)
                    if (encounter.Enemies[j].NpcId is { } npcId && !npcIds.Contains(npcId))
                        Invalid($"scenes[{i}].encounter.enemies[{j}].npcId", "must reference an npc");

        for (var i = 0; i < scenes.Length; i++) if (scenes[i].Patience is < 0 or > 20) Invalid($"scenes[{i}].patience", "must be 0 to 20 rounds");
        for (var i = 0; i < factions.Length; i++)
            ValidateFaction(factions[i], $"factions[{i}]", sceneIds);

        foreach (var (stock, i) in (document.Stocks ?? []).Select((s, i) => (s, i)))
        {
            ValidateText(stock.Name, 60, $"stocks[{i}].name"); ValidateCondition(stock.Here, $"stocks[{i}].here", sceneIds);
            if (stock.Id is not { Length: > 0 and <= 80 } || document.Stocks!.Count(s => s.Id == stock.Id) != 1 || stock.Items is not { Length: >= 1 and <= 40 }) Invalid($"stocks[{i}]", "needs a unique id and 1 to 40 items");
            if (stock.SceneIds is not { Length: >= 1 } || stock.SceneIds.Any(s => !sceneIds.Contains(s))) Invalid($"stocks[{i}].sceneIds", "must reference scenes");
            if (stock.Kind is { } kind && !StoryStores.Kinds.Contains(kind)) Invalid($"stocks[{i}].kind", "must be one of " + string.Join(", ", StoryStores.Kinds));
            if (stock.Items.Any(x => x is null || x.Quantity is < 1 or > 9999 || x.Unit is not { Length: > 0 and <= 24 } || x.ItemId.Length == 0 == (x.Name.Length == 0) ||
                x.ItemId.Length > 0 && !StoryInventory.CatalogIds(includeWearables: true).Contains(x.ItemId) || x.Look.Length > 0 && ItemLooks.Of(x.Look) is null)) Invalid($"stocks[{i}].items", "each names one catalogue item, or a thing without rules, with a quantity and a unit");
        }
        if (document.Revival is { } revival)
        {
            if (!sceneIds.Contains(revival.SceneId ?? "")) Invalid("revival.sceneId", "must reference a scene");
            if (!npcIds.Contains(revival.NpcId ?? "")) Invalid("revival.npcId", "must reference an npc");
            if (revival.Prices is not { Length: >= 1 and <= 20 } prices || prices.Any(p => p is < 1 or > 100_000))
                Invalid("revival.prices", "must contain 1 to 20 prices of 1 to 100000 gold pieces, by character level");
            ValidateText(revival.Text, MaxLongText, "revival.text");
            if (revival.Text.Length == 0) Invalid("revival.text", "must not be empty");
        }

        if (document.Chapters is { } chapters)
        {
            if (chapters.Length is < 1 or > 32) Invalid("chapters", "must contain 1 to 32 chapters");
            var chapterIds = new HashSet<string>(StringComparer.Ordinal); var covered = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < chapters.Length; i++)
            {
                var chapter = chapters[i]; var path = $"chapters[{i}]";
                if (chapter is null) Invalid(path, "must be an object");
                ValidateId(chapter!.Id, path + ".id");
                // A quote names its source by id, so a chapter cannot share one with a place.
                if (!chapterIds.Add(chapter.Id) || sceneIds.Contains(chapter.Id)) Invalid(path + ".id", "must be unique");
                ValidateRequiredOneLine(chapter.Title, 160, path + ".title");
                foreach (var id in RequireArray(chapter.SceneIds, path + ".sceneIds"))
                    if (!sceneIds.Contains(id ?? "") || !covered.Add(id!)) Invalid(path + ".sceneIds", "must reference scenes, each in one chapter");
                ValidateText(chapter.Text, 60_000, path + ".text");
                if (string.IsNullOrWhiteSpace(chapter.Text)) Invalid(path + ".text", "must not be empty");
            }
        }

        var branchPairs = new HashSet<(string Id, string Choice)>();
        for (var i = 0; i < branches.Length; i++)
        {
            var branch = branches[i];
            var path = $"branches[{i}]";
            ValidateId(branch.Id, path + ".id");
            ValidateId(branch.Choice, path + ".choice");
            ValidateRequiredOneLine(branch.Label, 160, path + ".label");
            ValidateCondition(branch.When, path + ".when", sceneIds);
            if (!branchPairs.Add((branch.Id, branch.Choice)))
                Invalid(path, "id and choice pair must be unique");
        }

        ValidateInitialKnowledge(document.InitialKnowledge, sceneIds);
        _ = AdventureOpenings.SelectScene(document);
        if (document.Opening?.About?.FirstOrDefault(id => !sceneIds.Contains(id) && document.Npcs.All(n => n.Id != id)) is { } unheard)
            Invalid("opening.about", "names nobody and no place in this adventure: " + unheard);
    }

    // Optional, non-mechanical opening knowledge added by preparation. Null is the legacy shape
    // and keeps a document's serialized fingerprint unchanged.
    private static void ValidateInitialKnowledge(InitialKnowledgeEntry[]? entries, HashSet<string> sceneIds)
    {
        if (entries is null) return;
        var array = RequireArray(entries, "initialKnowledge");
        if (array.Length > 400) Invalid("initialKnowledge", "must contain at most 400 entries");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < array.Length; i++)
        {
            var entry = array[i];
            var path = $"initialKnowledge[{i}]";
            ValidateId(entry.Id, path + ".id");
            if (!ids.Add(entry.Id)) Invalid(path + ".id", "must be unique");
            if (entry.Kind is not ("npc" or "quest" or "place" or "clue"))
                Invalid(path + ".kind", "must be npc, quest, place, or clue");
            ValidateRequiredOneLine(entry.Name, 80, path + ".name");
            ValidateText(entry.Summary, 800, path + ".summary");
            ValidateNotNull(entry.SceneId, path + ".sceneId");
            if (entry.SceneId.Length > 0)
            {
                ValidateId(entry.SceneId, path + ".sceneId");
                if (!sceneIds.Contains(entry.SceneId)) Invalid(path + ".sceneId", "must reference a scene");
            }
            ValidateNotNull(entry.RevealSceneId, path + ".revealSceneId");
            if (entry.Visibility is not ("host" or "public" or "arrival"))
                Invalid(path + ".visibility", "must be host, public, or arrival");
            if (entry.Visibility == "arrival")
            {
                if (entry.RevealSceneId.Length == 0) Invalid(path + ".revealSceneId", "is required for arrival knowledge");
                ValidateId(entry.RevealSceneId, path + ".revealSceneId");
                if (!sceneIds.Contains(entry.RevealSceneId)) Invalid(path + ".revealSceneId", "must reference a scene");
            }
            else if (entry.RevealSceneId.Length != 0)
                Invalid(path + ".revealSceneId", "must be empty unless visibility is arrival");
        }
    }

    private static void ValidateScene(ContentScene scene, string path, HashSet<string> sceneIds,
        HashSet<string> itemIds, HashSet<string> actionIds, HashSet<string> encounterIds,
        HashSet<string> enemyIds)
    {
        ValidateRequiredOneLine(scene.Title, 160, path + ".title");
        ValidateText(scene.Summary, MaxLongText, path + ".summary");
        ValidateText(scene.Arrival, MaxLongText, path + ".arrival");
        if (scene.Ground is not null) { ValidateText(scene.Ground, 1000, path + ".ground"); if (string.IsNullOrWhiteSpace(scene.Ground)) Invalid(path + ".ground", "must say what the map shows, or be absent"); }
        ValidateText(scene.ImagePrompt, MaxPrompt, path + ".imagePrompt");
        if (scene.Weather is not null && !WorldClock.Weathers.ContainsKey(scene.Weather)) Invalid(path + ".weather", "must be clear, rain or fog");
        if (scene.Ambience is not null && scene.Ambience != "inn") Invalid(path + ".ambience", "must be inn");
        if (scene.Setting is not null && !SceneMusic.Settings.Contains(scene.Setting)) Invalid(path + ".setting", "must be dungeon, town or wild");
        if (!float.IsFinite(scene.X) || scene.X is < 0 or > 1) Invalid(path + ".x", "must be finite and between 0 and 1");
        if (!float.IsFinite(scene.Y) || scene.Y is < 0 or > 1) Invalid(path + ".y", "must be finite and between 0 and 1");

        if (scene.Hazards is { } hazards)
        {
            if (hazards.Length is < 1 or > 3 || hazards.Select(h => h?.Terrain).Distinct().Count() != hazards.Length) Invalid(path + ".hazards", "must hold one entry for each kind of ground");
            for (int i = 0; i < hazards.Length; i++)
            {
                if (hazards[i]?.Terrain is not ("fire" or "gap" or "topple")) Invalid($"{path}.hazards[{i}].terrain", "must be fire, gap or topple");
                if (!Rules.Dice(hazards[i].Damage) || hazards[i].Damage is not { Choices: null }) Invalid($"{path}.hazards[{i}].damage", "must be dice (count, die), a bonus and a damage type");
                if (hazards[i].Prone is { } lying && (hazards[i].Terrain != "fire" || !Rules.Dice(lying) || lying.Choices is not null)) Invalid($"{path}.hazards[{i}].prone", "only a fire hurts otherwise whoever lies in it");
            }
        }
        var exits = RequireArray(scene.Exits, path + ".exits");
        if (exits.Length > 32) Invalid(path + ".exits", "must contain at most 32 entries");
        var exitTargets = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < exits.Length; i++)
        {
            var exit = exits[i];
            var exitPath = $"{path}.exits[{i}]";
            ValidateId(exit.Target, exitPath + ".target");
            if (!sceneIds.Contains(exit.Target)) Invalid(exitPath + ".target", "must reference a scene");
            if (!exitTargets.Add(exit.Target)) Invalid(exitPath + ".target", "must be unique in the scene");
            if (exit.Seconds is < 0 or > 86_400) Invalid(exitPath + ".seconds", "must be between 0 and 86400");
            if (exit.Side is not null && !MapExits.Sides.ContainsKey(exit.Side)) Invalid(exitPath + ".side", "must be a compass direction such as north or southwest");
            ValidateCondition(exit.When, exitPath + ".when", sceneIds);
        }

        var actions = RequireArray(scene.Actions, path + ".actions");
        if (actions.Length > 80) Invalid(path + ".actions", "must contain at most 80 entries");
        var actionPairs = new HashSet<(string Kind, string Target)>();
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var actionPath = $"{path}.actions[{i}]";
            ValidateId(action.Id, actionPath + ".id");
            if (!actionIds.Add(action.Id)) Invalid(actionPath + ".id", "must be globally unique");
            ValidateActionKind(action.Kind, actionPath + ".kind");
            ValidatePlainText(action.Target, 80, actionPath + ".target", required: false);
            ValidateRequiredOneLine(action.Label, 160, actionPath + ".label");
            if (!actionPairs.Add((action.Kind, action.Target)))
                Invalid(actionPath, "kind and target pair must be unique in the scene");
            ValidateCondition(action.When, actionPath + ".when", sceneIds);
            if (action.Check is not null) ValidateCheck(action.Check, actionPath + ".check");
            ValidateOutcome(action.Success, actionPath + ".success", sceneIds, itemIds);
            ValidateOutcome(action.Failure, actionPath + ".failure", sceneIds, itemIds);
            ValidateEffects(action.Always, actionPath + ".always", itemIds);
        }

        var variants = RequireArray(scene.Variants, path + ".variants");
        for (var i = 0; i < variants.Length; i++)
        {
            var variant = variants[i];
            var variantPath = $"{path}.variants[{i}]";
            ValidateCondition(variant.When, variantPath + ".when", sceneIds);
            ValidateRequiredOneLine(variant.Title, 160, variantPath + ".title");
            ValidateText(variant.Summary, MaxLongText, variantPath + ".summary");
            ValidateText(variant.ImagePrompt, MaxPrompt, variantPath + ".imagePrompt");
        }

        if (scene.Encounter is not null)
            ValidateEncounter(scene.Encounter, path + ".encounter", sceneIds, itemIds, encounterIds, enemyIds);
    }

    private static void ValidateActionKind(string? kind, string path)
    {
        ValidatePlainText(kind, 47, path, required: true);
        if (kind is "talk" or "investigate") return;

        var dot = kind.IndexOf('.');
        if (dot < 0 || kind.LastIndexOf('.') != dot || kind[..dot] is not ("story" or "script"))
            Invalid(path, "must be talk, investigate, story.*, or script.*");
        var suffix = kind[(dot + 1)..];
        if (suffix.Length is < 1 or > 40 || !IsLowerAsciiLetter(suffix[0]) ||
            suffix.Skip(1).Any(c => !IsLowerAsciiLetter(c) && !char.IsAsciiDigit(c) && c != '_'))
            Invalid(path, "has an invalid action name");
    }

    private static void ValidateCheck(ContentCheck check, string path)
    {
        if (check.Fall is { } fall && (fall.Margin is < 1 or > 20 || fall.Feet is < 10 or > 200 || fall.Feet % 10 != 0))
            Invalid(path + ".fall", "margin must be 1 to 20 and feet a multiple of 10 up to 200");
        ValidatePlainText(check.Ability, 20, path + ".ability", required: true);
        if (check.Ability is not ("strength" or "dexterity" or "constitution" or "intelligence" or "wisdom" or "charisma"))
            Invalid(path + ".ability", "must be a supported ability");

        ValidatePlainText(check.Skill, 20, path + ".skill", required: false);
        if (check.Skill.Length != 0 && check.Skill is not ("Acrobatics" or "Animal Handling" or "Arcana" or
            "Athletics" or "Deception" or "History" or "Insight" or "Intimidation" or "Investigation" or
            "Medicine" or "Nature" or "Perception" or "Performance" or "Persuasion" or "Religion" or
            "Sleight of Hand" or "Stealth" or "Survival"))
            Invalid(path + ".skill", "must be empty or a supported skill");
        if (check.Dc is < 1 or > 40) Invalid(path + ".dc", "must be between 1 and 40");
    }

    private static void ValidateOutcome(ContentOutcome? outcome, string path, HashSet<string> sceneIds,
        HashSet<string> itemIds)
    {
        ValidateNotNull(outcome, path);
        ValidateText(outcome.Text, MaxLongText, path + ".text");
        ValidateEffects(outcome.Effects, path + ".effects", itemIds);
    }

    private static void ValidateEffects(ContentEffect[]? effects, string path, HashSet<string> itemIds)
    {
        effects = RequireArray(effects, path);
        if (effects.Length > 64) Invalid(path, "must contain at most 64 entries");
        for (var i = 0; i < effects.Length; i++)
        {
            var effect = effects[i];
            var effectPath = $"{path}[{i}]";
            ValidatePlainText(effect.Op, 20, effectPath + ".op", required: true);
            ValidateNotNull(effect.Key, effectPath + ".key");
            switch (effect.Op)
            {
                case "fact":
                case "removeFact":
                    ValidatePlainText(effect.Key, 128, effectPath + ".key", required: true);
                    if (effect.Amount != 0) Invalid(effectPath + ".amount", "must be 0 for fact effects");
                    break;
                case "item":
                    ValidateId(effect.Key, effectPath + ".key");
                    if (!itemIds.Contains(effect.Key) && !IsKnownItem(effect.Key))
                        Invalid(effectPath + ".key", "must reference a declared narrative or supported item; magic items are awarded by the host");
                    if (effect.Amount is < -10_000 or > 10_000 || effect.Amount == 0)
                        Invalid(effectPath + ".amount", "must be nonzero and between -10000 and 10000");
                    break;
                case "chapter":
                    if (effect.Key.Length != 0) Invalid(effectPath + ".key", "must be empty for chapter effects");
                    if (effect.Amount is < 1 or > 10_000)
                        Invalid(effectPath + ".amount", "must be between 1 and 10000");
                    break;
                default:
                    Invalid(effectPath + ".op", "must be fact, removeFact, item, or chapter");
                    break;
            }
        }
    }

    private static bool IsKnownItem(string id) => id is "gold-piece" or "greatsword" or "quarterstaff" or
        "dagger" or "chain-mail" or "robe" or "spellbook" or "scholars-pack" or "backpack";

    private static void ValidateCondition(ContentCondition? condition, string path, HashSet<string> sceneIds)
    {
        ValidateNotNull(condition, path);
        ValidateConditionTerms(condition.All, path + ".all", sceneIds);
        ValidateConditionTerms(condition.Any, path + ".any", sceneIds);
        ValidateConditionTerms(condition.None, path + ".none", sceneIds);
    }

    private static void ValidateConditionTerms(string[]? terms, string path, HashSet<string> sceneIds)
    {
        terms = RequireArray(terms, path);
        if (terms.Length > 100) Invalid(path, "must contain at most 100 entries");
        for (var i = 0; i < terms.Length; i++)
        {
            var termPath = $"{path}[{i}]";
            ValidatePlainText(terms[i], 128, termPath, required: true);
            if (terms[i].StartsWith("visited:", StringComparison.Ordinal))
            {
                var sceneId = terms[i]["visited:".Length..];
                if (!sceneIds.Contains(sceneId)) Invalid(termPath, "must reference a scene after visited:");
            }
        }
    }

    private static void ValidateQuest(ContentQuest quest, string path, HashSet<string> sceneIds)
    {
        ValidateRequiredOneLine(quest.Title, 160, path + ".title");
        ValidateText(quest.Summary, MaxLongText, path + ".summary");
        ValidateText(quest.Reward, MaxLongText, path + ".reward");
        ValidateCondition(quest.Visible, path + ".visible", sceneIds);
        ValidateCondition(quest.Active, path + ".active", sceneIds);
        ValidateCondition(quest.Complete, path + ".complete", sceneIds);
        var objectives = RequireArray(quest.Objectives, path + ".objectives");
        for (var i = 0; i < objectives.Length; i++)
        {
            var objectivePath = $"{path}.objectives[{i}]";
            ValidateText(objectives[i].Text, MaxLongText, objectivePath + ".text");
            ValidateCondition(objectives[i].Complete, objectivePath + ".complete", sceneIds);
            if (objectives[i].Visible is { } visible)
                ValidateCondition(visible, objectivePath + ".visible", sceneIds);
        }
    }

    private static void ValidateNpc(ContentNpc npc, string path, HashSet<string> sceneIds,
        HashSet<string> factionIds)
    {
        ValidateRequiredOneLine(npc.Name, 120, path + ".name");
        ValidateId(npc.SceneId, path + ".sceneId");
        if (!sceneIds.Contains(npc.SceneId)) Invalid(path + ".sceneId", "must reference a scene");
        ValidateText(npc.Summary, MaxLongText, path + ".summary");
        if (npc.Appearance is not null) ValidateText(npc.Appearance, MaxLongText, path + ".appearance");
        if (npc.Introduction is not null) ValidateText(npc.Introduction, MaxLongText, path + ".introduction");
        if (npc.ShortNames is { } shorts && (shorts.Length > 4 || shorts.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 40))) Invalid(path + ".shortNames", "must hold at most 4 names of up to 40 characters");
        if ((npc.Alias is null) != (npc.Named is null)) Invalid(path + ".named", "alias and named go together");
        if (npc.Alias is not null) ValidateRequiredOneLine(npc.Alias, 120, path + ".alias");
        if (npc.Named is not null) ValidateCondition(npc.Named, path + ".named", sceneIds);
        ValidateNotNull(npc.FactionId, path + ".factionId");
        if (npc.FactionId.Length != 0)
        {
            ValidateId(npc.FactionId, path + ".factionId");
            if (!factionIds.Contains(npc.FactionId)) Invalid(path + ".factionId", "must reference a faction");
        }
        ValidateCondition(npc.Visible, path + ".visible", sceneIds);
        ValidateCondition(npc.Met, path + ".met", sceneIds);
        var locations = RequireArray(npc.Locations, path + ".locations");
        for (var i = 0; i < locations.Length; i++)
        {
            var locationPath = $"{path}.locations[{i}]";
            ValidateCondition(locations[i].When, locationPath + ".when", sceneIds);
            ValidateId(locations[i].SceneId, locationPath + ".sceneId");
            if (!sceneIds.Contains(locations[i].SceneId)) Invalid(locationPath + ".sceneId", "must reference a scene");
        }
    }

    private static void ValidateFaction(ContentFaction faction, string path, HashSet<string> sceneIds)
    {
        ValidateRequiredOneLine(faction.Name, 120, path + ".name");
        ValidateCondition(faction.Visible, path + ".visible", sceneIds);
        var adjustments = RequireArray(faction.Adjustments, path + ".adjustments");
        for (var i = 0; i < adjustments.Length; i++)
        {
            var adjustmentPath = $"{path}.adjustments[{i}]";
            ValidateCondition(adjustments[i].When, adjustmentPath + ".when", sceneIds);
            if (adjustments[i].Amount is < -10_000 or > 10_000)
                Invalid(adjustmentPath + ".amount", "must be between -10000 and 10000");
        }
    }

    private static void ValidateEncounter(ContentEncounter encounter, string path, HashSet<string> sceneIds,
        HashSet<string> itemIds, HashSet<string> encounterIds, HashSet<string> enemyIds)
    {
        ValidateId(encounter.Id, path + ".id");
        if (!encounterIds.Add(encounter.Id)) Invalid(path + ".id", "must be globally unique");
        ValidateRequiredOneLine(encounter.Title, 160, path + ".title");
        ValidateRequiredOneLine(encounter.StartLabel, 160, path + ".startLabel");
        ValidateCondition(encounter.When, path + ".when", sceneIds);
        if (encounter.Mode != StandardCombatEngine.Mode) Invalid(path + ".mode", "must be standard-2024");
        if (encounter.Nonlethal) Invalid(path + ".nonlethal", "must be false");

        var enemies = RequireArray(encounter.Enemies, path + ".enemies");
        if (enemies.Length is < 1 or > 16) Invalid(path + ".enemies", "must contain 1 to 16 entries");
        var positions = new HashSet<(int X, int Y)>();
        for (var i = 0; i < enemies.Length; i++)
        {
            var enemy = enemies[i];
            var enemyPath = $"{path}.enemies[{i}]";
            ValidateId(enemy.Id, enemyPath + ".id");
            if (enemy.Id == "player" || Guid.TryParse(enemy.Id, out _))
                Invalid(enemyPath + ".id", "must be a non-player content id");
            if (!enemyIds.Add(enemy.Id)) Invalid(enemyPath + ".id", "must be globally unique");
            ValidateRequiredOneLine(enemy.Name, 120, enemyPath + ".name");
            if (enemy.Kind is not null) ValidateRequiredOneLine(enemy.Kind, 120, enemyPath + ".kind");
            if (enemy.NameStyle is not null && !NpcNames.StyleExists(enemy.NameStyle)) Invalid(enemyPath + ".nameStyle", "must be common, guttural, lyrical, monosyllabic, sinister or whimsical");
            if (enemy.Appearance is not null) ValidateText(enemy.Appearance, MaxLongText, enemyPath + ".appearance");
            if (enemy.Yield is { } yield)
            {
                if (yield.HitPoints is < 0 or > 10_000) Invalid(enemyPath + ".yield.hitPoints", "must be between 0 and 10000");
                ValidateEffects(yield.Effects, enemyPath + ".yield.effects", itemIds);
            }
            if (enemy.Flee is { } flee)
            {
                if (flee.To is not null && !sceneIds.Contains(flee.To)) Invalid(enemyPath + ".flee.to", "must reference a scene");
                if (flee.Left is < 0 or > 16) Invalid(enemyPath + ".flee.left", "must be between 0 and 16");
                if (flee.Fallen is { } fallen && (fallen.Length is < 1 or > 16 || fallen.Contains(enemy.Id) || fallen.Any(id => enemies.All(e => e?.Id != id))))
                    Invalid(enemyPath + ".flee.fallen", "must name other enemies of this encounter");
                ValidateEffects(flee.Effects ?? [], enemyPath + ".flee.effects", itemIds);
            }
            if (enemy.Tether is { } tether)
            {
                ValidateId(tether.Anchor, enemyPath + ".tether.anchor"); ValidateRequiredOneLine(tether.By, 20, enemyPath + ".tether.by");
                if (tether.Feet is < 0 or > 60 || tether.Feet % 5 != 0) Invalid(enemyPath + ".tether.feet", "must be a multiple of 5 between 0 and 60");
                if (tether.Dcs is not { Length: <= 5 } dcs || dcs.Any(dc => dc is < 1 or > 30)) Invalid(enemyPath + ".tether.dcs", "must hold at most 5 DCs between 1 and 30");
                if (enemies.Any(e => e?.Tether is { } other && other.Anchor == tether.Anchor && (other.By != tether.By || other.Dcs is null || !other.Dcs.SequenceEqual(tether.Dcs))))
                    Invalid(enemyPath + ".tether", "those of one anchor share its by and dcs");
            }
            if (enemy.Tactic is not null && (enemy.Tactic is not ("engage" or "withdraw") && !(enemy.Tactic == "ranged" && StandardMonsters.CanShoot(enemy))))
                Invalid(enemyPath + ".tactic", "standard-2024 supports engage/withdraw; ranged requires a ranged attack");
            if ((enemy.RulesId is not null || enemy.Stats is not null) && !StandardMonsters.Matches(enemy))
                Invalid(enemyPath + ".rulesId", "requires the rules package's stat block with matching base statistics and no savingThrows override");
            if (enemy.SavingThrows is { } saves && (saves.Count != 6 ||
                !new[] { "strength", "dexterity", "constitution", "intelligence", "wisdom", "charisma" }.All(saves.ContainsKey) || saves.Values.Any(n => n is < -5 or > 20)))
                Invalid(enemyPath + ".savingThrows", "requires all six explicit ability saving throw modifiers in standard mode");
            // Foes laid on a map or on open ground stand as far off as the story has them; a fight with cells of its own has 7×5 of them.
            if (encounter.Cells.Length > 0) ValidateGridPosition(enemy.X, enemy.Y, enemyPath);
            else ValidateGridPosition(enemy.X, enemy.Y, enemyPath, BoardCombat.OpenWidth - 1, BoardCombat.OpenHeight - 1);
            if (enemy.X == 1 && enemy.Y is >= 1 and <= 4)
                Invalid(enemyPath, "must not use a party spawn position");
            if (!positions.Add((enemy.X, enemy.Y))) Invalid(enemyPath, "position must be unique");
            if (enemy.HitPoints is < 1 or > 500) Invalid(enemyPath + ".hitPoints", "must be between 1 and 500");
            if (enemy.ArmorClass is < 1 or > 30) Invalid(enemyPath + ".armorClass", "must be between 1 and 30");
            if (enemy.Speed is < 5 or > 60 || enemy.Speed % 5 != 0)
                Invalid(enemyPath + ".speed", "must be a multiple of 5 between 5 and 60");
            if (enemy.InitiativeModifier is < -5 or > 20)
                Invalid(enemyPath + ".initiativeModifier", "must be between -5 and 20");
            if (enemy.AttackBonus is < -5 or > 20)
                Invalid(enemyPath + ".attackBonus", "must be between -5 and 20");
            if (enemy.DamageDice is < 1 or > 4) Invalid(enemyPath + ".damageDice", "must be between 1 and 4");
            if (enemy.DamageDie is not (4 or 6 or 8 or 10 or 12))
                Invalid(enemyPath + ".damageDie", "must be 4, 6, 8, 10, or 12");
            if (enemy.DamageBonus is < 0 or > 20) Invalid(enemyPath + ".damageBonus", "must be between 0 and 20");
        }

        var cells = RequireArray(encounter.Cells, path + ".cells");
        if (cells.Length > 35) Invalid(path + ".cells", "must contain at most 35 entries");
        var cellPositions = new HashSet<(int X, int Y)>();
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var cellPath = $"{path}.cells[{i}]";
            ValidateGridPosition(cell.X, cell.Y, cellPath);
            if (!cellPositions.Add((cell.X, cell.Y))) Invalid(cellPath, "coordinates must be unique");
            ValidateNotNull(cell.Terrain, cellPath + ".terrain");
            if (!MapTerrain.Kinds.Contains(cell.Terrain))
                Invalid(cellPath + ".terrain", "unsupported terrain for this combat mode");
            if (MapTerrain.Solid(cell.Terrain))
            {
                if (positions.Contains((cell.X, cell.Y))) Invalid(cellPath, "blocked cell must not contain an enemy spawn");
                if (cell.X == 1 && cell.Y is >= 1 and <= 4)
                    Invalid(cellPath, "blocked cell must not contain a party spawn");
            }
        }

        ValidateEffects(encounter.OnStart, path + ".onStart", itemIds);
        ValidateOutcome(encounter.Victory, path + ".victory", sceneIds, itemIds);
    }

    private static void ValidateGridPosition(int x, int y, string path, int right = 6, int bottom = 4)
    {
        if (x < 0 || x > right) Invalid(path + ".x", "must be between 0 and " + right);
        if (y < 0 || y > bottom) Invalid(path + ".y", "must be between 0 and " + bottom);
    }

    private static T[] RequireArray<T>(T[]? array, string path) where T : class
    {
        ValidateNotNull(array, path);
        for (var i = 0; i < array.Length; i++)
            if (array[i] is null) Invalid($"{path}[{i}]", "is required");
        return array;
    }

    private static void ValidateId([NotNull] string? value, string path)
    {
        ValidateNotNull(value, path);
        if (value.Length is < 1 or > 64 || !IsAsciiLetterOrDigit(value[0]) ||
            value.Skip(1).Any(c => !IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
            Invalid(path, "must match ^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}$");
    }

    private static bool IsAsciiLetterOrDigit(char value) =>
        IsLowerAsciiLetter(value) || value is >= 'A' and <= 'Z' || char.IsAsciiDigit(value);

    private static bool IsLowerAsciiLetter(char value) => value is >= 'a' and <= 'z';

    private static void ValidateRequiredOneLine(string? value, int maxLength, string path) =>
        ValidatePlainText(value, maxLength, path, required: true);

    private static void ValidateOneLine(string? value, int maxLength, string path) =>
        ValidatePlainText(value, maxLength, path, required: false);

    private static void ValidatePlainText([NotNull] string? value, int maxLength, string path, bool required)
    {
        ValidateNotNull(value, path);
        if (required && value.Length == 0) Invalid(path, "must not be empty");
        if (value.Length > maxLength) Invalid(path, $"must be at most {maxLength} characters");
        if (value.Any(char.IsControl)) Invalid(path, "must not contain control characters");
    }

    private static void ValidateText([NotNull] string? value, int maxLength, string path)
    {
        ValidateNotNull(value, path);
        if (value.Length > maxLength) Invalid(path, $"must be at most {maxLength} characters");
    }

    private static void ValidateNotNull<T>([NotNull] T? value, string path) where T : class
    {
        if (value is null) Invalid(path, "is required");
    }

    private static readonly string[] CreatureTypes = ["aberration", "beast", "celestial", "construct", "dragon", "elemental", "fey", "fiend",
        "giant", "humanoid", "monstrosity", "ooze", "plant", "undead"];
    private static void ValidateMagic(MagicItemData m, string path)
    {
        ValidateText(m.Text, 4000, path + ".text");
        if (m.Base is null || m.Base != "" && (MagicItems.IsInstance(m.Base) || PlayCatalog.Equipment(m.Base) is not { } data ||
            data.WeaponCategory == "" && data.Kind is not ("LA" or "MA" or "HA" or "S")))
            Invalid(path + ".base", "must be empty or a catalog weapon, armor or shield");
        if (m.Slot is null || m.Slot != "" && (!WearableEquipment.FixedSlots.Contains(m.Slot) && !WearableEquipment.AccessorySlots.Contains(m.Slot) ||
            m.Slot == "clothing" || m.Base != ""))
            Invalid(path + ".slot", "must be empty or a wearable slot, and not combined with base");
        if (m.WeaponBonus is < 0 or > 3 || m.WeaponBonus > 0 && PlayCatalog.Equipment(m.Base)?.WeaponCategory is not { Length: > 0 })
            Invalid(path + ".weaponBonus", "must be 0 to 3, and only on a weapon");
        if (m.ArmorBonus is < 0 or > 3) Invalid(path + ".armorBonus", "must be 0 to 3");
        if (m.SaveBonus is < 0 or > 3) Invalid(path + ".saveBonus", "must be 0 to 3");
        if (m.WalkSpeed is < 0 or > 120 || m.WalkSpeed % 5 != 0) Invalid(path + ".walkSpeed", "must be 0 to 120 feet in steps of 5");
        if (m.Charges is { } ch && (ch.Maximum is < 1 or > 50 || ch.Recharge is not ("dawn" or "dusk") || ch.Dice is < 0 or > 10 ||
            ch.Die is not (0 or 4 or 6 or 8 or 10 or 12 or 20) || (ch.Dice == 0) != (ch.Die == 0) || ch.Bonus is < 0 or > 50))
            Invalid(path + ".charges", "must have 1 to 50 charges, dawn or dusk recharge and a dice amount");
        var spells = m.Spells ?? [];
        if (spells.Length > 6 || spells.Length > 0 && m.Charges is null) Invalid(path + ".spells", "must contain at most 6 entries and need charges");
        for (int i = 0; i < spells.Length; i++)
        {
            var s = spells[i]; string at = $"{path}.spells[{i}]";
            if (s is null || AdvancementCatalog.Get().Spells.SingleOrDefault(x => x.Id == s.SpellId) is not { } spell)
            { Invalid(at + ".spellId", "must reference a catalog spell"); return; }
            int top = s.MaxCharges == 0 ? s.Charges : s.MaxCharges;
            if (s.Charges < 1 || top < s.Charges || top > m.Charges!.Maximum || spell.Level == 0 && top != s.Charges || spell.Level + top - s.Charges > 9)
                Invalid(at + ".charges", "must cost 1 or more charges, within the item's maximum");
            if (s.SaveDc is not (0 or (>= 8 and <= 30)) || s.AttackBonus is < 0 or > 20) Invalid(at, "must have a save DC of 8 to 30 and an attack bonus of 0 to 20, or 0 for the wielder's");
        }
        var damage = m.Damage ?? [];
        if (damage.Length > 3 || damage.Length > 0 && PlayCatalog.Equipment(m.Base)?.WeaponCategory is not { Length: > 0 }) Invalid(path + ".damage", "must be at most 3 entries on a weapon");
        foreach (var d in damage)
            if (d is null || d.Dice is < 1 or > 6 || d.Die is not (4 or 6 or 8 or 10 or 12) || !Rules.DamageTypes.Contains(d.Type) ||
                d.Against is null || d.Against.Any(a => !CreatureTypes.Contains(a)))
                Invalid(path + ".damage", "must be dice of a damage type against creature types");
        if (m.MaximumAgainst is { } max && (max.Length is < 1 or > 4 || max.Any(a => !CreatureTypes.Contains(a)) || PlayCatalog.Equipment(m.Base)?.WeaponCategory is not { Length: > 0 }))
            Invalid(path + ".maximumAgainst", "must name creature types on a weapon");
        if (m.Scroll is null || m.Scroll != "" && AdvancementCatalog.Get().Spells.All(s => s.Id != m.Scroll)) Invalid(path + ".scroll", "must be empty or a catalog spell");
        if (m.Potion is { } p && (p.Dice is < 0 or > 10 || p.Die is not (0 or 4 or 6 or 8 or 10 or 12) || (p.Dice == 0) != (p.Die == 0) || p.Bonus is < 0 or > 50 ||
            p.Condition is null || p.Condition != "" && !PlayCatalog.Conditions.Contains(p.Condition) || p.Minutes is < 0 or > 1440 ||
            p.Condition != "" && p.Minutes == 0 || p.EndsOnAttack && p.Condition == "" || p.Cures is { } cures && (cures.Length > 6 || cures.Any(x => !PlayCatalog.Conditions.Contains(x)))))
            Invalid(path + ".potion", "must heal by dice, add a timed condition, cure conditions or clear exhaustion");
        if (m.Consumable && (m.Potion is not null && m.Scroll != "" || m.Base != "" || m.Slot != "" || m.Attunement || m.Charges is not null ||
            m.WeaponBonus + m.ArmorBonus + m.SaveBonus + m.WalkSpeed > 0 || m.Damage is { Length: > 0 } || m.MaximumAgainst is not null))
            Invalid(path, "a potion or scroll is only that");
    }
    [DoesNotReturn]
    private static void Invalid(string path, string message) =>
        throw new GameException("invalid_content", $"{path}: {message}", 400);
}
