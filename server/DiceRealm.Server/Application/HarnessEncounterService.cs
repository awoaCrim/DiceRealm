using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record HarnessEncounterEnemy(string RulesId, string Name, string Tactic, double X, double Y,
    string HidingCover = "", string HidingReason = "");
public sealed record HarnessEncounterPrepare(string MapId, string SourceId, string Quote,
    string LayoutReason, HarnessEncounterEnemy[] Enemies, BattleCell[] Terrain,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? EncounterId = null);
public sealed record HarnessEncounterEngage(string EncounterId, string Reason, string[] SurprisedActors);

public sealed partial class GameService
{
    private static bool HasSceneEvidence(Campaign c, AdventureContext context, string sourceId, string quote)
    {
        var working = HarnessSceneContexts.Build(c, context);
        var scene = Adventure.Current(c);
        return HarnessAdventureBook.Says(c.Adventure, sourceId, quote) || sourceId == c.SceneId && (Quotations.Said(scene.Summary, quote) || Quotations.Said(scene.Arrival, quote)) ||
            working.PublicEvidence.Concat(working.DmOnly).Any(e => e.Id == sourceId && e.Nature != "model_record" && Quotations.Said(e.Summary, quote));
    }

    private static bool WrittenEncounter(Campaign c, string? named) => RuntimeEncounters.Current(c) is null && ContentRuntime.AvailableEncounter(c) is { } waiting && (named is null || named == waiting.Id);
    private static GameException IsWritten() => new("encounter_is_written",
        "这里的遭遇是剧本写定的，敌人已经在场，不另建。有人动手就用 actions_propose 选它的开战候选，引擎会布图、摆好敌我；没开打就化解用 encounter_settle；要看出藏着的敌人，用 check_request（wisdom/Perception，不填 encounterId），DC 按正文，正文没写用 foes 的 hideDc。", 409);

    private static object EncounterRead(Campaign c) => new
    {
        version = c.Version,
        notice = "DM-only mechanical preparation, never copy the roster, positions or dice to public narration. KnownActors are per-seat discoveries; an attack reveals its attacker. No ordinary token tool can disclose a hidden instance." + " Hiding reason describes the original attempt, NOT current concealment: use hidden, Stealth.success and KnownActors. A known enemy may remain behind cover but is not unseen by that observer. Every enrolled unit participates even when its identity/initiative/position is withheld from this viewer. layout=null blocks delegation only; retain the original encounter and bind a grounded layout. Existing valid map/party positions need no repeated selection or placement.",
        encounter = RuntimeEncounters.Current(c),
        // The script's own encounter waiting here: its board is set out by the engine once the fight begins.
        authored = RuntimeEncounters.Current(c) is null && ContentRuntime.AvailableEncounter(c) is { } waiting ? new { waiting.Id, waiting.Title, foes = HarnessFoe.Capture(c, waiting) } : null,
        roster = c.Board?.Entities.Where(e => e.Source.EncounterId == RuntimeEncounters.Current(c)?.Definition.Id &&
            RuntimeEncounters.Current(c) is not null).Select(e => new
        { e.Id, sourceId = e.Source.Id, e.Appearance.Name, e.Appearance.Visibility,
            Placement = SharedBoard.PlacementOn(e, RuntimeEncounters.Current(c)!.Layout?.MapId ?? RuntimeEncounters.Current(c)!.ObservationMapId!), e.Statistics }).ToArray(),
        tactics = "rulesId is any monster id from rules_search or encounter_plan (\"monster:xmm:bandit\"); the server plays its stat block. Tactic engage or withdraw, or ranged for a monster with a ranged attack."
    };

