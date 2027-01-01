using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// Authoritative, short campaign transactions. No Pi/model await is allowed in these gates.
public sealed partial class GameService
{
    public CreatedCampaign CreateHarness(CreateHarnessCampaignRequest request)
    {
        if (!configuration.GetValue("Harness:Enabled", false)) throw HarnessJson.Conflict("harness_disabled");
        HarnessProfiles.Validate(request.Preset, request.Skills ?? []);
        if (request.Adventure is null) throw new GameException("content_required", "需要明确导入的冒险。");
        var profile = new HarnessProfile(request.Preset, HarnessJson.ProfileHash(request.Preset, request.Skills ?? []), request.Skills ?? []);
        return CreateCore(new(request.Name, request.CharacterName, request.TemplateId, request.Adventure,
            StartImmediately: true, Creation: request.Creation, Build: request.Build), profile);
    }
    private static void RequireLegacyInput(Campaign c)
    {
        if (c.Harness is not null) throw new GameException("harness_input_required", "此战役使用 Harness 输入；旧自然语言入口不会调用另一套模型。确认候选和投掷仍使用原专用入口。", 409);
    }
    public Task<HarnessAuthorization> AuthorizeHarness(string id, string token, CancellationToken ct, CombatRunAuthority? authority = null) =>
        AccessHarness(id, token, false, c => Task.FromResult(new HarnessAuthorization(c.ActingActorId, c.Version,
            c.Harness ?? throw HarnessJson.Conflict("harness_campaign_required"), c.OfflineTrial, AdventureOpenings.Needed(c), c.TimelineId, PartyEngine.Characters(c).Select(m => m.Id).ToArray())), ct, authority);

    public Task<AdventureProgressActor[]> AuthorizeHarnessProgress(string id, string token, CancellationToken ct, bool includeRevoked = false) =>
        store.Access(id, token, false, c =>
        {
            PartyEngine.RequireHost(c);
            if (c.Harness is null) throw HarnessJson.Conflict("harness_campaign_required");
            return Task.FromResult(PartyEngine.Characters(c, includeRevoked).Select(member => new AdventureProgressActor(member.Id, member.Character.Name)).ToArray());
        }, ct);

    public Task<HarnessStartContext> ValidateHarnessStart(string id, string token, int? version, CancellationToken ct, string? input = null, bool opening = false) =>
        store.Access(id, token, false, c =>
        {
            // Words are taken up in whatever state the table is in by then, and a table still gathering changes under whoever begins.
            RequireIntentContext(c, opening ? c.Version : version ?? c.Version);
            if (opening) HarnessOpenings.RequireCaptain(c);
            else if (AdventureOpenings.Needed(c)) throw HarnessJson.Conflict("opening_required");
            if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
            if (!opening) GameLifecycle.RequireFree(c);
            return Task.FromResult(new HarnessStartContext(workspaces.Get(c).Active, input is null ? HarnessMemories.Build(c) : HarnessLongMemory.ForRun(c, input), localRules.CaptureVersion(), c.Version, c.TimelineId));
        }, ct);

    private static void HarnessContext(Campaign c, string actor, int version)
    {
        if (c.ActingActorId != actor || c.Harness is null) throw new GameException("unauthorized", "运行席位无效。", 401);
        if (c.Version != version) throw HarnessJson.Conflict("stale_version");
        RequireActive(c); CharacterReviews.RequireApproved(c);
        // A terminal character may still receive the already-resolved battle ending.
        // This grants no character action: only the combat host's pending narration/queue remains.
        if (!HasCombatNarrationWork(c)) GameLifecycle.RequireAction(c);
        if (!ContentRuntime.Ready(c) || c.OfflineTrial) throw HarnessJson.Conflict("harness_unavailable");
    }
    // A run whose campaign moved on under it by other seats alone (a teammate's vote, roll, opening) goes on from the present:
    // the version to continue at, or null when its own seat acted, a fight began or it no longer may act.
    // telling: only the narration of what is already settled is left, which even the seat's own later clicks do not undo.
    internal Task<int?> CatchUpHarness(HarnessRun run, string token, CancellationToken ct, CombatRunAuthority? authority = null, bool telling = false) =>
        AccessHarness(run.CampaignId, token, false, c =>
        {
            CampaignTimeline.Require(c, run.TimelineId);
            // It decides nothing: whatever the players do meanwhile, it goes on for as long as its fight is hosted.
            if (run.CombatCommand is not null || telling && run.CombatSessionId is not null)
            {
                if (c.ActingActorId != run.ActorId || c.Version <= run.Version || CombatAgentSessions.Current(c)?.Id != run.CombatSessionId) return Task.FromResult<int?>(null);
                HarnessContext(c, run.ActorId, c.Version);
                return Task.FromResult<int?>(c.Version);
            }
            // A fight's own input goes on while that fight does; a story action does not carry over into one.
            if (c.ActingActorId != run.ActorId || c.Version <= run.Version ||
                (run.CombatSessionId is { } fight ? !CombatEngine.InCombat(c) || CombatAgentSessions.Current(c)?.Id != fight : CombatEngine.InCombat(c) || CombatAgentSessions.Current(c) is not null) ||
                ContextualRolls.ChangedFor(c, run.ActorId, run.Version) || ActionUnderstanding.Current(c) is not null || ContextualRolls.Current(c) is not null) return Task.FromResult<int?>(null);
            HarnessContext(c, run.ActorId, c.Version);
            return Task.FromResult<int?>(c.Version);
        }, ct, authority);
    // The present version, when all that happened since is the telling of a fight; null when anything else did.
    internal Task<int?> OnlyTold(HarnessRun run, string token, CancellationToken ct, CombatRunAuthority? authority = null) => AccessHarness(run.CampaignId, token, false, c =>
    {
        CampaignTimeline.Require(c, run.TimelineId);
        return Task.FromResult<int?>(c.Version > run.Version && ContextualRolls.OnlyTold(c, run.Version) ? c.Version : null);
    }, ct, authority);
    // What the host's other round told while this passage was being written, where both have the same person speak: the
    // passage is then written again with the other in view, so that nobody says two things at once.
    internal Task<(int Version, string Told)?> ToldBeside(HarnessRun run, string token, string narrative, CancellationToken ct, CombatRunAuthority? authority = null) => AccessHarness<(int, string)?>(run.CampaignId, token, false, c =>
    {
        CampaignTimeline.Require(c, run.TimelineId);
        if (c.Version == run.Version || !ContextualRolls.OnlyTold(c, run.Version)) return Task.FromResult<(int, string)?>(null);
        var speakers = StoryBlocks.Speech(narrative).Select(s => s.Speaker).ToHashSet(StringComparer.Ordinal);
        var told = c.Events.Where(e => e.Sequence > run.Version && ActionUnderstanding.VisibleTo(c, e) && StoryBlocks.Speech(e.Narrative).Any(s => speakers.Contains(s.Speaker))).Select(e => e.Narrative).ToArray();
        return Task.FromResult<(int, string)?>(told.Length == 0 ? null : (c.Version, string.Join("\n", told)));
    }, ct, authority);
    internal Task ValidateHarnessEmission(HarnessRun run, string token, CancellationToken ct, CombatRunAuthority? authority = null) =>
        AccessHarness(run.CampaignId, token, false, c =>
        {
            CampaignTimeline.Require(c, run.TimelineId);
            HarnessContext(c, run.ActorId, run.Version);
            return Task.FromResult(true);
        }, ct, authority);

