using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    // Uses the same public projection and short authorization gate as context_read. No
    // provider call, command, receipt or campaign write is performed by preparing a frame.
    // Local image rendering happens only after the authorized immutable capture leaves the gate.
    public async Task<HarnessExecutionFrame> ReadHarnessExecution(string id, string token, string actor,
        string intentId, string input, int version, CancellationToken ct, bool? hasImportedSkills = null,
        string? executionRunId = null, string? combatSessionId = null, CombatRunAuthority? authority = null, bool opening = false, string? rulesCatalogVersion = null, bool everyChoice = false, string[]? playerAnswers = null)
    {
        var captured = await AccessHarness(id, token, false, c =>
        {
            HarnessContext(c, actor, version);
            RequireCombatOwner(c, executionRunId, combatSessionId);
            bool combatAgent = combatSessionId is not null;
            var session = combatAgent ? CombatAgentSessions.Require(c, combatSessionId!) : null;
            var people = combatAgent ? StoryEngine.Snapshot(c).Npcs.Where(n => n.SceneId == c.SceneId).ToArray() : [];
            var completedSessions = !combatAgent
                ? (c.CombatAgentSessions ?? []).Where(s => s.ReturnConsumed && s.Members.Contains(actor)).Select(s => s.Id).ToArray() : [];
            var agent = new HarnessAgentContext(combatAgent ? "combat" : "exploration", session?.Id,
                session?.EncounterId ?? CombatAgentSessions.DelegatableEncounter(c, includeActive: true)?.Id, session?.ParentActorId == actor ? session.Handoff : null,
                combatAgent ? people.Take(6).Select(n => new CombatAgentPerson(n.Id, n.Name, IntentContexts.Bounded(n.Summary, 240)) { KnownAs = n.KnownAs }).ToArray() : null,
                people.Length, session?.Handoff.SourceAfter, combatAgent ? null : completedSessions.TakeLast(4).ToArray(), completedSessions.Length);
            var said = session?.Inputs.SingleOrDefault(i => i.RunId == executionRunId && i.ActorId == actor);
            var source = said?.Command;
            bool tells = said is not null && Tells(c, session!, said);
            if (combatAgent)
                agent = agent with
                {
                    Narration = tells ? CombatNarration(c, source is not null) : null,
                    Done = tells ? null : DoneThisTurn(c),
                    Command = source is not null ? new(source, HarnessCombatCommands.Instruction) : null
                };
            agent = agent with { CombatPromptReady = combatAgent || HarnessCombatPrompts.Resolve(workspaces.Get(c).Active.Preset) is not null };
            if (!combatAgent && authority?.ReturnId is { } returnId &&
                (c.CombatAgentSessions ?? []).SingleOrDefault(s => s.Id == authority.SessionId && s.ParentRunId == executionRunId &&
                    s.ParentIntentId == intentId && s.ReturnConsumed && s.Return?.Id == returnId) is { } returned)
                agent = agent with { AfterCombat = new(returned.Id, returnId, returned.Return!.Version, HarnessAgentContexts.AftermathInstruction) };
            var context = BuildHarnessContext(c, input, intentId, combatAgent, everyChoice, playerAnswers, tells);
            // The fight's host comes in with what led here: the last of the story, up to the passage the table has just read
            // (told by the input that is still open while its fight goes on), and who stands on the other side.
            if (combatAgent && (!CombatEngine.InCombat(c) || c.Combat!.Round <= 1))
                agent = agent with
                {
                    Before = CaptureHistorySources(c, intentId, null).Where(f => f.Audience == "public" && f.Kind is "player_input" or "narration" && f.Version <= c.Version)
                        .OrderBy(f => f.Version).ThenBy(f => f.Kind == "narration").Select(f => (f.ActorName, f.Kind, f.Text))
                        .Concat(LedIn(c, session)).Distinct().TakeLast(6).Select(f => new HarnessBefore(f.ActorName, f.Kind, IntentContexts.Bounded(f.Text, 900))).ToArray(),
                    Foes = CombatEngine.InCombat(c) ? null : HarnessFoe.Capture(c, CombatAgentSessions.DelegatableEncounter(c))
                };
            var combat = session is not null && HarnessCombatContext.Current(c, session, agent.Narration?.Through) is { } battlefield
                ? HarnessJson.Element(battlefield) : (System.Text.Json.JsonElement?)null;
            var self = HarnessCharacterContext.Capture(c);
            var map = ReadSceneMapStatus(c, context.KnownScenes.Any(scene => scene.Id == c.SceneId) ? c.SceneId : "");
            var working = !combatAgent ? HarnessSceneContexts.Build(c, context) : null;
            bool detailed = combatAgent || CombatEngine.Restricted(c) ||
                (c.PendingIntents.FirstOrDefault(i => i.Id == intentId)?.HarnessSteps ?? []).Any(s => s.Result.Kind != "narrative");
            var presentation = !combatAgent ? ScenePresentation(c, context, includeArrival: true) : null;
            var board = context.KnownScenes.Any(scene => scene.Id == c.SceneId)
                ? CaptureHarnessBoard(c) : (Context: HarnessBoardContext.Unavailable(c.Version, working?.SceneId ?? ""), Png: Array.Empty<byte>());
            if (board.Context.Maps is null)
                board = (board.Context with { Maps = [] }, board.Png);
            // Only what the current state calls for; the standing rules are in the rule book.
            if (working is not null)
                working = working with { Guidance = Situation(c, board.Context, intentId) };
            var history = CaptureHistory(c, intentId, combatSessionId);
            var frame = HarnessExecutionProtocol.Capture(c.Version, context, combat, self, map, working, detailed,
                presentation, hasImportedSkills ?? c.Harness?.Skills.Length > 0,
                !combatAgent ? HarnessSupplyContext.Read(c) : null, board.Context, agent, hasChapters: c.Adventure?.Chapters is not null) with
            {
                HistoryCapture = history,
                History = HarnessHistoryContexts.Build(c.Version, actor, history, input, working?.People ?? []),
                SharedStories = HarnessStoryContext.Capture(c),
                NarrativeContract = HarnessStoryContext.NarrativeContract,
                KnownInformation = HarnessKnownInformations.Capture(c, input, store.ReadPrivateStoryEvents(c)),
                DmChecklist = HarnessDmChecklist.Capture(c, intentId, input, combatAgent)
            };
            if (opening) frame = frame with { Opening = HarnessOpenings.Capture(c), AvailableTools = ["opening_commit"] };
            else frame = frame with { Party = HarnessPartyMember.Capture(c), Fallen = HarnessFallen.Capture(c), Brief = combatAgent ? null : c.Adventure?.Opening?.Brief };
            frame = frame with { Book = HarnessAdventureBook.Capture(c, placeOnly: combatAgent),
                Pressed = c.Pressure is { } pressed && pressed.SceneId == c.SceneId && !CombatEngine.InCombat(c),
                PlaceName = c.PlaceNames is not null && Revealed.PublicPlace(c, c.SceneId) is var known && known != Adventure.PlaceName(c, c.SceneId) ? known : null,
                Fight = ActionUnderstanding.Candidates(c, true, intentId).Any(x => x.Action?.Kind == "combat.start" && context.Intent.Candidates.Any(o => o.Id == x.Id))
                    ? ContentRuntime.AvailableEncounter(c) is { Hidden: true } ? "ambush" : "open" : null,
                Walkers = opening ? null : Walkers(c),
                Standing = opening ? null : Standing(c),
                Names = combatAgent ? null : HarnessNames.Capture(c, opening),
                Stores = combatAgent || opening ? null : HarnessStore.Capture(c),
                Deeds = combatAgent || opening ? null : WorldMemories.Deeds(c),
                NamelessWays = combatAgent || opening || c.PlaceNames is null ? null : ActionUnderstanding.Candidates(c, true, intentId)
                    .Where(x => x.Action is { Kind: "travel" } way && Revealed.Nameless(c, way.Target) && context.Intent.Candidates.Any(o => o.Id == x.Id)).Select(x => x.Id).ToArray() is { Length: > 0 } nameless ? nameless : null,
                // After a fight what stands is how it ended, not the die that led into it.
                Next = !combatAgent && agent.AfterCombat is null && c.PendingIntents.FirstOrDefault(i => i.Id == intentId)?.HarnessSteps?.LastOrDefault()?.Result.Check is not null
                    && c.Events.LastOrDefault(e => e.Narrative.Length > 0 && e.Resolution?.IntentId == intentId) is { } before ? HarnessRuleBook.Rolled(before.Narrative, Since(c, before)) : null };
            if (!combatAgent && !opening)
            {
                frame = HarnessReadPreloads.Capture(frame, EncounterRead(c),
                    HarnessRules.Scope(localRules, rulesCatalogVersion, c.Ruleset));
            }
            return Task.FromResult((Frame: frame, board.Png));
        }, ct, authority);
        ct.ThrowIfCancellationRequested();
        return captured.Frame.Board is { } board ? captured.Frame with { Board = RenderHarnessBoard(board, captured.Png) } : captured.Frame;
    }

    // What the others at the table have said and been answered since this passage, in their order: a line each.
    private static string[] Since(Campaign c, GameEvent told) => c.Events
        .Where(e => e.Sequence > told.Sequence && e.Narrative.Length > 0 && e.Origin?.Input is { Length: > 0 } && e.Resolution?.IntentId != told.Resolution?.IntentId && ActionUnderstanding.VisibleTo(c, e))
        .DistinctBy(e => e.Resolution?.IntentId is { Length: > 0 } intent ? intent : e.Id).TakeLast(12)
        .Select(e => PartyEngine.CharacterFor(c, e.ActorId).Name + "「" + IntentContexts.Bounded(e.Origin!.Input, 90) + "」").ToArray();

    // The encounter's next steps for its actual state, then the rules this round needs.
    private string Situation(Campaign c, HarnessBoardContext board, string intentId)
    {
        string encounter;
        if (HarnessCombatPrompts.Resolve(workspaces.Get(c).Active.Preset) is null)
            encounter = "当前没有战斗主持提示词，不能委派战斗：有人动手时如实说明暂时无法结算，其他探索照常。";
        else if (CombatEngine.InCombat(c) && CombatAgentSessions.DelegatableEncounter(c, includeActive: true) is { } existing)
            encounter = "已经在打，但还没有战斗主持：combat_delegate encounterId=" + existing.Id + " 接管同一场战斗，不重建、不重掷先攻。";
        else if (RuntimeEncounters.Current(c) is { Layout: null } unbound)
            encounter = "已保存遭遇 " + unbound.Definition.Id + "，布局未绑定。侦察沿用已存的隐匿和发现。有人动手 → 当前图是战术图（不是就 map_request purpose=tactical 再 map_select）→ 队员在图上 → encounter_prepare encounterId=" +
                unbound.Definition.Id + " 绑定布局 → combat_delegate。没开打就化解了 → encounter_settle。";
        else if (CombatAgentSessions.DelegatableEncounter(c) is { } available)
            encounter = ContentRuntime.WrittenHere(c).Any(e => e.Id == available.Id)
                ? "剧本遭遇 " + available.Id + "。有人动手，或队伍做了剧本写着会引他们动手的事 → actions_propose 它的开战候选；引擎布图、摆放、算谁被突袭（不先掷察觉）并交给战斗主持。没开打就化解了 → encounter_settle。" +
                    (available.Hidden ? "他们还藏着，候选只给你看：被人察觉之前，公开叙事、提问和给没察觉的人的私信都不提这里有人。" : "")
                : "可委派的遭遇 " + available.Id + "。有人动手 → combat_delegate encounterId=" + available.Id + "。没开打就化解了 → encounter_settle。";
        else if (ContentRuntime.WrittenHere(c).FirstOrDefault(e => !ContentRuntime.Open(c, e)) is { } closed)
            encounter = "剧本遭遇 " + closed.Id + " 已经了结。那些人还活着、还在这里，又有人动手 → story_advance retry=[" + closed.Id + "]，再用它的开战候选；不另造一份。已经死了或走了的不再出现。";
        else encounter = "当前没有遭遇。场景依据表明有敌人（尤其是藏起来的）时，用 encounter_prepare 建立。";
        return string.Join(" ", new[]
        {
            encounter,
            HarnessPartyMember.Capture(c).Length > 0 ? HarnessRuleBook.PartyRule : "",
            FittedHere(c) ? HarnessRuleBook.StrengthRule : "",
            Elsewhere(c),
            RanOff(c),
            HarnessFallen.Capture(c) is not null ? HarnessRuleBook.FallenRule : "",
            Beaten(c) ? HarnessRuleBook.BeatenRule : "",
            RuleNames.Text(PartyGear.Told(c)),
            PartyEngine.Characters(c).Any(p => !GameLifecycle.Dead(c, p.Id) && PartyConditions.Bound(p.Character)) ? HarnessRuleBook.BoundRule : "",
            board.State is null ? HarnessRuleBook.NoMapRule : "",
            c.PlaceNames is not null && Revealed.PublicPlace(c, c.SceneId) == Revealed.Unfamiliar ? HarnessRuleBook.NamelessRule : "",
            AdventureOpenings.Newcomers(c) is { Length: > 0 } newcomers ? HarnessRuleBook.Newcomers(string.Join("、", newcomers)) : "",
            LeftBehind(c, intentId),
            ScenePressure.Due(c) is { } rounds ? HarnessRuleBook.PressureRule(rounds) : "",
            HarnessRuleBook.VoiceRule
        }.Where(part => part.Length > 0));
    }

    // What the input that led into the fight has already told the table.
    private static IEnumerable<(string ActorName, string Kind, string Text)> LedIn(Campaign c, CombatAgentSession? session) =>
        session is null || c.PendingIntents.All(i => i.Id != session.ParentIntentId || i.PrivateRoot) ? []
        : c.Events.Where(e => e.Resolution is { CombatLog: null } r && r.IntentId == session.ParentIntentId && e.Narrative.Length > 0 && !e.HostOnly && e.ReviewActorId.Length == 0)
            .OrderBy(e => e.Sequence).Select(e => (PartyEngine.CharacterFor(c, e.ActorId).Name, "narration", e.Narrative));
    // Leaving a place or sleeping on it is when a table looks over what is still open: matters of other places, oldest first.
    private const int OpenMattersShown = 4;
    private static string LeftBehind(Campaign c, string intentId)
    {
        if (c.PendingIntents.FirstOrDefault(i => i.Id == intentId)?.HarnessSteps?.Any(s => s.Result.Kind == "travel" || s.Result.Kind.StartsWith("party.rest", StringComparison.Ordinal)) != true) return "";
        var open = WorldMemories.Read(c, kind: "clue", limit: WorldMemories.SnapshotLimit).Entries.Where(e => e.Status == "active" && e.SceneId != c.SceneId)
            .OrderBy(e => e.UpdatedSequence).Take(OpenMattersShown).ToArray();
        return open.Length == 0 ? "" : "别处还标着进行中的线索：" + string.Join("；", open.Select(e => e.Name + "（" + e.Id + "）：" + e.Summary.TrimEnd('。'))) + "。逐条看：这段叙事的 world_record 里，只是当时的情形（谁被惊动、谁守在哪、正要动手）而队伍已经离开那里的，就是过去了，把 id 写进 settled；还等着人去做的才留着。";
    }

    // Lost, and nobody left awake: what becomes of them is the victors' to say, and theirs the host's.
    private static bool Beaten(Campaign c) => c.Combat is { Status: "defeated" } && c.CombatAgentSessions?.LastOrDefault()?.SceneId == c.SceneId &&
        PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).ToArray() is { Length: > 0 } living && living.All(p => p.Character.HitPoints <= 0);

    // The table meets these foes stronger or weaker than the book has them.
    private static bool FittedHere(Campaign c) => ContentRuntime.AvailableEncounter(c) is { } fitted && ContentRuntime.Written(c, fitted.Id) is { } written &&
        !fitted.Enemies.Select(e => e.HitPoints).SequenceEqual(written.Enemies.Select(e => e.HitPoints));
    // Who ran from a fight and may turn up around here: alive, with what wounds, and where they went.
    private static string RanOff(Campaign c) => EscapedFoes.Near(c) is { Length: > 0 } away ? "打输时逃掉、还活着的人：" + string.Join("；", away.Select(e =>
        e.Name + (e.Kind.Length > 0 && e.Kind != e.Name ? "（" + e.Kind + "）" : "") + "剩 " + e.HitPoints + "/" + e.MaxHitPoints + " 点生命，从" + Place(c, e.From) + (e.To.Length > 0 && e.To != e.From ? "逃往" + Place(c, e.To) : "逃走，去向不明"))) +
        "。他们记得队伍，会照剧本和自己的性子躲、报信或带人回来；不当他们死了，也不当他们还站在原处。" : "";
    private static string Place(Campaign c, string scene) => scene == c.SceneId ? "这里" : Adventure.PlaceName(c, scene) + "（" + scene + "）";
    // The book still says who lives here; those who marched off, and those who came, it does not know.
    private static string Elsewhere(Campaign c) => string.Concat((c.EncounterMoves ?? []).Select(move =>
        ContentRuntime.Written(c, move.EncounterId) is not { } encounter || !ContentRuntime.Open(c, encounter) ? "" :
        ContentRuntime.Scene(c)?.Encounter?.Id == encounter.Id ? "正文写的" + encounter.Title + "一伙已经离开这里，去了" + Adventure.PlaceName(c, move.SceneId) + "。"
        : move.SceneId == c.SceneId ? encounter.Title + "一伙（" + string.Join("、", encounter.Enemies.Select(e => NpcNames.InstanceName(c, encounter, e))) + "）跟到了这里，也在场；他们的遭遇 id 是 " + encounter.Id + "。" : ""));

    private static HarnessScenePresentation ScenePresentation(Campaign c, AdventureContext context, bool includeArrival)
    {
        var scene = ContentRuntime.Ready(c) && c.VisitedScenes.Contains(c.SceneId) && context.KnownScenes.Any(s => s.Id == c.SceneId)
            ? Adventure.Current(c) : null;
        return new(scene?.Id ?? "", scene?.Title ?? "", scene?.Summary ?? "", includeArrival ? scene?.Arrival ?? "" : "",
            "safeRest: the script names this a safe place to rest; resting elsewhere is allowed but risky. Current visited scene only; summary and public evidence are current context. Arrival is supplied only for a new entry, settled observation/travel or explicit scene read. Omitted entry prose is not absence of scenery. context_read scope=scene reads it when needed. Current state and later established events take precedence; history is evidence, not a style sample.", SafeRest: scene is not null && ContentRuntime.SafeRest(c),
            Clock: WorldClock.Text(c), Weather: scene is not null && WorldClock.Weather(c) is { } w ? WorldClock.Weathers[w] : null);
    }

    private static AdventureContext BuildHarnessContext(Campaign c, string input, string intentId, bool combatAgent = false, bool everyChoice = true, string[]? playerAnswers = null, bool tells = false)
    {
        // What the player answered the host is as much what they want as the words they began with.
        string words = string.Join("\n", (playerAnswers ?? []).Prepend(input));
        var candidates = IntentContexts.SelectCandidates(ActionUnderstanding.Candidates(c, true, intentId,
            true, true, true, includeRecording: false,
            includeWeaponSelection: true, includeLoadout: true, includeWearables: true)
            .Where(candidate => HarnessAgentContexts.Candidate(candidate, combatAgent)).ToArray(), words, everyChoice);
        if (tells && (HasCombatNarrationWork(c) ||
            CombatAgentSessions.Current(c)?.Inputs.Any(i => i.IntentId == intentId && i.Command is not null) == true)) candidates = [];
        var intent = IntentContexts.Build(c, input, (playerAnswers ?? []).TakeLast(ActionUnderstanding.MaximumClarifications).Select(a => new IntentClarification("", a)).ToArray(), candidates, combatAgent);
        if (combatAgent) return new(intent, [], [new(c.SceneId, IntentContexts.Bounded(Adventure.Current(c).Title, 100))], true);
        return AdventureDirecting.Build(c, intent);
    }
}