    private (HarnessToolOutcome Outcome, Resolution Resolution) PrepareHarnessEncounter(Campaign c, string runId, string input,
        HarnessEncounterPrepare args, AdventureContext context, BoardMapView? suppliedMap)
    {
        ContextualRolls.RequireNoPending(c);
        if (ActionUnderstanding.Current(c) is not null)
            throw new GameException("encounter_setup_unavailable", "先完成当前待处理的行动或裁定。", 409);
        // The script's own fight needs no laying out: its start is among the candidates, and the engine sets the board.
        if (WrittenEncounter(c, args.EncounterId)) throw IsWritten();
        string quote = WorldMemories.Text(args.Quote, 800, multiline: true);
        if (!HasSceneEvidence(c, context, args.SourceId, quote))
            throw new GameException("encounter_source_unavailable", "遭遇必须引用当前已提供的非模型场景依据，不能自证新增敌人。", 409);
        var map = BoardMap(c, args.MapId, publicOnly: true);
        if (suppliedMap is null || suppliedMap.Id != map.Id || suppliedMap.Version != map.Version || suppliedMap.ContentHash != map.ContentHash)
            throw new GameException("stale_board_map", "遭遇依据的底图已变化，请先读取实际地图。", 409);
        if (args.Enemies is null || args.Enemies.Any(e => e is null) || args.Terrain is null)
            throw new GameException("harness_invalid_payload", "缺少完整战术布置。");
        var placements = args.Enemies.Select(e => new EncounterPlacement(e.RulesId, e.Name, e.Tactic, new(e.X, e.Y),
            e.HidingCover == "" ? null : e.HidingCover, e.HidingReason == "" ? null : e.HidingReason, localRules.Monster(e.RulesId)?.Stats)).ToArray();
        RuntimeEncounter setup;
        if (args.EncounterId is { } encounterId)
        {
            var original = RuntimeEncounters.Current(c);
            if (original?.Definition.Id != encounterId || original.SourceId != args.SourceId || original.Quote != quote)
                throw new GameException("encounter_setup_unavailable", "绑定布局须引用原遭遇及其原始来源，不重新建立敌人。", 409);
            setup = RuntimeEncounters.BindLayout(c, map, encounterId, args.LayoutReason, placements, args.Terrain);
        }
        else
        {
            setup = RuntimeEncounters.Prepare(c, map, null, IntentContexts.Bounded(Adventure.Current(c).Title, 70) + " · 战斗", args.SourceId, quote, args.LayoutReason, placements, args.Terrain);
            RuntimeEncounters.Establish(c, map, setup, placements, rules);
        }
        var (intent, root) = HarnessRoot(c, runId, input);
        var resolution = new Resolution("resolved", "encounter.prepare", setup.Layout is null
            ? "已完成本次观察的准备；尚未投掷玩家骰子。"
            : "已记录当前场景的战术布置；尚未开始战斗或投掷玩家骰子。", null, [], IntentId: runId);
        RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind);
        ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
        return (ToolOutcome(c, EncounterRead(c)), resolution);
    }

    private async Task<(HarnessToolOutcome Outcome, Resolution Resolution)> EngageHarnessEncounter(Campaign c, string runId, string input,
        string commandId, HarnessEncounterEngage args)
    {
        ContextualRolls.RequireNoPending(c);
        var setup = RuntimeEncounters.Current(c);
        if (setup?.Definition.Id != args.EncounterId || setup.Layout is null || setup.EngagementReason is not null || CombatEngine.Restricted(c) ||
            !StandardCombatEngine.CanStart(c) || ActionUnderstanding.Current(c) is not null)
            throw new GameException("encounter_setup_unavailable", "当前遭遇不能再次进入先攻或已有待处理行动。", 409);
        string reason = WorldMemories.Text(args.Reason, 500, multiline: true);
        var actors = PartyEngine.Characters(c).Select(p => p.Id).ToHashSet();
        if (args.SurprisedActors is null || args.SurprisedActors.Distinct().Count() != args.SurprisedActors.Length || args.SurprisedActors.Any(id => !actors.Contains(id) ||
            setup.Concealment?.Any(e => e.KnownActors.Contains(id)) == true || setup.Concealment?.Any(e => e.Hidden) != true))
            throw new GameException("encounter_setup_unavailable", "惊讶须引用本次未被发现的真实隐匿；已经发现敌人的队员不按伏击惊讶处理。", 409);
        await ClearForBattle(c);
        c.RuntimeEncounters![c.RuntimeEncounters.IndexOf(setup)] = setup with { SurprisedActors = args.SurprisedActors, EngagementReason = reason };
        var (intent, root) = HarnessRoot(c, runId, input);
        var starting = new Resolution("resolved", "encounter.engage", "敌对交锋即将开始，等待各队员确认自己的先攻。", null, [], IntentId: runId);
        RecordIntent(c, intent, starting, root ? "intent.request" : starting.Kind);
        ActionUnderstanding.Complete(c, starting, intent.ResultOrigin);
        var result = await PrepareAction(c, new(commandId, c.Version, "natural", Text: input), new("combat.start", ""), true, true, [], runId,
            useCurrentBoardMap: true);
        return (ToolOutcome(c, new { version = c.Version, resolution = result, pendingRoll = ContextualRolls.View(c) }, WaitFor(result)), result);
    }
}