    public Task<HarnessToolOutcome> HarnessTool(string id, string token, string actor, string runId, string input,
        int version, string commandId, string fingerprint, HarnessToolRequest request, string[] offeredIds, CancellationToken ct, HarnessProfile frozenProfile,
        bool contextAlreadyRead = false, string[]? offeredMemoryIds = null, string? rulesCatalogVersion = null, BoardMapView? suppliedBoardMap = null,
        string? executionRunId = null, string? combatSessionId = null, CombatRunAuthority? authority = null, bool opening = false, string[]? playerAnswers = null, int? toldThrough = null, bool handedOver = false, TableVoice[]? voices = null, bool late = false, string[]? willing = null)
    {
        bool write = request.Name is "combat_yield" or "combat_condition" or "combat_truce" or "combat_return" or "opening_commit" or "combat_delegate" or "encounter_prepare" or "encounter_engage" or "check_request" or "actions_propose" or "world_record" or "narrative_commit" or "world_route_set" or "story_advance" or "party_rest" or "party_award" or "encounter_settle" or "party_pay" or "party_condition" or "party_gear" or "party_taken" or "party_store" or "handout_give" or "spell_record" or "item_enhance" or "token_spawn" or "token_move" or "token_update" or "token_remove" or "map_select";
        bool refreshOnly = !contextAlreadyRead && HarnessExecutionProtocol.RequiresFrame(request.Name);
        return AccessHarness(id, token, write && !refreshOnly, async c =>
        {
            if (c.ActingActorId != actor || c.Harness is null) throw new GameException("unauthorized", "运行席位无效。", 401);
            // The complete original tool output is committed in the SAME transaction as its effects.
            // Recovering the gap before run-journal save must never substitute a newer snapshot.
            if (write && store.FindReceipt(c, commandId) is { } receipt)
            {
                if (receipt.Fingerprint != fingerprint || receipt.HarnessOutput is null) throw HarnessJson.Conflict("idempotency_conflict");
                return HarnessJson.Read<HarnessToolOutcome>(receipt.HarnessOutput.Value);
            }
            if (request.Name == "map_request" && mapCatalog.AutomaticReceipt(c.Id, actor, commandId, fingerprint) is { } mapReceipt)
            {
                var replay = new HarnessToolOutcome(mapReceipt.Version, new(HarnessJson.Serialize(mapReceipt),
                    IsError: mapReceipt.Map.Status is "failed" or "withheld" or "unavailable"));
                return HarnessExecutionProtocol.Describe(replay, mapReceipt.Version);
            }
            HarnessContext(c, actor, version);
            RequireCombatOwner(c, executionRunId, combatSessionId);
            string CatalogId(string itemId, string name) => HarnessContextReads.IdOf(itemId, name,
                rulesCatalogVersion is null ? null : localRules.Read(rulesCatalogVersion), c.Adventure?.Items);
            if (request.Name != "narrative_commit" && !HarnessTools.All.Any(t => t.Name == request.Name))
                throw HarnessJson.Conflict("harness_tool_unavailable");
            if (opening ? !HarnessOpenings.Allows(request.Name) : request.Name == "opening_commit")
                throw HarnessJson.Conflict("harness_tool_unavailable");
            HarnessToolOutcome result;
            Resolution? resolution = null;
            if (refreshOnly) return HarnessExecutionProtocol.RefreshRequired(c.Version);
            if (request.Name is "encounter_prepare" or "token_spawn" or "token_move" or "token_update" or "token_remove")
            {
                if (suppliedBoardMap is null) return HarnessExecutionProtocol.RefreshRequired(c.Version);
                var currentMap = mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, SharedBoard.SelectedMapId(c),
                    allowFallback: !CombatEngine.InCombat(c) || c.Combat?.BoardLayout is null);
                if (currentMap is null || currentMap.Id != suppliedBoardMap.Id || currentMap.Version != suppliedBoardMap.Version ||
                    currentMap.ContentHash != suppliedBoardMap.ContentHash)
                    return HarnessExecutionProtocol.RefreshRequired(c.Version);
            }
            bool combatAgent = combatSessionId is not null;
            var fight = combatAgent ? CombatAgentSessions.Require(c, combatSessionId!) : null;
            var said = fight?.Inputs.Single(i => i.RunId == executionRunId && i.ActorId == actor);
            bool commandNarration = said?.Command is not null, tells = said is not null && Tells(c, fight!, said);
            bool more = false;
            if (combatAgent && HarnessCombatCommands.CarriesOut(request.Name)) (request, more) = HarnessCombatCommands.More(request);
            if (commandNarration && !HarnessCombatCommands.Allows(request.Name))
                return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_tool_unavailable",
                    "这一段只写已经发生的事；玩家的行动、反应和投掷由本人在自己的页面上做。");
            if (!HarnessAgentContexts.Allows(request.Name, combatAgent))
                return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_tool_unavailable", "当前主持角色没有此能力；不要旁路委派或重做已完成步骤。");
            if (tells && HasCombatNarrationWork(c) && request.Name is "actions_propose" or "ask_player")
                return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "combat_narration_required",
                    "先用 world_record 写出已经发生的事；不能跳过剧情或替玩家行动。");
            var context = BuildHarnessContext(c, input, runId, combatAgent, playerAnswers: playerAnswers, tells: tells);
            var candidates = context.Intent.Commands;
            if (request.Name == "opening_commit")
                (result, resolution) = CommitOpening(c, HarnessJson.Read<OpeningNarrativeArgs>(request.Arguments));
            else if (request.Name == "context_read" &&
                HarnessJson.Read<HarnessContextReadArgs>(request.Arguments) is { Scope: not "context" } read)
            {
                if (combatAgent && read.Scope != "character")
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_tool_unavailable", "战斗上下文只支持context/character，不读取探索资料。");
                HarnessContextReads.Validate(read);
                result = ToolOutcome(c, read.Scope switch
                {
                    "character" => new { version = c.Version, self = HarnessCharacterContext.Capture(c) },
                    "scene" => new { version = c.Version, scenePresentation = ScenePresentation(c, context, includeArrival: true) },
                    "supplies" => HarnessSupplyContext.Read(c, read.Offset, read.Limit),
                    _ => HarnessContextReads.Items(c.Version, read, rulesCatalogVersion is null ? null : localRules.Read(rulesCatalogVersion), c.Adventure?.Items)
                });
            }
            else if (request.Name is "context_read" or "actions_list")
            {
                if (request.Name == "context_read")
                    HarnessContextReads.Validate(HarnessJson.Read<HarnessContextReadArgs>(request.Arguments));
                else HarnessJson.Read<EmptyHarnessArgs>(request.Arguments);
                var ids = candidates.Select(x => x.Id).ToArray();
                object output;
                if (request.Name == "actions_list")
                    output = new { version = c.Version, candidates = context.Intent.Candidates,
                        notice = "这就是全部候选，再查也一样。玩家要做的事这里没有，就用别的工具裁定，或照实写出为什么做不成；没执行的移动和攻击不写成已经发生。" };
                else output = combatAgent && HarnessCombatContext.Current(c, CombatAgentSessions.Require(c, combatSessionId!)) is { } battlefield
                    ? new { version = c.Version, context, combat = battlefield }
                    : new { version = c.Version, context };
                result = ToolOutcome(c, output, offered: ids);
                if (request.Name == "context_read")
                    result = result with { OfferedMemoryIds = context.KnownMemory.Select(m => m.Id).ToArray() };
            }
            else if (request.Name == "story_shared_read")
            {
                var args = HarnessJson.Read<HarnessSharedStoryQuery>(request.Arguments);
                if (args.After < 0 || args.Limit is < 1 or > 8) throw new GameException("harness_invalid_payload", "公开消息分页范围无效。");
                result = ToolOutcome(c, SharedStoryPage(c, args.After, args.Limit));
            }
            else if (request.Name is HarnessToolShelf.Look or "token_read" or "token_spawn" or "token_move" or "token_update" or "token_remove")
                (result, resolution) = ExecuteHarnessBoard(c, runId, input, commandId, request, suppliedBoardMap);
            else if (request.Name == "map_select")
            {
                var args = HarnessJson.Read<HarnessMapSelectArgs>(request.Arguments);
                var map = SelectSharedMap(c, args.MapId, args.MapVersion);
                resolution = new("resolved", "map.select", "已切换当前场景共享地图；单位位置未改变。", null, []);
                result = ToolOutcome(c, new { version = c.Version, selectedMapId = map.Id,
                    notice = "Selection only; no units moved and no scale changed. The next model slot provides this map's exact image and metadata before any positional command." });
            }
            else if (request.Name == "check_request")
            {
                var args = HarnessJson.Read<HarnessCheckV62Args>(request.Arguments);
                if (!args.Passive)
                {
                    if (Unannounced(c, runId, args.Before)) return BeforeRequired(c, request.Name);
                    Announce(c, runId, input, args.Before);
                }
                (result, resolution) = RequestHarnessCheck(c, runId, input, args.Check(), context, args.CheckType, args.Reason, args.OnFailure,
                    args.WholeParty, args.Teammates, args.Finds);
                await RollForTheAbsent(c);
                if (result.Version != c.Version) result = ToolOutcome(c, new { version = c.Version, resolution }, WaitFor(resolution));
            }
            else if (request.Name == "checks_result")
            {
                var args = HarnessJson.Read<HarnessCheckReadArgs>(request.Arguments);
                if (args.Scope is not ("current" or "scene") || args.Offset < 0 || args.Limit is < 1 or > 8 ||
                    args.Scope == "current" && (args.Offset != 0 || args.Limit != 8))
                    throw new GameException("harness_invalid_payload", "检定读取需使用current或scene；只有scene支持分页。");
                if (args.Scope == "scene") return HarnessExecutionProtocol.Describe(ToolOutcome(c, ReadSceneChecks(c, args)), c.Version);
                var rolls = c.PendingRolls.Where(r => r.IntentId == runId && r.ActorId == actor).TakeLast(8)
                    .Select(r => new { r.Id, r.Status, Result = r.Result is null ? null : CombatVisibility.ForViewer(c, r.Result, publicOnly: true) }).ToArray();
                result = ToolOutcome(c, new { version = c.Version, rolls });
            }
            else if (request.Name == "map_request")
            {
                var mapArgs = HarnessJson.Read<HarnessMapRequestArgs>(request.Arguments);
                var specification = HarnessMaps.PublicSpecification(c, mapArgs);
                if (!contextAlreadyRead)
                {
                    // Ordering feedback is a completed, side-effect-free tool result, not a
                    // terminal run error. It grants no references and never queues/bills a map.
                    result = new(c.Version, new(HarnessJson.Serialize(new
                    {
                        version = c.Version, status = "context_required", code = "harness_context_required", nextTool = "context_read",
                        message = "Read the current public context, then make a new map_request tool call. No map was requested. Do not repeat completed actions."
                    })));
                }
                else
                {
                    // The provider may return an unoffered tool or the map may have completed
                    // since the model frame. v22 must recheck at the side-effect boundary;
                    // original map receipts above still replay before this capability check.
                    var status = ReadSceneMapStatus(c, context.KnownScenes.Any(scene => scene.Id == c.SceneId) ? c.SceneId : "");
                    if (!status.GenerationEnabled || status.SceneId.Length == 0)
                        return HarnessExecutionProtocol.RefreshRequired(c.Version);
                    // Selecting is an existing separately receipted campaign write. Do not
                    // mix it with the image queue commit across two stores: require the DM
                    // to anchor an otherwise implicit current map before requesting another.
                    if (SharedBoard.SelectedMapId(c) is null &&
                        mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, null) is { } currentMap)
                        return HarnessExecutionProtocol.Describe(new(c.Version, new(HarnessJson.Serialize(new
                        {
                            version = c.Version, code = "map_selection_required", nextTool = "map_select",
                            mapId = currentMap.Id, mapVersion = currentMap.Version,
                            message = "No map was queued. First select this existing current map to keep it displayed while a supplementary map generates; then request the needed map. No player confirmation is needed."
                        }), IsError: true)), c.Version);
                    var map = mapCatalog.RequestAutomatic(c.Id, c.SceneId, c.Version, actor, commandId, fingerprint, specification, adventureLibrary,
                        HarnessMaps.TacticalExtentFeet(mapArgs));
                    result = ToolOutcome(c, map);
                    if (map.Map.Status is "failed" or "withheld" or "unavailable")
                        result = result with { Reply = result.Reply with { IsError = true } };
                }
            }
            else if (request.Name == "world_routes")
            {
                var args = HarnessJson.Read<HarnessWorldRouteQuery>(request.Arguments);
                if (args.Offset is < 0 or > WorldRoutes.MaximumRoutes || args.Limit is < 1 or > 16)
                    throw new GameException("harness_invalid_payload", "路线分页参数无效。");
                var routes = WorldRoutes.KnownRoutes(c).Skip(args.Offset).Take(args.Limit + 1).ToArray();
                result = ToolOutcome(c, new { version = c.Version, scope = "current_scene_authored_and_dynamic",
                    routes = routes.Take(args.Limit).ToArray(), nextOffset = routes.Length > args.Limit ? (int?)(args.Offset + args.Limit) : null });
            }
            else if (request.Name == "adventure_read")
                result = ToolOutcome(c, new { version = c.Version, text = HarnessAdventureBook.Read(c, HarnessJson.Read<HarnessAdventureReadArgs>(request.Arguments).Id) });
            else if (request.Name == HarnessToolShelf.Open)
            {
                var names = HarnessJson.Read<HarnessToolsOpenArgs>(request.Arguments).Names;
                // What is on the table already is simply there; only a name no tool has is a mistake.
                if (names is not { Length: > 0 } || !names.All(n => HarnessTools.All.Any(t => t.Name == n))) throw new GameException("invalid_tools_open", "names 只能填说明里列出的工具名。", 409);
                // A new map is picked before it is used.
                result = ToolOutcome(c, new { version = c.Version, opened = names.Concat(names.Contains("map_request") ? ["map_select"] : Array.Empty<string>()).Distinct().ToArray() });
            }
            else if (request.Name is "world_route_set" or "story_advance")
            {
                // The host's own rulings: which way is open, and how far the story has come.
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var before = ActivityRecords.Capture(c);
                Resolution ruled;
                try
                {
                    ruled = request.Name == "story_advance" ? StoryAdvance.Apply(c, HarnessJson.Read<StoryAdvanceRequest>(request.Arguments))
                        : WorldRoutes.Set(c, HarnessJson.Read<WorldRouteRequest>(request.Arguments));
                }
                catch (GameException error) when (error.Code is "invalid_story_advance" or "invalid_world_route")
                { return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, error.Code, error.Message); }
                var (intent, root) = HarnessRoot(c, runId, input);
                resolution = ruled with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "party_rest")
            {
                // Resting is a party decision the host makes; the server checks the place, the clock and everyone's state.
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<HarnessPartyRestArgs>(request.Arguments);
                if (Underway(c, request, PartyRest.Target(args.Kind, args.Until)) is { } standing) return standing;
                // One yes covers what one input asks of the party: to the woods, and to sleep there.
                if (!Agreed(c.PendingIntents.FirstOrDefault(i => i.Id == runId)) && ActionUnderstanding.ConsentFor(c, willing) is { } consent)
                {
                    // The others say yes or no on their own pages; the rest happens once everyone agrees.
                    PartyRest.Require(c, args.Kind, args.Until);
                    var (asking, first) = HarnessRoot(c, runId, input);
                    asking.Options = [new("party-rest", PartyRest.Label(c, args.Kind, args.Until), "rest", new("", "", ""), new("party.rest", PartyRest.Target(args.Kind, args.Until)))];
                    asking.Status = "pending"; asking.Question = "等队友同意"; asking.Consent = consent;
                    resolution = new("awaiting_confirmation", "intent.request", asking.Question, null, [], IntentId: asking.Id);
                    RecordIntent(c, asking, resolution, first ? "intent.request" : "intent.clarify");
                    result = ToolOutcome(c, new { version = c.Version, resolution, pendingIntent = ActionUnderstanding.View(c) }, WaitFor(resolution));
                }
                else
                {
                    resolution = PartyRest.Rest(c, args.Kind, rules, until: args.Until) with { IntentId = runId };
                    var (intent, root) = HarnessRoot(c, runId, input);
                    RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind);
                    ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                    result = ToolOutcome(c, new { version = c.Version, resolution });
                }
            }
            else if (request.Name == "item_enhance")
            {
                // A place or power that makes a plain weapon or armor magic for a while (the Forge of Spells).
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<HarnessItemEnhanceArgs>(request.Arguments);
                var (intent, root) = HarnessRoot(c, runId, input);
                var before = ActivityRecords.Capture(c);
                resolution = MagicItems.Enhance(c, args.ActorId, args.ItemId, args.Bonus, args.Dice, args.Die, args.Reason, rules.Dice) with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "spell_record")
            {
                // A spell the engine has no card for: the cast and its cost are recorded, the DM rules the effect.
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<HarnessSpellRecordArgs>(request.Arguments);
                var (intent, root) = HarnessRoot(c, runId, input);
                var before = ActivityRecords.Capture(c);
                resolution = SpellRecords.Cast(c, intent, args.OptionId, args.Reason, rules.Dice, args.Target) with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "party_award")
            {
                // Experience and treasure the adventure awards; the host decides who gets which item.
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<HarnessPartyAwardArgs>(request.Arguments);
                var (intent, root) = HarnessRoot(c, runId, input);
                var before = ActivityRecords.Capture(c);
                resolution = PartyAwards.Grant(c, intent, new(args.Reason, args.Experience, args.Items?.Select(i => i is null ? i! : i with { ItemId = CatalogId(i.ItemId, i.Name) }).ToArray())) with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "encounter_settle")
            {
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<HarnessEncounterSettleArgs>(request.Arguments);
                if (args.Foes == "hostile") return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "encounter_unsettled", "敌人还在对峙，遭遇照旧等着，什么都没有记。直接用 world_record 写眼前的情形。");
                if (args.Foes is not ("surrendered" or "agreed" or "left")) throw HarnessJson.Conflict("harness_invalid_payload");
                var before = ActivityRecords.Capture(c);
                Resolution settled;
                try { settled = EncounterSettlement.Settle(c, args.EncounterId, args.Reason, args.Foes); }
                catch (GameException error) when (error.Code == "encounter_settle_unavailable")
                { return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, error.Code, error.Message); }
                var (intent, root) = HarnessRoot(c, runId, input);
                resolution = settled with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "party_pay")
            {
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var args = HarnessJson.Read<PartyPaymentRequest>(request.Arguments);
                args = args with { Items = args.Items?.Select(i => i is null ? i! : i with { ItemId = CatalogId(i.ItemId, i.Name) }).ToArray() };
                var (intent, root) = HarnessRoot(c, runId, input);
                var before = ActivityRecords.Capture(c);
                resolution = PartyAwards.Pay(c, intent, args, RuleNames.Text) with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name is "party_condition" or "party_gear" or "party_taken" or "party_store" or "handout_give")
            {
                ContextualRolls.RequireNoPending(c);
                if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
                var before = ActivityRecords.Capture(c);
                Resolution done;
                try
                {
                    done = request.Name switch
                    {
                        "party_condition" => PartyConditions.Set(c, HarnessJson.Read<PartyConditionRequest>(request.Arguments)),
                        "party_store" => StockStore(c, HarnessJson.Read<PartyStoreRequest>(request.Arguments), CatalogId),
                        "handout_give" => HandOut(c, HarnessJson.Read<HandoutHarnessArgs>(request.Arguments)),
                        "party_gear" => PartyGear.Set(c, HarnessJson.Read<PartyGearRequest>(request.Arguments), RuleNames.Text),
                        _ => await TakeParty(c, HarnessJson.Read<HarnessPartyTakenArgs>(request.Arguments))
                    };
                }
                catch (GameException error) when (error.Code is "invalid_party_condition" or "invalid_party_gear" or "invalid_party_taken" or "invalid_party_store" or "invalid_story_items" or "table_note_refused" or "map_not_found")
                { return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, error.Code, error.Message); }
                var (intent, root) = HarnessRoot(c, runId, input);
                resolution = done with { IntentId = runId };
                var changes = ActivityRecords.Changes(before, c);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind, changes: changes);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution });
            }
            else if (request.Name == "world_search")
            {
                var found = HarnessWorldSearch.Search(c, HarnessJson.Read<HarnessWorldSearchArgs>(request.Arguments));
                result = ToolOutcome(c, found) with { OfferedMemoryIds = found.Entries.Select(m => m.Id).ToArray() };
            }
            else if (request.Name == "ctx_search")
                result = ToolOutcome(c, HarnessHistorySources.View(HarnessHistorySources.Search(c.Version, combatSessionId, CaptureHistorySources(c, runId, combatSessionId),
                    HarnessJson.Read<HarnessHistorySearchArgs>(request.Arguments))));
            else if (request.Name == "ctx_expand")
                result = ToolOutcome(c, HarnessHistorySources.View(HarnessHistorySources.Expand(c.Version, CaptureHistorySources(c, runId, combatSessionId),
                    HarnessJson.Read<HarnessHistoryExpandArgs>(request.Arguments))));
            else if (request.Name == "rules_search")
                result = ToolOutcome(c, HarnessRules.Search(localRules, rulesCatalogVersion, c.Version, HarnessJson.Read<HarnessRulesSearchArgs>(request.Arguments)));
            else if (request.Name == "rules_read")
                result = ToolOutcome(c, HarnessRules.Read(localRules, rulesCatalogVersion, c.Version, HarnessJson.Read<HarnessRulesReadArgs>(request.Arguments)));
            else if (request.Name == "dm_reference")
                result = ToolOutcome(c, HarnessDmTools.Reference(c.Version, HarnessJson.Read<DmReferenceArgs>(request.Arguments)));
            else if (request.Name == "encounter_plan")
                result = ToolOutcome(c, HarnessDmTools.Encounter(c, localRules.Read(rulesCatalogVersion), HarnessJson.Read<EncounterPlanArgs>(request.Arguments)));
            else if (request.Name == "treasure_generate")
                result = ToolOutcome(c, HarnessDmTools.TreasurePlan(c, runId, localRules.Read(rulesCatalogVersion), HarnessJson.Read<TreasureGenerateArgs>(request.Arguments)));
            else if (request.Name == "encounter_read")
            {
                HarnessJson.Read<EmptyHarnessArgs>(request.Arguments);
                result = ToolOutcome(c, EncounterRead(c));
            }
            else if (request.Name == "encounter_prepare")
            {
                var args = HarnessJson.Read<HarnessEncounterPrepare>(request.Arguments);
                (result, resolution) = PrepareHarnessEncounter(c, runId, input, args, context, suppliedBoardMap);
            }
            else if (request.Name == "combat_delegate")
            {
                var args = HarnessJson.Read<CombatDelegateArgs>(request.Arguments);
                if (!CombatEngine.InCombat(c) && Unannounced(c, runId, args.Before)) return BeforeRequired(c, request.Name);
                bool met = FacedAlready(c);
                Announce(c, runId, input, args.Before);
                await ClearForBattle(c);
                (result, resolution) = DelegateCombat(c, token, executionRunId ?? "", runId, input, args, met, rulesCatalogVersion, authority, playerAnswers);
            }
            else if (request.Name == "encounter_engage")
            {
                if (combatSessionId is null) throw HarnessJson.Conflict("combat_delegation_required");
                (result, resolution) = await EngageHarnessEncounter(c, runId, input, commandId, HarnessJson.Read<HarnessEncounterEngage>(request.Arguments));
            }
            else if (request.Name is "combat_yield" or "combat_condition" or "combat_truce")
            {
                Func<Resolution> ruling;
                if (request.Name == "combat_truce") { var truce = HarnessJson.Read<HarnessCombatTruceArgs>(request.Arguments); ruling = () => combat.Truce(c, truce.Reason); }
                else if (request.Name == "combat_condition") { var ruled = HarnessJson.Read<CombatConditionRequest>(request.Arguments); ruling = () => combat.Condition(c, ruled); }
                else { var yield = HarnessJson.Read<HarnessCombatYieldArgs>(request.Arguments); ruling = () => yield.Flee ? combat.Flee(c, yield.UnitId, yield.To, yield.Reason) : combat.Yield(c, yield.UnitId, yield.Reason); }
                if (!combatAgent || !CombatEngine.InCombat(c))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "combat_required", "只有进行中的战斗里才能处理投降、逃跑、停手和裁定状态。");
                try { resolution = RuleInCombat(c, runId, input, ruling); }
                catch (GameException error) when (error.Code is "invalid_yield" or "invalid_combat_condition" or "invalid_truce")
                { return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, error.Code, error.Message); }
                result = ToolOutcome(c, new { version = c.Version, resolution = CombatVisibility.ForViewer(c, resolution, publicOnly: true) });
            }
            else if (request.Name == "combat_return")
            {
                string reason = WorldMemories.Text(HarnessJson.Read<HarnessCombatReturnArgs>(request.Arguments).Reason, 500, multiline: true);
                // The story's host read this input's first hand-back and called the fight again: it stands, or the two pass it to and fro for good.
                var called = CombatAgentSessions.Require(c, combatSessionId!);
                if (called.Inputs[0].RunId == executionRunId &&
                    c.CombatAgentSessions!.Any(s => s.Id != called.Id && s.ParentRunId == called.ParentRunId && s.Released is not null))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "combat_called",
                        "剧情主持看过你的退回，仍判定这场仗要打：多半是敌人先动手。用开战候选叫先攻，不再退回；玩家之后改主意仍可退回。");
                try { CombatAgentSessions.Release(c, reason); }
                catch (GameException error) when (error.Code == "combat_under_way")
                { return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, error.Code, error.Message); }
                var (intent, root) = HarnessRoot(c, runId, input);
                resolution = new Resolution("resolved", "combat.return", "还没有动手，场面交回剧情。", null, [], IntentId: runId);
                RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind);
                ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
                result = ToolOutcome(c, new { version = c.Version, resolution, next = "用 world_record（complete=true）写一句眼前的动作就结束；去了哪里、休息得怎样由探索主持结算，这里不写。" });
            }
            else if (request.Name == "actions_propose")
            {
                ContextualRolls.RequireNoPending(c);
                var args = HarnessJson.Read<ProposeHarnessArgs>(request.Arguments);
                var selected = offeredIds.Contains(args.CandidateId) ? candidates.FirstOrDefault(x => x.Id == args.CandidateId) : null;
                if (selected is null) throw HarnessJson.Conflict("intent_option_unavailable");
                // One call to initiative is enough: another player's "me too" waits for the same dice.
                if (selected.Action?.Kind == "combat.start" && c.PendingRolls.Any(r => r.Status == "pending" && r.GroupId != ""))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "initiative_called",
                        "先攻已经叫过，正在等队友投掷，投完就开打。用 world_record 回应这位玩家就结束。");
                // Choosing the fight hands it straight to the combat host, which asks for initiative;
                // the engine lays out the board. Nothing here is the exploration DM's to arrange.
                if (selected.Action is { Kind: "travel" } way && Revealed.Nameless(c, way.Target))
                {
                    // The table reads the name it was just given, not the one the candidate was listed under.
                    string written = Revealed.Way(c, way.Target);
                    Revealed.Name(c, args.PlaceName, way.Target);
                    string named = Revealed.Way(c, way.Target);
                    selected = selected with { Label = selected.Label.Replace(written, named, StringComparison.Ordinal),
                        Details = selected.Details with { TargetLabel = selected.Details.TargetLabel.Replace(written, named, StringComparison.Ordinal) } };
                }
                if (selected.Action is { Kind: "travel" } going && Underway(c, request, going.Target) is { } standing) return standing;
                bool calls = combatSessionId is null && selected.Action is { } step && (step.Kind == "combat.start" || ContentRuntime.FindAction(c, step.Kind, step.Target)?.Check is not null);
                if (calls && Unannounced(c, runId, args.Before)) return BeforeRequired(c, request.Name);
                bool met = FacedAlready(c);
                // Whatever the host wrote for the table is told, called for or not.
                // Those an open fight is about to start with are in plain sight, so whoever steps in front of the others knows which way that is.
                if (combatSessionId is null && selected.Action?.Kind == "combat.start" && ContentRuntime.AvailableEncounter(c) is { } facing) ShowPeople(c, [facing.Id]);
                if (combatSessionId is null) Announce(c, runId, input, args.Before, args.Moved);
                if (selected.Action?.Kind == "combat.start" && args.Drawn is { Length: > 0 } drawn)
                {
                    if (!c.ActingCharacter.Inventory.Any(i => i.Id == drawn && i.Quantity > 0))
                        return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "weapon_unavailable", "drawn 写他背包里那件兵器的 id；他没有的写不了。");
                    c.ActingCharacter = EquipmentLoadout.Draw(c.ActingCharacter, drawn);
                }
                if (selected.Action?.Kind == "combat.start") await ClearForBattle(c);
                if (combatSessionId is null && selected.Action?.Kind == "combat.start")
                {
                    var encounter = ContentRuntime.AvailableEncounter(c) ?? throw HarnessJson.Conflict("intent_option_unavailable");
                    string reason = WorldMemories.Text(selected.Label, 1000, multiline: true); // the player's words are handed over beside it
                    (result, resolution) = DelegateCombat(c, token, executionRunId ?? "", runId, input, new(encounter.Id, reason, [], Unseen: args.Unseen, Asleep: args.Asleep, Surprised: args.Surprised, Afflicted: args.Afflicted), met, rulesCatalogVersion, authority, playerAnswers);
                }
                else
                {
                    var (intent, root) = HarnessRoot(c, runId, input);
                    // The party agreed to what this input asked; the later legs of its trip (past a stop on the way) need no second yes.
                    bool agreed = Agreed(intent);
                    intent.Options = [selected]; intent.Status = "pending";
                    intent.NpcNamingVersion = NpcNames.Version;
                    intent.UseCurrentBoardMap = true;
                    intent.Question = "要这样做吗？";
                    // Going elsewhere takes the whole party: the others say yes or no on their own pages first.
                    if (selected.Action?.Kind != "travel" || !agreed) intent.Consent = null;
                    if (selected.Action?.Kind == "travel" && !agreed && ActionUnderstanding.ConsentFor(c, willing) is { } consent)
                    { intent.Consent = consent; intent.Question = "等队友同意"; }
                    resolution = new("awaiting_confirmation", "intent.request", intent.Question, null, [], IntentId: intent.Id);
                    RecordIntent(c, intent, resolution, root ? "intent.request" : "intent.clarify");
                    // The host asked and the player answered: that was the yes. Only a step in a fight that lets a foe strike is asked about again.
                    bool answered = playerAnswers is { Length: > 0 } && !CombatEngine.InCombat(c);
                    if ((intent.Consent is null || agreed) && (answered || InputContinuation.CanExecuteDirectly(c, selected)))
                        resolution = await ExecuteIntentOption(c, intent, selected.Id, commandId);
                    result = ToolOutcome(c, new { version = c.Version, resolution, pendingRoll = ContextualRolls.View(c), pendingIntent = ActionUnderstanding.View(c),
                        told = combatSessionId is null && !string.IsNullOrWhiteSpace(args.Before) ? "before 全桌已经读到。后面的工具从它之后接着写，不重讲。" : null }, WaitFor(resolution));
                }
            }
            else if (request.Name is "world_record" or "narrative_commit")
            {
                // The telling of a click, or of words whose player has gone on by clicking, stands in the way of nothing the seat
                // has been asked since, nor the other way round. Nothing further is done in that player's name.
                // So too the opening of a fight that put its speaker down before their first turn: the death save waits beside it.
                bool aside = commandNarration || handedOver || tells && ContextualRolls.Current(c)?.Intent?.Kind == "combat.death_save";
                if (!aside)
                {
                    ContextualRolls.RequireNoPending(c);
                    if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("harness_mechanical_wait");
                }
                var args = HarnessJson.Read<NarrativeHarnessArgs>(request.Arguments).Disguised(c);
                if (commandNarration && args.Complete == false)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_invalid_payload",
                        "这一段一次写完：complete 用默认值。");
                if (CombatEngine.InCombat(c) && (args.Items is { Length: > 0 } || args.Supplies is { Length: > 0 }))
                    throw new GameException("harness_invalid_payload", "战斗叙述不能同时授予物品或物资；先处理实际战斗。");
                if (args.PrivateMessages is not null && request.Name != "world_record")
                    throw new GameException("harness_invalid_payload", "privateMessages 仅供新 world_record 使用。");
                if (args.Private is not null && request.Name != "world_record") throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同。");
                if (args.Items is not null && request.Name != "world_record") throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同。");
                if (args.Complete is not null && request.Name != "world_record")
                    throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同。");
                if (args.Continuity is not null && request.Name != "world_record")
                    throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同。");
                if (args.Supplies is not null && request.Name != "world_record")
                    throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同。");
                NarrativeContinuities.Validate(args.Continuity);
                string privateText = ActionUnderstanding.NormalizePrivate(args.Private, 1024, "harness_invalid_payload");
                var privateMessages = request.Name == "world_record"
                    ? PrivateStories.Plan(c, args.PrivateMessages, privateText) : null;
                if (combatAgent && (args.Memory is { Length: > 0 } || args.Settled is { Length: > 0 } || args.Companions is not null || args.Items is { Length: > 0 } || args.Supplies is { Length: > 0 }))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_tool_unavailable", "战斗叙事不写探索记忆、物品或补给；实际机械结果由原规则入口保存。");
                string narrative = args.PublicText(request.Name == "world_record");
                // A fight's run may end in a plain line instead of a tool call. When only the turn has moved on, such a line is the
                // model signing off ("交由玩家本人行动"), not the story, and the table never sees it.
                if (request.Name == "narrative_commit" && tells && CombatNarration(c, commandNarration) is { Pending: true } untold &&
                    untold.Records.Where(r => r.Sequence <= (toldThrough ?? r.Sequence) && r.Audience == "public").All(r => r.Kind == "turn"))
                    narrative = "";
                narrative = EchoedWords.Drop(narrative, PartyEngine.Characters(c).Select(p => p.Character.Name), [input, .. (voices ?? []).Select(v => v.Text), .. c.PendingIntents.TakeLast(6).Select(i => i.Text)]);
                bool unsaid = narrative.Length == 0 && privateText.Length == 0 && privateMessages is not { Length: > 0 };
                if (combatAgent && !commandNarration && args.Left?.Contains(c.ActingCharacter.Name) == true && c.Combat is { Status: "active" } going && going.ActiveActorId == actor && fight!.Inputs[0].RunId != executionRunId)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "own_turn", "现在就是他的回合，没有什么要留到以后：照他的话办；只是说给队友听的，talk=true。");
                // Everything said here is for the speaker's own turn, or takes more than an answer: nothing to record yet.
                if (!commandNarration && unsaid && args.Left?.Contains(c.ActingCharacter.Name) == true && !c.PendingIntents.Any(i => i.Id == runId))
                    return HarnessExecutionProtocol.Describe(Finished(ToolOutcome(c, new { version = c.Version, left = args.Left })), version);
                // A yes or no to what a teammate proposed for the party: it stands beside the proposal, and the proposal settles from it.
                if (args.Agree is not null && unsaid && !c.PendingIntents.Any(i => i.Id == runId) && ActionUnderstanding.Asked(c) is { } ask)
                {
                    var proposal = c.PendingIntents.Single(i => i.Id == ask.IntentId);
                    proposal.Voices = [.. proposal.Voices ?? [], new(runId, actor, input), .. voices ?? []];
                    c.Version++; c.StateOnlyVersions.Add(c.Version);
                    return HarnessExecutionProtocol.Describe(Finished(ToolOutcome(c, new { version = c.Version, agree = args.Agree })), version);
                }
                // Said while the last passage was being written, and answered by it: the words join that passage.
                if (late && !combatAgent && unsaid && !c.PendingIntents.Any(i => i.Id == runId) &&
                    c.PendingIntents.Where(i => i is { Published: true, PrivateRoot: false, NarrativeSource: "harness", Narrative.Length: > 0 }).MaxBy(i => i.Version) is { } last)
                {
                    last.Voices = [.. last.Voices ?? [], new(runId, actor, input), .. voices ?? []];
                    c.Version++; c.StateOnlyVersions.Add(c.Version);
                    return HarnessExecutionProtocol.Describe(Finished(ToolOutcome(c, new { version = c.Version, joined = true })), version);
                }
                // The player spoke and nothing has come of it yet: an empty page is no answer.
                if (request.Name == "world_record" && args.Complete != false && !commandNarration && narrative.Length == 0 && privateText.Length == 0 &&
                    privateMessages is not { Length: > 0 } && args.Talk != true && !c.PendingIntents.Any(i => i.Id == runId))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "narrative_required",
                        "玩家这句话还没有得到任何回应，不能用空正文结束：先处理他要做的事，或写出这番言行引出的场面；动不了手就说清楚是什么拦着。");
                if (StrayWords.Find(c, string.Join('\n', (privateMessages ?? []).Select(m => m.Text).Prepend(privateText).Prepend(narrative))) is { } stray)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "narrative_language", $"中文正文里混进了外文「{stray}」，没有保存。换成中文，其余照旧，再交一次。");
                if (privateMessages?.Any(message => narrative.Length > 0 && message.Text.Trim() == narrative.Trim()) == true)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "harness_invalid_payload",
                        "私人消息重复了公共正文；仅交付收件人独有的新增信息，无新增请省略。");
                // The scene was handed over because blows are about to fall: its first words end in initiative or in handing it back.
                if (combatAgent && !aside && request.Name == "world_record" && args.Complete != false && !CombatEngine.InCombat(c) &&
                    CombatAgentSessions.Require(c, combatSessionId!) is { BattleId: null } opened && opened.Inputs[0].RunId == executionRunId && opened.Released is null &&
                    CombatAgentSessions.DelegatableEncounter(c) is not null && !c.PendingRolls.Any(r => r.Status == "pending"))
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "initiative_required",
                        "这一场刚交到你手里，还没叫先攻，不能就这样结束，正文也没有保存。要打 → 先用 actions_propose 选开战候选（运行时遭遇用 encounter_engage）；打不起来 → combat_return 交回剧情主持。");
                if (tells && CombatNarration(c, commandNarration) is { Pending: true } beat &&
                    beat.Records.Any(record => record.Sequence <= (toldThrough ?? record.Sequence) && record.Audience == "public" && record.Kind is not ("initiative" or "scenario" or "turn")) && narrative.Length == 0)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "combat_narration_required",
                        "已经发生的公开动作还没有写，不能用空正文结束。");
                if (combatAgent && !tells && args.EndsTurn == true && args.Complete != false && c.Combat is { Status: "active" } turn && turn.ActiveActorId == actor)
                    return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "turn_not_ended",
                        "玩家说了结束回合，这一回合还没有结束，正文也没有保存：用 actions_propose 选结束回合的候选，做完就结束。");
                var (intent, root) = HarnessRoot(c, runId, input);
                var memoryIds = (offeredMemoryIds ?? []).ToHashSet(StringComparer.Ordinal);
                (narrative, var newcomers) = Named(c, narrative, intent.RootSequence, args.Memory);
                var plan = WorldMemories.Plan(c, args.Memory ?? [], memoryIds,
                    context.KnownScenes.Select(s => s.Id).ToHashSet(), intent.RootSequence, "harness");
                plan = [.. plan, .. newcomers, .. WorldMemories.Settle(c, args.Settled ?? [], plan, "harness")];
                List<StorySupply>? supplies = null;
                var grants = args.Items;
                HarnessContextReads.RejectCatalogProps((args.Items ?? []).Where(i => i is not null).Select(i => (i.ItemId, i.Name))
                    .Concat((args.Supplies ?? []).Where(s => s is not null).Select(s => (s.ItemId, s.Name))),
                    rulesCatalogVersion is null ? null : localRules.Read(rulesCatalogVersion));
                (supplies, grants) = StorySupplies.Plan(c, intent, args.Supplies, grants, memoryIds);
                HarnessItemEvidence.Validate(c, args.Supplies, grants, supplies, memoryIds, plan);
                var inventory = StoryInventory.Plan(c, intent, grants, includeWearables: true,
                    requireSources: true, offeredMemoryIds: memoryIds, supplies: supplies);
                if (args.Companions is not null) plan = Companions.Set(c, args.Companions, plan, intent.RootSequence);
                resolution = CommitNarrative(c, intent, new("narrate", [], Narrative: narrative, Source: "harness"), plan, root, privateText, inventory,
                    // Said aloud: with nothing private beside them the words are the whole table's.
                    privateMessages: args.Talk == true && privateMessages is not { Length: > 0 } ? null : privateMessages);
                if (supplies is { Count: > 0 }) c.StorySupplies = supplies;
                c.HarnessSceneNarration = new(c.SceneId, c.Version);
                if (!combatAgent) { Show(c, narrative, args.Seen, args.Heard, privateMessages); Revealed.Name(c, args.PlaceName); SceneMusic.Feel(c, args.Mood); if (args.Complete != false && args.Talk != true && narrative.Length > 0) ScenePressure.Note(c, args.Pressure, ScenePressure.Settled(intent)); }
                Walk(c, args.Moved);
                if (args.Continuity is not null) intent.Continuity = NarrativeContinuities.Merge(intent.Continuity, args.Continuity);
                if (grants is { Length: > 0 })
                    intent.StoryAcquisitions = (intent.StoryAcquisitions ?? []).Concat(grants)
                        .DistinctBy(item => (item.ItemId, item.Name)).ToArray();
                if (tells) StandardCombatEngine.AcknowledgeNarration(c, toldThrough);
                else if (combatAgent && narrative.Length > 0 && (toldThrough ?? ToldAlong(c, intent)) is { } own) StandardCombatEngine.AcknowledgeNarration(c, own);
                if (!combatAgent) await PrepareExplorationDeathSaves(c);
                result = combatAgent
                    ? ToolOutcome(c, new { version = c.Version, resolution })
                    : ToolOutcome(c, new { version = c.Version, resolution, memory = plan, supplies = HarnessSupplyContext.Read(c) });
                if (request.Name == "world_record" && args.Complete != false)
                    result = result with
                    {
                        Reply = result.Reply with { Stop = true },
                        CompletedNarrative = narrative
                    };
            }
            else if (request.Name == "ask_player")
            {
                var args = HarnessJson.Read<QuestionHarnessArgs>(request.Arguments);
                string question = Text(args.Question, 240, "question");
                result = ToolOutcome(c, new { question }, new("player", runId, question, Table: args.Table));
            }
            else if (request.Name == "skills_list")
            {
                HarnessJson.Read<EmptyHarnessArgs>(request.Arguments);
                result = ToolOutcome(c, frozenProfile.Skills.Select(s => new { s.Id, s.Description }).ToArray());
            }
            else if (request.Name == "skills_read")
            {
                var args = HarnessJson.Read<SkillHarnessArgs>(request.Arguments);
                var skill = frozenProfile.Skills.FirstOrDefault(s => s.Id == args.Id) ?? throw HarnessJson.Conflict("harness_skill_unavailable");
                result = ToolOutcome(c, skill);
            }
            else throw HarnessJson.Conflict("harness_tool_unavailable");
            // In a fight the words are carried out and that is all: the turn is told once, when it has passed.
            // With the last foe down or giving up there is no more of them to carry out here: what is left belongs to that telling.
            if (combatAgent && !tells && (!more || !CombatEngine.InCombat(c)) && HarnessCombatCommands.CarriesOut(request.Name) && resolution is { Status: "resolved" } && result.Wait is null)
                result = Finished(result);
            result = HarnessExecutionProtocol.Describe(result, version);
            HarnessJson.Bound(result);
            // The player's answers to the DM's questions go on record with the action they continue, so the
            // others read what the player actually chose; the questions stay with this seat's run.
            if (write && playerAnswers is { Length: > 0 } && c.PendingIntents.FirstOrDefault(i => i.Id == runId && i.ActorId == actor) is { } asked)
                foreach (var answer in playerAnswers.Skip(asked.Clarifications.Count)) asked.Clarifications.Add(new("", answer));
            if (write && c.PendingIntents.FirstOrDefault(i => i.Id == runId && i.ActorId == actor) is { } spoken)
                spoken.Voices = (spoken.Voices ?? []).Concat(voices ?? []).DistinctBy(v => v.Id).Where(v => !c.PendingIntents.Any(i => i.Id == v.Id || i != spoken && i.Voices?.Any(x => x.Id == v.Id) == true)).ToArray() is { Length: > 0 } others ? others : null;
            if (write) c.Receipts.Add(new(commandId, fingerprint, resolution!, actor, HarnessJson.Element(result)));
            return result;
        }, ct, authority);
    }
    internal Task<bool> RollIsOff(string id, string token, string rollId, CancellationToken ct) =>
        AccessHarness(id, token, false, c => Task.FromResult(c.PendingRolls.Any(r => r.Id == rollId && r.Status == "cancelled")), ct);
    // One vote on one matter: a teammate has put the same journey or rest to the party, and these words only go along with it.
    private static HarnessToolOutcome? Underway(Campaign c, HarnessToolRequest request, string target)
    {
        if (c.PendingIntents.FirstOrDefault(i => i.Status == "pending" && i.ActorId != c.ActingActorId && i.Consent is not null && i.Options.FirstOrDefault()?.Action?.Target == target) is not { } standing) return null;
        string who = PartyEngine.CharacterFor(c, standing.ActorId).Name, what = standing.Options[0].Label;
        return HarnessExecutionProtocol.ArgumentsRejected(c.Version, request.Name, "already_proposed",
            standing.Consent!.Any(v => v.ActorId == c.ActingActorId && v.Answer == "")
                ? $"{who}已经提议「{what}」，正在等大家表态，不另开一次。说话人这是同意：用 world_record 的 agree=true 记下。"
                : $"{who}已经提议「{what}」，说话人也同意过了，还在等别人点头，不另开一次。这句话没有别的事就 world_record talk=true；有别的事只办别的事。");
    }
    private static bool Agreed(PendingIntent? intent) => intent?.Consent?.All(v => v.Answer == "yes") == true;
    private static (PendingIntent Intent, bool Root) HarnessRoot(Campaign c, string runId, string input)
    {
        var existing = c.PendingIntents.FirstOrDefault(i => i.Id == runId);
        if (existing is not null)
        {
            if (existing.ActorId != c.ActingActorId) throw HarnessJson.Conflict("harness_run_conflict");
            return (existing, false);
        }
        var intent = new PendingIntent { Id = runId, ActorId = c.ActingActorId, Text = input,
            RootSequence = c.Version + 1, Status = "harness", Source = "harness" };
        c.PendingIntents.Add(intent); return (intent, true);
    }
    // The round ends here, with nothing to read in the story.
    private static HarnessToolOutcome Finished(HarnessToolOutcome outcome) => outcome with { Reply = outcome.Reply with { Stop = true }, CompletedNarrative = "" };
    private static HarnessWait? WaitFor(Resolution r) => r.Status switch
    {
        "awaiting_roll" => new("roll", r.RollId), "awaiting_confirmation" => new("intent", r.IntentId), _ => null
    };
    // An answered question or a settled roll is told from the state of the day, whatever anyone did since: the next frame shows it.
    // Only a fight that began in between takes a story action's place.
    private bool StillItsStory(Campaign c, string actor, string? combatSessionId, int cursor, int answered) =>
        !ContextualRolls.ChangedFor(c, actor, answered) || (combatSessionId is null
            ? !CombatEngine.InCombat(c) && CombatAgentSessions.Current(c) is null
            : CombatContinuationAllowed(c, combatSessionId, cursor));
    private static HarnessToolOutcome ToolOutcome(Campaign c, object data, HarnessWait? wait = null, string[]? offered = null) =>
        new(c.Version, new(HarnessJson.Serialize(data), Stop: wait is not null), wait, offered);

    public Task<HarnessContinuation> HarnessContinue(string id, string token, string actor, string runId, int cursor,
        HarnessWait? wait, HarnessResumeRequest request, CancellationToken ct, string? recoveryCommand = null, string? recoveryFingerprint = null,
        CombatRunAuthority? authority = null, string? combatSessionId = null, string? executionRunId = null, bool more = false) => AccessHarness(id, token, false, c =>
        {
            HarnessContext(c, actor, c.Version); // whether the wait still stands is judged below, not by what a teammate did a moment ago
            if (combatSessionId is not null || authority is not null) RequireCombatOwner(c, executionRunId, combatSessionId);
            if (wait is null)
            {
                if (request.Text != "") throw HarnessJson.Conflict("stale_version");
                if (c.Version != cursor)
                {
                    var receipt = recoveryCommand is null ? null : store.FindReceipt(c, recoveryCommand);
                    if (receipt?.Fingerprint != "harness:" + recoveryFingerprint || receipt.HarnessOutput is null)
                        throw HarnessJson.Conflict("stale_version");
                }
                return Task.FromResult(new HarnessContinuation(cursor, "")); // replay restores the original tool cursor
            }
            if (wait.Kind == "player")
            {
                if (!StillItsStory(c, actor, combatSessionId, cursor, cursor)) throw HarnessJson.Conflict("stale_version");
                return Task.FromResult(new HarnessContinuation(c.Version, HarnessJson.Serialize(new { playerAnswer = Text(request.Text, 1000, "text") })));
            }
            if (request.Text != "") throw new GameException("invalid_input", "确认结果续接不能携带额外指令。");
            Resolution? result;
            if (wait.Kind == "roll")
            {
                var roll = c.PendingRolls.FirstOrDefault(r => r.Id == wait.Id && r.ActorId == actor && r.IntentId == runId)
                    ?? throw HarnessJson.Conflict("roll_unavailable");
                if (roll.Status == "pending") throw HarnessJson.Conflict("harness_waiting_consent");
                // Given up, or off because the need for it is gone: the action it belonged to ends here, whatever has happened since.
                if (roll.Status == "cancelled") return Task.FromResult(new HarnessContinuation(c.Version, "", Cancelled: true));
                result = roll.Result;
            }
            else if (wait.Kind == "intent")
            {
                var intent = c.PendingIntents.FirstOrDefault(i => i.Id == wait.Id && i.Id == runId && i.ActorId == actor)
                    ?? throw HarnessJson.Conflict("intent_unavailable");
                if (intent.Status == "pending") throw HarnessJson.Conflict("harness_waiting_consent");
                result = intent.Result;
            }
            else throw HarnessJson.Conflict("harness_invalid_wait");
            if (result is null) throw HarnessJson.Conflict("harness_result_unknown");
            var answered = c.Events.LastOrDefault(e => e.Resolution is { } r && r.IntentId == runId);
            if (!StillItsStory(c, actor, combatSessionId, cursor, answered?.Sequence ?? cursor)) throw HarnessJson.Conflict("stale_version");
            // The host reads what a fight did from the state it is given with the turn; the records themselves, with the pictures the page plays
            // them back from, are many times what a run may hold once a band of foes has moved first.
            return Task.FromResult(new HarnessContinuation(c.Version, HarnessJson.Serialize(new { confirmedResult = CombatVisibility.ForViewer(c, result, publicOnly: true) with { CombatLog = null } }),
                WaitFor(result), result.Status == "cancelled", Settled: result.Status == "resolved" && (!more || !CombatEngine.InCombat(c)) && combatSessionId is not null &&
                    CombatAgentSessions.Require(c, combatSessionId) is var fight && !Tells(c, fight, fight.Inputs.Single(i => i.RunId == executionRunId && i.ActorId == actor))));
        }, ct, authority);
}

