using System.Security.Cryptography;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService(
    CampaignStore store, RulesEngine rules, CombatEngine combat, CharacterEngine characters, CharacterPlayEngine characterPlay, GrowthEngine growth, RulingEngine rulings, SceneArtCatalog sceneArt, NpcPortraitCatalog npcPortraits, SceneReferences references,
    IIntentInterpreter interpreter, INarrator narrator, ILogger<GameService> logger, IConfiguration configuration, ProviderBudget budget, IMapImageGenerator imageGenerator, MapCatalog mapCatalog, HarnessWorkspaceCatalog workspaces, LocalRulesCatalog localRules, AdventureLibrary adventureLibrary, PortraitCatalog portraitCatalog, HarnessRunStore historyRuns, PrivateStoryRetellings retellings)
{
    private TimeSpan TextDeadline => RuntimeSettings.Seconds(configuration, "TextAi:TimeoutSeconds");

    // Campaigns whose host plays a character, made directly by the regression suite. Players and rooms
    // come only through accounts (AccountEndpoints, RoomService); no HTTP route creates these.
    public CreatedCampaign Create(CreateCampaignRequest request) => CreateCore(request);

    private CreatedCampaign CreateCore(CreateCampaignRequest request, HarnessProfile? harness = null, bool initialSetup = false, string? ownerUserId = null)
    {
        var name = Text(request.Name, 80, "name");
        bool hostOnly = request.Build is null && request.Creation is null && request.CharacterName == ""
            && request.TemplateId == CharacterEngine.Fighter;
        var character = hostOnly ? null : CharacterEngine.CreateComplete(Text(request.CharacterName, 40, "characterName"), request.TemplateId, request.Creation, request.Build);
        if (request.Adventure is not null) request = request with { Adventure = localRules.WithMonsters(request.Adventure) };
        if (request.Adventure is not null) ContentValidator.Validate(request.Adventure);
        if (request.Prompts is not null) ValidatePrompts(request.Prompts);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var campaign = new Campaign
        {
            Id = Guid.NewGuid().ToString(), Name = name, OwnerUserId = ownerUserId,
            TokenHash = JsonFiles.Hash(token), Character = character, HostOnlySeat = hostOnly,
            Adventure = request.Adventure, Harness = harness, InitialAdventureSetup = initialSetup,
            HostReview = hostOnly ? null : new(1, "approved", Reason: "主持创建并采用此角色。", ReviewedBy: PartyEngine.HostId, ReviewedAt: DateTimeOffset.UtcNow, Source: "host_creation")
        };
        if (request.Prompts is not null) SavePrompts(campaign, request.Prompts);
        if (request.StartImmediately) Activate(campaign);
        var scene = Adventure.Current(campaign);
        campaign.Events.Add(new(Guid.NewGuid().ToString(), 1, campaign.ContentActivated ? "arrival" : "content.draft", campaign.ContentActivated ? scene.Arrival : ContentView(campaign).Message,
            "", "authored", DateTimeOffset.UtcNow, null));
        var snapshot = Snapshot(campaign);
        store.Create(campaign);
        return new(token, snapshot);
    }

    public Task<CampaignSnapshot> Get(string id, string token, CancellationToken cancellationToken = default) =>
        store.Access(id, token, false, c =>
        {
            Seated(c);
            return Task.FromResult(Snapshot(c));
        }, cancellationToken);

    // Every seat with a character is at the table while its page reads, the owner's own character included.
    private void Seated(Campaign c)
    {
        if (c.ActingActorId.Length > 0 && PartyEngine.HasCharacter(c) && SeatPresence.Saw(c.Id, c.ActingActorId)) { WantGround(c); PrepareNextDoor(c); }
    }

    // Answers as soon as anything in the campaign changes after `seen`, or after the timeout.
    public async Task<CampaignChange> WaitForChange(string id, string token, long seen, CancellationToken ct)
    {
        id = await store.Access(id, token, false, c => { Seated(c); return Task.FromResult(c.Id); }, ct);
        return new(await CampaignChanges.Wait(id, seen, TimeSpan.FromSeconds(25), ct));
    }

    public Task<string> SceneArtImage(string id, string token, string artId, string contentHash, CancellationToken ct) =>
        store.Access(id, token, false, c => Task.FromResult(sceneArt.Image(artId, contentHash)), ct);
    public Task<string> NpcPortraitImage(string id, string token, string artId, string contentHash, CancellationToken ct) =>
        store.Access(id, token, false, c => Task.FromResult(npcPortraits.Image(artId, contentHash)), ct);

    public Task<ReferenceImage[]> References(string id, string token, CancellationToken ct) =>
        store.Access(id, token, false, c => { PartyEngine.RequireHost(c); return Task.FromResult(references.List(c.Id)); }, ct);

    public async Task<ReferenceImage> UploadReference(string id, string token, string name, Stream input, CancellationToken ct)
    {
        var campaignId = await store.Access(id, token, false, c => { PartyEngine.RequireHost(c); RequireActive(c); return Task.FromResult(c.Id); }, ct);
        // A slow upload does not keep the gameplay transaction locked.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > PngGuard.MaximumBytes)
                throw new GameException("reference_too_large", "参考图最大 10 MiB。", 413);
            buffer.Write(chunk, 0, read);
        }
        return await store.Access(campaignId, token, false, c =>
        {
            PartyEngine.RequireHost(c); RequireActive(c);
            return Task.FromResult(references.Register(c.Id, name, buffer.ToArray()));
        }, ct);
    }

    public Task<GameEvent[]> Events(string id, string token, int after, int limit, CancellationToken cancellationToken)
    {
        if (after < 0 || limit is < 1 or > 200) throw new GameException("invalid_pagination", "after >= 0，limit 在 1..200 之间。");
        return store.Access(id, token, false, c =>
        {
            // Legacy array endpoint has no explicit nextAfter; scan past private events so an
            // empty visible slice cannot strand old readers before later public records.
            var visible = new List<GameEvent>();
            while (after < c.Version && visible.Count < limit)
            {
                var page = store.ReadEvents(c, after, limit - visible.Count);
                if (page.Length == 0) break;
                visible.AddRange(page.Where(e => ActionUnderstanding.VisibleTo(c, e)).Select(e => ActionUnderstanding.ForViewer(c, e)));
                after = page[^1].Sequence;
            }
            return Task.FromResult(visible.ToArray());
        }, cancellationToken);
    }

    public Task<ActionResponse> Act(string id, string token, ActionRequest request, CancellationToken cancellationToken = default)
        => ActCore(id, token, request, false, cancellationToken);

    public Task<ActionResponse> ProposeAction(string id, string token, ActionRequest request, CancellationToken cancellationToken = default)
        => ActCore(id, token, request, true, cancellationToken);

    private Task<ActionResponse> ActCore(string id, string token, ActionRequest request, bool deferRoll, CancellationToken cancellationToken)
    {
        Validate(request);
        return store.Access(id, token, true, async campaign =>
        {
            var fingerprint = JsonFiles.Hash((deferRoll ? "actions.propose:" : "") + JsonSerializer.Serialize(request, JsonFiles.Options));
            var receipt = store.FindReceipt(campaign, request.RequestId);
            if (receipt is not null)
            {
                if (receipt.Fingerprint != fingerprint)
                    throw new GameException("idempotency_conflict", "行动 ID 已被另一份请求使用。", 409);
                return new ActionResponse(Snapshot(campaign), ActionUnderstanding.ForViewer(campaign, receipt.Resolution), true);
            }
            if (campaign.Version != request.ExpectedVersion)
                throw new GameException("stale_version", "状态已更新，请刷新后重新选择行动。", 409);
            RequireActive(campaign);
            CharacterReviews.RequireApproved(campaign);
            GameLifecycle.RequireAction(campaign);
            if (!ContentRuntime.Ready(campaign)) throw new GameException("content_required", "请先导入并启用剧本与提示词包。", 409);

            if (request.Kind == "travel" && campaign.Opening is { PublicSequence: 0 })
                throw new GameException("opening_required", "请先完成入场开场，再离开初始地点。", 409);
            PartyRest.RequirePlayerAction(request.Kind);
            // Moving to another place is the whole party's: the AI host takes it from the story, or the DM seat.
            if (request.Kind == "travel" && !PartyEngine.IsHost(campaign)) throw new GameException("travel_host_required", "前往别处由主持安排：在剧情里说出想去哪里。", 409);
            if (request.Kind == "natural") RequireLegacyInput(campaign);
            ContextualRolls.RequireNoPending(campaign);
            // After acquiring the transaction, disconnects must not interrupt a rolled action.
            // All provider calls have server-owned deadlines; the result and receipt commit together.
            Intent? intent;
            var promptCalls = new List<PromptCallTrace>();
            var systemAction = CombatEngine.Kinds.Contains(request.Kind) || (CharacterEngine.Kinds.Contains(request.Kind) || GrowthEngine.Kinds.Contains(request.Kind)) || CombatEngine.Restricted(campaign);
            if (request.Kind == "natural" && (systemAction || campaign.OfflineTrial)) intent = null;
            else if (request.Kind == "natural")
            {
                using var timeout = new CancellationTokenSource(TextDeadline);
                try
                {
                    intent = await interpreter.Interpret(request.Text, Adventure.Choices(campaign), timeout.Token, campaign.Id, campaign.Prompts).WaitAsync(timeout.Token);
                    if (intent is not null && !Adventure.Choices(campaign).Any(a => a.Kind == intent.Kind && a.Target == intent.Target))
                        intent = null;
                    promptCalls.Add(new("intent", Binding(campaign.Prompts)!, intent is null ? "no_match" : "matched"));
                }
                catch (Exception ex)
                {
                    promptCalls.Add(new("intent", Binding(campaign.Prompts)!, "unavailable"));
                    logger.LogWarning("Intent interpretation unavailable ({ErrorType})", ex.GetType().Name);
                    intent = null;
                }
            }
            else
            {
                if (!Adventure.PlayerChoices(campaign).Any(a => a.Kind == request.Kind && a.Target == request.Target))
                    throw new GameException("action_unavailable", "当前场景不能执行此行动。", 409);
                intent = new(request.Kind, request.Target);
            }

            // New standard-mode rolls always use the consent lifecycle, including callers of
            // the historical direct action endpoint. Existing nonlethal receipts stay unchanged.
            bool standardConsent = intent is not null && StandardCombatEngine.RollDescription(campaign, intent) is not null;
            // A Luck Point is spent before the dice; the rest only if the roll fails (RollAids).
            if (request.Use is { Length: > 0 } && intent is not null && !standardConsent && StandardCombatEngine.AidedTest(campaign, intent) is { } test)
            {
                var offered = RollAids.Offered(campaign, campaign.ActingCharacter, test.Test, test.HasDc);
                var use = request.Use.Where(u => offered.Any(o => o.Id == u)).Distinct().ToArray();
                RollAids.Begin(campaign, campaign.ActingActorId, use, offered);
                campaign.RollUse = use;
            }
            Resolution resolution;
            try { resolution = await PrepareAction(campaign, request, intent, deferRoll || standardConsent, systemAction, promptCalls); }
            finally { campaign.RollUse = []; }
            campaign.Receipts.Add(new(request.RequestId, fingerprint, resolution, campaign.ActingActorId));
            return new ActionResponse(Snapshot(campaign), ActionUnderstanding.ForViewer(campaign, resolution), false);
        }, cancellationToken);
    }

    private async Task<Resolution> PrepareAction(Campaign campaign, ActionRequest request, Intent? intent, bool deferRoll, bool systemAction,
        List<PromptCallTrace> promptCalls, string intentId = "", int namingVersion = NpcNames.Version, bool useCurrentBoardMap = true)
    {
        if (intent is not null) PartyRest.RequirePlayerAction(intent.Kind);
        systemAction |= intent is not null && (CombatEngine.Kinds.Contains(intent.Kind) || CharacterEngine.Kinds.Contains(intent.Kind) || GrowthEngine.Kinds.Contains(intent.Kind));
        PrepareBoardCombat(campaign, intent, useCurrentBoardMap);
        if (deferRoll && intent is not null && ContextualRolls.Describe(campaign, intent) is { } description)
        {
            var choices = Adventure.Choices(campaign);
            var choice = ActionInformation.Build(campaign, choices).First(a => a.Kind == intent.Kind && a.Target == intent.Target);
            string label = Revealed.RollLabel(campaign, choice);
            var roll = new PendingRoll { Id = Guid.NewGuid().ToString(), ActorId = campaign.ActingActorId,
                Label = label, Description = description, Target = choice.Details!.TargetLabel, Cost = choice.Details.Cost, Version = campaign.Version + 1,
                Action = request, Intent = intent, PromptCalls = promptCalls.ToArray(), IntentId = intentId,
                NpcNamingVersion = intent.Kind == "combat.start" && namingVersion >= NpcNames.Version ? NpcNames.Version : 0,
                UseCurrentBoardMap = intent.Kind == "combat.start" && useCurrentBoardMap };
            if (intent.Kind == "combat.start")
            {
                foreach (var (actor, _) in PartyEngine.Characters(campaign).Where(p => !GameLifecycle.Dead(campaign, p.Id))) ContextualRolls.RequireNoPending(campaign, actor);
                roll = new PendingRoll { Id = roll.Id, ActorId = roll.ActorId, Label = roll.Label, Description = roll.Description, Target = roll.Target, Cost = roll.Cost,
                    Version = roll.Version, Action = roll.Action, Intent = roll.Intent, PromptCalls = roll.PromptCalls, GroupId = roll.Id, IntentId = intentId,
                    NpcNamingVersion = roll.NpcNamingVersion, UseCurrentBoardMap = roll.UseCurrentBoardMap };
                // Only the teammates at the table are asked; one away goes along (ContextualRolls.AwaitingTeammates).
                foreach (var (actor, _) in PartyEngine.Characters(campaign).Where(x => x.Id != campaign.ActingActorId && !GameLifecycle.Dead(campaign, x.Id) &&
                    SeatPresence.Online(campaign.Id, x.Id)))
                    campaign.PendingRolls.Add(new PendingRoll { Id = Guid.NewGuid().ToString(), ActorId = actor, Label = label,
                        Description = description, Target = roll.Target, Cost = roll.Cost, Version = roll.Version, GroupId = roll.Id });
            }
            campaign.PendingRolls.Add(roll);
            var waiting = new Resolution("awaiting_roll", "roll.request", "等待投掷：" + label + "。尚未掷骰或结算消耗。", null, [], RollId: roll.Id, IntentId: intentId);
            campaign.Version++;
            var scene = Adventure.Current(campaign);
            var origin = new ActionOrigin(request.Text, label, request.Kind, intent.Target, campaign.ActingCharacter.Name,
                scene.Id, scene.Title, [], campaign.ElapsedSeconds, campaign.ElapsedSeconds,
                campaign.PendingIntents.FirstOrDefault(i => i.Id == intentId)?.Clarifications.ToArray());
            campaign.Events.Add(new(Guid.NewGuid().ToString(), campaign.Version, waiting.Kind, waiting.Summary, "", "system", DateTimeOffset.UtcNow,
                waiting, campaign.ActingActorId, promptCalls.ToArray(), origin));
            ActionUnderstanding.Complete(campaign, waiting, origin);
            return waiting;
        }
        return await ExecuteAction(campaign, request, intent, systemAction, promptCalls, intentId: intentId,
            namingVersion: namingVersion, useCurrentBoardMap: useCurrentBoardMap);
    }

    private async Task<Resolution> ExecuteAction(Campaign campaign, ActionRequest request, Intent? intent, bool systemAction,
        List<PromptCallTrace> promptCalls, string rollId = "", string intentId = "", int namingVersion = NpcNames.Version, bool useCurrentBoardMap = true)
    {
        if (intent is not null) PartyRest.RequirePlayerAction(intent.Kind);
        if (intent?.Kind == "travel") await ClearToLeave(campaign);
        var beforeCharacters = ActivityRecords.Capture(campaign);
        long originTime = campaign.ElapsedSeconds;
        var originScene = Adventure.Current(campaign);
        string originName = campaign.ActingCharacter.Name;
        string originLabel = request.Kind == "natural" || intent is null ? "自由行动" : intent.Kind == "combat.start" ? Revealed.RollLabel(campaign, new(intent.Kind, intent.Target, intent.Kind)) : Adventure.PlayerChoices(campaign).FirstOrDefault(a => a.Kind == intent.Kind && a.Target == intent.Target)?.Label ?? intent.Kind;
        PrepareBoardCombat(campaign, intent, useCurrentBoardMap);
        var resolution = intent is null ? Adjudicate(campaign, request.Text) : GrowthEngine.Kinds.Contains(intent.Kind)
            ? growth.Resolve(campaign, intent.Kind, intent.Target) : CharacterEngine.Kinds.Contains(intent.Kind)
            ? characters.Resolve(campaign, intent.Kind, intent.Target) : CombatEngine.Kinds.Contains(intent.Kind)
            ? combat.Resolve(campaign, intent.Kind, intent.Target) : Revivals.Kinds.Contains(intent.Kind)
            ? Revivals.Resolve(campaign, intent.Kind, intent.Target) : ContentRuntime.IsContentKind(intent.Kind)
            ? ContentRuntime.Resolve(campaign, intent.Kind, intent.Target, rules) : Resolve(campaign, intent);
        if (intent?.Kind == "combat.move" && request.Kind == "combat.move" && intentId == "") StandardCombatEngine.AcknowledgeWalk(campaign, resolution);
        if (rollId != "") resolution = resolution with { RollId = rollId };
        if (intentId != "") resolution = resolution with { IntentId = intentId };
        GrowthEngine.AfterAction(campaign, resolution);
        resolution = ExperienceAwards.Settle(campaign, resolution);
        if (resolution.Status == "resolved")
            foreach (var (actor, ch) in PartyEngine.Characters(campaign).ToArray())
                if (resolution.Kind is "travel" or "combat.start" || actor == campaign.ActingActorId && resolution.Kind is not ("rest.hit_die" or "rest.arcane" or "rest.recover"))
                    PartyEngine.SetCharacter(campaign, actor, ch with { ShortRestDiceAvailable = false,
                        PlayState = ch.PlayState is null ? null : ch.PlayState with {PreparationOpen=actor==campaign.ActingActorId&&resolution.Kind=="rest.long"} });
        var linkedIntent = campaign.PendingIntents.FirstOrDefault(i => i.Id == intentId);
        var playerContext = IntentContexts.Player(campaign, request.Text + " " + string.Join(" ", linkedIntent?.Clarifications.Select(x => x.Answer) ?? []));
        var context = new NarrativeContext(playerContext.Situation, campaign.ActingCharacter.Name,
            resolution.Summary, playerContext.RecentActions.Select(e => e.Result).ToArray(), PlayerContext: playerContext);
        Narrative narrative;
        if (campaign.Harness is not null) narrative = new("", "harness");
        else if (campaign.OfflineTrial) narrative = new("", "offline-trial");
        else if (systemAction || !GameLifecycle.CanAct(campaign)) narrative = new("", "system");
        else using (var timeout = new CancellationTokenSource(TextDeadline))
        {
            try { narrative = await narrator.Narrate(context, timeout.Token, campaign.Id, campaign.Prompts).WaitAsync(timeout.Token); }
            catch (ProviderQuotaException)
            {
                narrative = new("文本调用额度已用尽；服务端规则结果已保存。额度恢复前可继续使用按钮行动。", "quota");
            }
            catch (Exception ex)
            {
                logger.LogWarning("Narration unavailable ({ErrorType})", ex.GetType().Name);
                narrative = new("叙事服务暂时不可用；请以规则结果为准，冒险进度已保留。", "fallback");
            }
        }
        if (!systemAction && !campaign.OfflineTrial && campaign.Harness is null) promptCalls.Add(new("narration", Binding(campaign.Prompts)!, narrative.Source));
        campaign.Version++;
        if (intentId.Length == 0 && rollId.Length == 0 && request.Text.Length == 0 &&
            request.Kind == "equipment.equip" && resolution.Status == "resolved")
        {
            campaign.StateOnlyVersions.Add(campaign.Version);
            return resolution;
        }
        ActivityRecords.Link(campaign, resolution);
        var origin = new ActionOrigin(request.Text, originLabel, request.Kind, intent?.Target ?? request.Target, originName,
            originScene.Id, originScene.Title, ActivityRecords.Changes(beforeCharacters, campaign), originTime, campaign.ElapsedSeconds, linkedIntent?.Clarifications.ToArray());
        campaign.Events.Add(new(Guid.NewGuid().ToString(), campaign.Version, resolution.Kind,
            resolution.Summary, narrative.Text, narrative.Source, DateTimeOffset.UtcNow, resolution, campaign.ActingActorId, promptCalls.ToArray(), origin));
        if (rollId != "")
        {
            var roll = campaign.PendingRolls.Single(r => r.Id == rollId);
            roll.Result = resolution; roll.ResultOrigin = origin; roll.Narrative = narrative.Text; roll.NarrativeSource = narrative.Source;
        }
        ActionUnderstanding.Complete(campaign, resolution, origin, narrative.Text, narrative.Source);
        // Nothing is chosen in a death save: for an empty seat it is rolled at once, and the fight does not wait on it.
        if (await PrepareAutomaticDeathSave(campaign) is { } asked && asked.ActorId != campaign.ActingActorId && SeatPresence.Known(campaign.Id, asked.ActorId) == false)
        {
            string seat = campaign.ActingActorId;
            try { campaign.ActingActorId = asked.ActorId; await RespondToRollCore(campaign, new(Guid.NewGuid().ToString(), campaign.Version, asked.Id, "roll")); }
            finally { campaign.ActingActorId = seat; }
        }
        return resolution;
    }

    // The place players stand in, the places one step away and the module's marked scenes are queued
    // for painting (never awaited); the snapshot carries the current one only once it is finished.
    private ArtView? SceneArtFor(Campaign campaign, SceneDefinition scene)
    {
        if (scene.Id.Length == 0) return null;
        var current = SceneArt.Describe(scene);
        if (!campaign.Archived && !campaign.OfflineTrial)
            sceneArt.Ensure(campaign.Id, new[] { current }
                .Concat(Adventure.Exits(campaign).Select(e => e.Target)
                    .Concat(campaign.Adventure!.Scenes.Where(s => s.PreGenerate).Select(s => s.Id))
                    .Where(id => id != scene.Id).Distinct().Select(id => SceneArt.Describe(Adventure.ForScene(campaign, id)))));
        return sceneArt.View(current);
    }

    // Every NPC the players can know of is queued for a portrait (never awaited); the world view carries
    // each one only once it is painted.
    private WorldView? WithPortraits(Campaign campaign, WorldView? world)
    {
        if (world is null || campaign.Adventure is null) return world;
        // A player sees people as the party knows them; the host's table keeps the whole record.
        if (!PartyEngine.IsHost(campaign)) world = world with { Npcs = Revealed.People(campaign, world.Npcs).Select(n => n.Public()).ToArray() };
        var specs = campaign.Adventure.Npcs.Where(n => world.Npcs.Any(v => v.Id == n.Id)).ToDictionary(n => n.Id, n => Person(campaign, n));
        if (!campaign.Archived && !campaign.OfflineTrial) npcPortraits.Ensure(campaign.Id, specs.Values);
        return world with { Npcs = world.Npcs.Select(n => specs.TryGetValue(n.Id, out var spec) ? n with { Portrait = npcPortraits.View(spec) } : n).ToArray(), Faces = Faces(campaign) };
    }

    // A foe who talks, or stands on the map, before (or without) a fight has a face too, and so has whoever the host brought in. Only names the table has read speaking,
    // was shown or sees on the board are looked up, so nobody learns from it who else is about.
    private const int HeardEvents = 200;
    private FaceView[]? Faces(Campaign campaign)
    {
        var met = campaign.Events.TakeLast(HeardEvents).Where(e => !e.HostOnly && e.ReviewActorId.Length == 0).SelectMany(e => StoryBlocks.Speech(e.Narrative)).Select(s => s.Speaker)
            .Concat((campaign.Board?.Entities ?? []).Where(e => e.ActorId.Length == 0 && e.Appearance.Visibility == "player" && campaign.Combat?.Units.Any(u => u.BoardEntityId == e.Id && StandardCombatEngine.LurksFrom(u, campaign.ActingActorId)) != true).Select(e => e.Appearance.Name)).ToHashSet(StringComparer.Ordinal);
        // Only fights somebody was met of have given names.
        var faces = Encounters(campaign).Where(e => campaign.GivenNames?.Any(g => g.EncounterId == e.Id) == true || e.Enemies.Any(foe => foe.Kind is not null))
            .SelectMany(e => e.Enemies.Where(foe => foe.NpcId is null).Select(foe => (Name: NpcNames.InstanceName(campaign, e, foe), Foe: foe, In: e)))
            .Where(v => met.Contains(v.Name) || Revealed.Shown(campaign, v.In)).DistinctBy(v => v.Name)
            .Select(v => Face(campaign, v.In, v.Foe) is { } face ? new FaceView(v.Name, face, NpcNames.Kind(campaign, v.Foe)) : null).OfType<FaceView>();
        // Whoever the host brought in is painted once they have spoken, and keeps the face in the journal after that.
        var others = NpcNames.Taken(campaign);
        var brought = WorldMemories.Read(campaign, kind: "npc", limit: WorldMemories.SnapshotLimit).Entries.Where(e => e.Named && !others.Contains(e.Name))
            .Select(e => (e.Name, Spec: NpcPortraits.DescribeRecorded(campaign.Id, e))).ToArray();
        if (!campaign.Archived && !campaign.OfflineTrial) npcPortraits.Ensure(campaign.Id, brought.Where(p => met.Contains(p.Name)).Select(p => p.Spec));
        var all = faces.Concat(brought.Select(p => npcPortraits.View(p.Spec) is { } face ? new FaceView(p.Name, face) : null).OfType<FaceView>()).ToArray();
        return all.Length == 0 ? null : all;
    }
    // Foes the host brought in share the picture of their kind; a name given in the room is not part of how one looks.
    // Several of one kind in a fight take turns at that kind's faces, so that two side by side are told apart by sight.
    // Somebody of the adventure's own has one face, met as a person or in a fight: whichever of the two is painted, and only
    // where neither is, the person's is asked for.
    private ArtSpecification Person(Campaign campaign, ContentNpc npc)
    {
        var own = NpcPortraits.Describe(npc);
        return npcPortraits.View(own) is not null ? own :
            Encounters(campaign).SelectMany(e => e.Enemies).Where(foe => foe.NpcId == npc.Id).Select(foe => NpcPortraits.DescribeEnemy(foe)).FirstOrDefault(s => npcPortraits.View(s) is not null) ?? own;
    }
    private ArtSpecification Likeness(Campaign campaign, ContentEncounter? fight, ContentEnemy foe)
    {
        if (foe.NpcId is { } who && campaign.Adventure!.Npcs.FirstOrDefault(n => n.Id == who) is { } person) return Person(campaign, person);
        bool brought = fight is not null && campaign.RuntimeEncounters?.Any(e => e.Definition.Id == fight.Id) == true;
        ContentEnemy Plain(ContentEnemy e) => brought && e.Kind is { } kind ? e with { Name = kind } : e;
        string own = NpcPortraits.DescribeEnemy(Plain(foe)).Id;
        int alike = fight?.Enemies.TakeWhile(e => e.Id != foe.Id).Count(e => NpcPortraits.DescribeEnemy(Plain(e)).Id == own) ?? 0;
        return NpcPortraits.DescribeEnemy(Plain(foe), alike % NpcPortraits.Faces);
    }
    // Until its own is painted it wears the face its kind already has.
    private ArtView? Face(Campaign campaign, ContentEncounter? fight, ContentEnemy foe) =>
        npcPortraits.View(Likeness(campaign, fight, foe)) ?? (fight is null ? null : npcPortraits.View(Likeness(campaign, fight with { Enemies = [] }, foe)));
    private static IEnumerable<ContentEncounter> Encounters(Campaign campaign) =>
        campaign.Adventure!.Scenes.Select(s => s.Encounter).Concat((campaign.RuntimeEncounters ?? []).Select(e => e.Definition)).OfType<ContentEncounter>();

    // Every kind of enemy the module's encounters (and the DM's) can field is painted ahead once, so a fight opens with
    // faces; the further faces of a kind only for the fight at hand: the one going on, or the one where the party stands.
    private CombatState? WithFoes(Campaign campaign, CombatState? combat)
    {
        if (campaign.Adventure is null) return combat;
        if (!campaign.Archived && !campaign.OfflineTrial)
        {
            string here = campaign.Adventure.Scenes.FirstOrDefault(s => s.Id == campaign.SceneId)?.Encounter?.Id ?? "";
            foreach (var fights in Encounters(campaign).ToLookup(e => e.Id == here || e.Id == combat?.DefinitionId))
                npcPortraits.Ensure(campaign.Id, fights.SelectMany(e => e.Enemies.Select(foe => Likeness(campaign, fights.Key ? e : e with { Enemies = [] }, foe)))
                    .DistinctBy(s => s.Id), first: fights.Key);
        }
        foreach (var unit in combat?.Units.Where(u => u.Team == "enemy") ?? [])
            try
            {
                unit.Portrait = Face(campaign, Encounters(campaign).FirstOrDefault(e => e.Id == combat!.DefinitionId), BoardCombat.EnemyProfile(campaign, unit));
            }
            catch (GameException) { }
        return combat;
    }

    private CampaignSnapshot Snapshot(Campaign campaign)
    {
        // Deterministic additive projection; read-only snapshots never persist a refill.
        foreach(var (actor,ch) in PartyEngine.Characters(campaign,includeRevoked:true).ToArray())
            PartyEngine.SetCharacter(campaign,actor,PlayResources.Ensure(ch));
        var scene = Adventure.Current(campaign);
        var art = SceneArtFor(campaign, scene);
        var choices = campaign.Archived ? [] : Revealed.Actions(campaign);
        var options = StandardCombatEngine.WithOdds(campaign, ActionInformation.Build(campaign, choices));
        choices = choices.Select(a => options.First(o => o.Kind == a.Kind && o.Target == a.Target)).ToArray();
        var map = Revealed.Map(campaign, Adventure.Map(campaign, PartyEngine.IsHost(campaign) && !campaign.Archived && !CombatEngine.InCombat(campaign) ? [.. choices, .. Journeys.Routes(campaign).Select(r => new ActionChoice("travel", r.Target, ""))] : choices));
        (choices, options) = (Revealed.Ways(campaign, choices), Revealed.Ways(campaign, options));
        return new(campaign.Id, campaign.Name, campaign.Ruleset, campaign.Version, campaign.Chapter,
            PartyEngine.HasCharacter(campaign) ? ProjectPortrait(campaign, campaign.ActingActorId, WearableEquipment.Project(campaign, campaign.ActingCharacter)) : null, new(scene.Id, campaign.PlaceNames is null || PartyEngine.IsHost(campaign) ? scene.Title : Revealed.Place(campaign, scene.Id), scene.Summary, true, WorldClock.Minute(campaign), WorldClock.Minute(campaign) is int minute ? WorldClock.Part(minute) : null, WorldClock.Weather(campaign), WorldClock.Ambience(campaign), WorldClock.Day(campaign), SceneMusic.Track(campaign), SceneMusic.Mood(campaign), campaign.Adventure is null || scene.Id.Length == 0 ? null : campaign.PlaceNames is null || PartyEngine.IsHost(campaign) ? Adventure.PlaceName(campaign, scene.Id) : Revealed.Place(campaign, scene.Id)),
            choices, campaign.Events.TakeLast(100).Where(e => ActionUnderstanding.VisibleTo(campaign, e)).Select(e => ActionUnderstanding.ForViewer(campaign, e)).ToArray(), PartyEngine.IsHost(campaign) ? campaign.Facts.ToArray() : [],
            campaign.VisitedScenes.ToArray(), campaign.PendingRulings.Select(r => ActionUnderstanding.ForViewer(campaign, r)).ToArray(), art, map, WithFoes(campaign, CombatVisibility.Project(campaign)), campaign.ElapsedMinutes, WithPortraits(campaign, StoryEngine.Snapshot(campaign)), campaign.ElapsedSeconds, ProjectPortraits(campaign, PartyEngine.Snapshot(campaign)), campaign.Archived, ContentView(campaign), options, RollView(campaign), Revealed.Intent(campaign, ActionUnderstanding.View(campaign)), WorldMemories.View(campaign), campaign.AdventureCorrections.ToArray(), WorldMemories.Paging(campaign), campaign.SharedStories?.TakeLast(100).ToArray(), OpeningView(campaign), campaign.TimelineId, GameLifecycle.View(campaign), CombatFights.View(campaign), Revealed.Ask(campaign, ActionUnderstanding.Asked(campaign)),
            CombatEngine.InCombat(campaign) && PartyEngine.HasCharacter(campaign) && RollAids.Offered(campaign, campaign.ActingCharacter, "ability", true) is { Length: > 0 } aids ? aids : null,
            PartyHand.For(campaign, campaign.ActingActorId) is { Length: > 0 } handed ? handed : null, PartyHand.Helping(campaign) is { Length: > 0 } helping ? helping : null, StoryStores.View(campaign), TableNotes.View(campaign), TableNotes.Taken(campaign));
    }

    private static Resolution Adjudicate(Campaign campaign, string text)
    {
        var id = Guid.NewGuid().ToString();
        const string reason = "行动存在歧义，或超出当前自动规则范围，需要 DM/系统裁定。未掷骰、未消耗资源、未改动角色。";
        campaign.PendingRulings.Add(new(id, text, "pending", reason, campaign.ActingActorId, campaign.SceneId, CombatEngine.InCombat(campaign) ? campaign.Combat!.Id : ""));
        return new("needs_adjudication", "adjudicate", reason, null, [], id);
    }

    private Resolution Resolve(Campaign campaign, Intent intent)
    {
        if (intent.Kind == "observe") return new("resolved", "observe", Adventure.Current(campaign).Summary, null, []);
        if (intent.Kind != "travel") throw new GameException("action_unavailable", "此行动尚未支持。", 409);
        string origin = campaign.SceneId;
        var resolution = Journeys.Walk(campaign, intent.Target);
        var path = resolution.Changes.Select(change => change["scene:".Length..]).ToArray();
        PlaceArrivingParty(campaign, path.Length > 1 ? path[^2] : origin);
        PrepareEncounterMap(campaign);
        return resolution;
    }

    // The engine sets the party down where the route it came by enters the place's map.
    private void PlaceArrivingParty(Campaign campaign, string from)
    {
        campaign.CameFrom = from;
        Companions.Arrived(campaign);
        mapCatalog.Reached(campaign.Id, campaign.SceneId);
        var maps = mapCatalog.List(campaign.Id, true, false, false, campaign.SceneId).Maps
            .Where(m => m.CurrentScene && m.Status == "ready" && m.Published && m.Edition == "player").ToArray();
        var map = maps.FirstOrDefault(m => m.Id == SharedBoard.SelectedMapId(campaign)) ?? maps.FirstOrDefault();
        if (map is null) return;
        // The dead stay where they fell: nobody moves their piece, and it must not hold back the living.
        var members = PartyEngine.Characters(campaign).Where(p => !GameLifecycle.Dead(campaign, p.Id)).ToArray();
        if (members.Length == 0) return;
        if (Standing(campaign, map, 0, 1) is null)
        {
            LiftPieces(campaign, map);
            return;
        }
        // On an overview only the party is shown, wherever it is by now (ShowPieces).
        if (Overview(map)) LiftPieces(campaign, map);
        var footing = Footing(map);
        // Nobody arrives on top of whoever stands or lies here.
        if (footing is not null)
            footing.Taken.UnionWith((campaign.Board?.Entities ?? []).Where(e => members.All(m => m.Id != e.ActorId))
                .Select(e => SharedBoard.PlacementOn(e, map.Id)).Where(p => p is { OnMap: true }).Select(p => footing.At(new(p!.X, p.Y))).OfType<(int, int)>());
        var spawns = members.Select((member, i) =>
        {
            var at = Standing(campaign, map, i, members.Length)!;
            if (footing?.At(at) is { } cell) at = footing.Centre(footing.Take(cell));
            return new BoardSpawn("", "creature", new("player", member.Id), new(member.Character.Name), at.X, at.Y, member.Id);
        }).ToArray();
        SharedBoard.Execute(campaign, map, new(Guid.NewGuid().ToString(), campaign.Version, map.Id, "spawn", Spawns: spawns), narrator: true, controlPlayers: true, arrival: true);
        // Who has gone elsewhere since (a companion left behind) is not here any more.
        var gone = ContentRuntime.World(campaign).Npcs.Where(n => n.SceneId != campaign.SceneId).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        LiftPieces(campaign, map, e => e.Source.Kind == "npc" && gone.Contains(e.Source.Id));
        BackToPosts(campaign);
        ShowPieces(campaign, ContentRuntime.World(campaign).Npcs.Where(n => Companions.With(campaign, n.Id) && n.SceneId == campaign.SceneId)
            .Select(n => (new BoardSource("npc", n.Id), n.PublicName)));
    }

    // Where one of the party stands on this map: on the place's own mark; else where the way they came by enters the picture, or at
    // its middle, when the picture was drawn of this place. A picture that came with the adventure shows more than this place: without
    // a mark nobody knows where they are on it, and nobody is drawn there.
    private BoardPoint? Standing(Campaign c, MapAssetView map, int member, int members) =>
        mapCatalog.PlaceOf(c.Id, map.Id, c.SceneId) is { } spot ? MapExits.Around(spot, member, members)
            : Overview(map) ? null : MapExits.Arrival(Entrance(c, map), member, members);

    // A picture that came with the adventure shows many places at once, walls and all, and says nothing of where one may stand.
    private static bool Overview(MapAssetView map) => map.ImportSource is not null && map.Purpose != "tactical";

    private static void LiftPieces(Campaign c, MapAssetView map, Func<BoardEntity, bool>? which = null)
    {
        if (c.Board is not { } board) return;
        for (int i = 0; i < board.Entities.Count; i++)
            if (which?.Invoke(board.Entities[i]) != false && SharedBoard.PlacementOn(board.Entities[i], map.Id) is { OnMap: true } at) board.Entities[i] = SharedBoard.WithPlacement(board.Entities[i], at with { OnMap = false });
    }

    private static BoardPoint? Entrance(Campaign c, MapAssetView map) => map.Specification?.GenerationBasis?.Exits.FirstOrDefault(e => e.SceneId == c.CameFrom)?.Anchor;

    // A map of this place that was drawn after the party got here has nobody of it yet, nor has whoever joined since: they stand
    // where they came in. Reads show it at once; the next write keeps it.
    private void SettleParty(Campaign c, MapAssetView map)
    {
        if (CombatEngine.InCombat(c) || !map.CurrentScene || map.Status != "ready" || !map.Published || map.Edition != "player") return;
        var members = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).ToArray();
        var spawns = new List<BoardSpawn>();
        for (int i = 0; i < members.Length; i++)
        {
            string id = members[i].Id;
            if (SharedBoard.PlacementOn(c.Board?.Entities.Find(e => e.ActorId == id), map.Id) is not null) continue;
            if (Standing(c, map, i, members.Length) is not { } at) return;
            spawns.Add(new("", "creature", new("player", id), new(members[i].Character.Name), at.X, at.Y, id));
        }
        if (spawns.Count > 0)
            SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "spawn", Spawns: [.. spawns]), narrator: true, controlPlayers: true, arrival: true);
    }

    public static string Text(string? value, int max, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(char.IsControl))
            throw new GameException("invalid_input", $"{field} 不能为空，长度上限为 {max}，且不能含控制字符。");
        return value.Trim();
    }
    private static void Validate(ActionRequest request)
    {
        if (!Guid.TryParseExact(request.RequestId, "D", out _) || request.ExpectedVersion < 1)
            throw new GameException("invalid_input", "需要合法的 requestId 与 expectedVersion。");
        if (request.Kind is not ("observe" or "investigate" or "talk" or "travel" or "natural") && !CombatEngine.Kinds.Contains(request.Kind) && !ContentRuntime.IsContentKind(request.Kind) && !(CharacterEngine.Kinds.Contains(request.Kind) || GrowthEngine.Kinds.Contains(request.Kind)))
            throw new GameException("invalid_action", "未知的行动类型；复杂行动请使用 natural。");
        if (request.Use is { Length: > 4 }) throw new GameException("invalid_input", "一次行动能用的资源太多。");
        if (request.Target is null || request.Text is null || request.Target.Length > 80 || request.Text.Length > 1000 ||
            request.Target.Any(char.IsControl) || request.Text.Any(char.IsControl))
            throw new GameException("invalid_input", "行动内容无效或过长。");
        if (request.Kind == "natural")
        {
            Text(request.Text, 1000, "text");
            if (request.Target.Length != 0) throw new GameException("invalid_input", "自然语言行动不能指定 target。");
        }
        else if (request.Text.Length != 0) throw new GameException("invalid_input", "按钮行动不能携带额外自然语言指令。");
        if (request.Kind is not ("travel" or "combat.move" or "combat.attack" or "combat.cast" or "combat.react" or "combat.stabilize" or "combat.pick_up" or "combat.missile_allocate" or "combat.switch" or "combat.cover" or "rest.short") && !StandardCombatEngine.FeatureKinds.Contains(request.Kind) && !ContentRuntime.IsContentKind(request.Kind) && !(CharacterEngine.Kinds.Contains(request.Kind) || GrowthEngine.Kinds.Contains(request.Kind)) && request.Target.Length != 0)
            throw new GameException("invalid_input", "此行动不能指定 target。");
    }
}