public sealed record EmptyHarnessArgs;
// Agreed: teammates (by name, from the table's words) who said they come along; a party move does not ask them again.
// Before: what the whole table reads first when the step calls for dice or starts a fight.
// Unseen: the party strikes before anyone there has noticed it; Asleep: those of them who sleep;
// Surprised: those the adventure has taken unawares outright; Afflicted: those in a condition already.
// Drawn: the weapon the player said they take in hand as the fight starts.
// PlaceName: what the players read as the name of the place a travel candidate leads to, when they have none for it.
public sealed record ProposeHarnessArgs(string CandidateId, string[]? Agreed = null, [property: System.Text.Json.Serialization.JsonConverter(typeof(StoryTextConverter))] string? Before = null, string? PlaceName = null, bool? Unseen = null, string[]? Asleep = null,
    string[]? Surprised = null, CombatAffliction[]? Afflicted = null, string? Drawn = null, HarnessMoved[]? Moved = null);
public sealed record SkillHarnessArgs(string Id);
public sealed record QuestionHarnessArgs(string Question, bool Table = false);
// Near: "fire", "entrance" and the names of those within a square. Feet: from whoever speaks.
public sealed record HarnessStanding(string Who, string[] Near, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Feet = null);
public sealed record HarnessMoved([property: System.Text.Json.Serialization.JsonConverter(typeof(NamesConverter))] string[] Who, string To);
public sealed record NarrativeHarnessArgs([property: System.Text.Json.Serialization.JsonConverter(typeof(StoryTextConverter))] string Narrative,
    // v63 battle narration has no memory field; null there means none.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WorldMemoryProposal[]? Memory = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Private = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StoryItemGrant[]? Items = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Complete = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NarrativeContinuityEntry[]? Continuity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StorySupplyProposal[]? Supplies = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Paragraphs = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PrivateMessageRequest[]? PrivateMessages = null,
    // Records this step closed, by id, and everyone who goes with the party from now on (Companions).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Settled = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Companions = null,
    // Of the adventure, by id or whole name: who stands before the party in this passage, and whom, what foes and which places it tells of by name.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Seen = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Heard = null,
    // In a fight: the player's words end their turn.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? EndsTurn = null,
    // Of the table (HarnessTable), by name: whose words want a round of their own, and whose question this answers.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Left = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Answered = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Agree = null,
    // The words were for a teammate: they stand by themselves, and nobody else has anything to say to them.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Talk = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PlaceName = null,
    // Whether somebody presses the party here, and whether this round moved it on (ScenePressure).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Pressure = null,
    // How the scene feels now, for the music (SceneMusic).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Mood = null,
    // Who the passage has walking to another spot of the room (GameService.Walk).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessMoved[]? Moved = null)
{
    // A person of this place whom the party knows only by an alias is written by that alias, whatever slipped out: the
    // host is told the true name, and the story is where it must not appear before the adventure lets it out.
    public NarrativeHarnessArgs Disguised(Domain.Campaign c)
    {
        // So is a place whose title nobody has heard, unless this very passage tells it (heard) or gives the place that name.
        var hidden = ContentRuntime.World(c).Npcs.Where(n => n.SceneId == c.SceneId && n.KnownAs is not null).ToArray();
        var veil = Revealed.Veil(c, [.. Heard ?? [], .. PlaceName is { } given ? new[] { given } : []]);
        string Told(string text) => veil(hidden.Aggregate(text, (t, n) => t?.Replace(n.Name, n.KnownAs, StringComparison.Ordinal)!));
        return this with
        {
            Narrative = Told(Narrative), Private = Private is null ? null : Told(Private), Paragraphs = Paragraphs?.Select(Told).ToArray(),
            Memory = Memory?.Select(m => m is null ? m! : m with { Name = Told(m.Name), Summary = Told(m.Summary) }).ToArray(),
            Continuity = Continuity?.Select(e => e is null ? e! : e with { Text = Told(e.Text) }).ToArray(),
            PrivateMessages = PrivateMessages?.Select(m => m is null ? m! : m with { Text = Told(m.Text) }).ToArray()
        };
    }
    public string PublicText(bool worldRecord = true)
    {
        // Older runs wrote their narration as paragraphs; no tool offers that any more, and only their saves are read this way.
        if (Paragraphs is null || Narrative is { Length: > 0 }) return worldRecord && Narrative is not null && Narrative.Trim().Length == 0
            ? "" : WorldMemories.Text(Narrative is null ? null : WorldMemories.Breaks(Narrative), 4096, multiline: true);
        if (!worldRecord || Paragraphs.Length > 20) throw new GameException("harness_invalid_payload", "段落与正文只能采用一种表示。");
        return Paragraphs.Length == 0 ? "" : WorldMemories.Text(string.Join("\n\n", Paragraphs.Select(p => WorldMemories.Text(p, 4096, multiline: true))), 4096, multiline: true);
    }
}
public sealed record HarnessWorldRouteQuery(int Offset = 0, int Limit = 8);
