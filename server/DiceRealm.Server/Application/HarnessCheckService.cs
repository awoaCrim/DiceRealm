using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record HarnessCheckReadArgs(string Scope = "current", int Offset = 0, int Limit = 8);
internal sealed record HarnessSceneCheckRecord(string Id, string IntentId, string Status, SceneCheckSpecification Specification, Resolution? Result);

public sealed record HarnessCheckArgs(string Ability, string Skill, string Mode, string SourceId, string Quote, int? Dc = null, bool Passive = false, string? EncounterId = null, string? Because = null);

// v60: onFailure, what a failed roll does to the actor. The damage is a severity of the XDMG hazard table (the server picks the
// dice by the actor's level), dice the quote itself states, or a fall's feet; never a number the model makes up.
public sealed record HarnessHarmDamage(string Source, string Type, string Dice = "", int Feet = 0);
public sealed record HarnessHarm(HarnessHarmDamage? Damage = null, bool HalfOnSuccess = false, string[]? Conditions = null, int Minutes = 0, int Exhaustion = 0);
public sealed record HarnessCheckV62Args(string Ability, string Skill, string SourceId, string Quote, string Mode = "normal",
    int? Dc = null, bool Passive = false, string? EncounterId = null, string CheckType = "ability", string Reason = "", HarnessHarm? OnFailure = null,
    bool WholeParty = false, string[]? Teammates = null, [property: System.Text.Json.Serialization.JsonConverter(typeof(StoryTextConverter))] string? Before = null, string? Because = null, bool Finds = false)
{
    internal HarnessCheckArgs Check() => new(Ability, Skill, Mode, SourceId, Quote, Dc, Passive, EncounterId, Because);
}

public sealed partial class GameService
{
    // Nobody is asked for dice, and no fight begins, before the whole table has read what happened. What this input has
    // told since its last roll counts; an empty passage is a check kept from the others.
    private static bool Unannounced(Campaign c, string intentId, string? before) => before is null &&
        c.Events.LastOrDefault(e => e.Resolution?.IntentId == intentId && (e.Narrative.Length > 0 || e.Resolution.Check is not null)) is not { Narrative.Length: > 0 };
    private static HarnessToolOutcome BeforeRequired(Campaign c, string tool) => HarnessExecutionProtocol.ArgumentsRejected(c.Version, tool, "before_required",
        "先让全桌看到发生了什么：把 before 写上（看见了什么、谁动了、为什么要掷骰或打起来，停在结果之前），再用同样的参数调用一次。");
    private void Announce(Campaign c, string intentId, string input, string? before, HarnessMoved[]? moved = null)
    {
        if (string.IsNullOrWhiteSpace(before)) return;
        string text = WorldMemories.Text(EchoedWords.Drop(new NarrativeHarnessArgs(before).Disguised(c).Narrative, PartyEngine.Characters(c).Select(p => p.Character.Name), [input]), 1200, multiline: true);
        var (intent, root) = HarnessRoot(c, intentId, input);
        (text, var newcomers) = Named(c, text, intent.RootSequence);
        CommitNarrative(c, intent, new("narrate", [], Narrative: text, Source: "harness"), newcomers, root);
        Show(c, text, null, null);
        Walk(c, moved);
    }

    // The frozen consequence of an onFailure; the quote is the check's own evidence.
    private static SceneHarm Harm(Campaign c, HarnessHarm h, string quote, bool savingThrow)
    {
        RuleDamage? damage = null; var conditions = h.Conditions ?? [];
        if (h.Damage is { } given)
        {
            var d = given with { Type = RuleNames.DamageType(given.Type) };
            if (!Rules.DamageTypes.Contains(d.Type) && d.Source != "falling")
                throw new GameException("invalid_check_harm", $"onFailure.damage.type 不能是「{given.Type}」，只能是：{RuleNames.Listed(Rules.DamageTypes)}。");
            damage = d.Source switch
            {
                "setback" or "deadly" => HarnessDmTools.Severity(c.ActingCharacter.Level, d.Source, d.Type),
                "quoted" when System.Text.RegularExpressions.Regex.Match(d.Dice ?? "", @"^(\d+)d(\d+)(?:\s*\+\s*(\d+))?$") is { Success: true } m &&
                    System.Text.RegularExpressions.Regex.IsMatch(quote.Replace(" ", ""), @"(?<!\d)" + System.Text.RegularExpressions.Regex.Escape(d.Dice!.Replace(" ", "")) + @"(?!\d)") =>
                    new(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0, d.Type),
                // A fall: 1d6 Bludgeoning per 10 feet, at most 20d6, and the creature lands Prone.
                "falling" when d.Feet is >= 10 and <= 500 && d.Feet % 10 == 0 => new(Math.Min(20, d.Feet / 10), 6, 0, "Bludgeoning"),
                _ => throw new GameException("invalid_check_harm", "伤害只能取陷阱速查表的严重度（setback/deadly）、quote原文写明的骰子（quoted）或坠落尺数（falling，10的倍数）。")
            };
            if (d.Source == "falling") conditions = [.. conditions.Where(x => x != "Prone"), "Prone"];
        }
        var harm = new SceneHarm(damage, h.HalfOnSuccess && savingThrow, conditions, h.Minutes, h.Exhaustion);
        if (h.HalfOnSuccess && !savingThrow || !ExplorationHarm.Valid(harm))
            throw new GameException("invalid_check_harm", $"onFailure 不完整：halfOnSuccess 只用于豁免；conditions 最多3个，只能是：{RuleNames.Listed(ExplorationHarm.Conditions)}；倒地以外的状态须给 minutes 1..1440；exhaustion 0..2。");
        return harm;
    }

    private (HarnessToolOutcome Outcome, Resolution Resolution) RequestHarnessCheck(Campaign c, string runId,
        string input, HarnessCheckArgs args, AdventureContext context, string checkType = "ability", string reason = "", HarnessHarm? onFailure = null,
        bool wholeParty = false, string[]? teammates = null, bool finds = false)
    {
        bool savingThrow = checkType == "save";
        args = args with { Skill = RuleNames.Skill(args.Skill) };
        if (reason is null || reason.Length > 500 || reason.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\r')))
            throw new GameException("harness_invalid_payload", "检定裁定依据不能超过500字符或含不允许的控制字符。");
        reason = reason.Trim();
        ContextualRolls.RequireNoPending(c);
        if ((savingThrow ? CombatEngine.InCombat(c) : CombatEngine.Restricted(c)) || ActionUnderstanding.Current(c) is not null)
            throw new GameException("check_context_unavailable", "请先完成当前行动；此入口只用于战斗外的本人检定。", 409);
        if (c.ActingCharacter.Exhaustion >= 6 || !savingThrow && c.ActingCharacter.Conditions.Contains("Unconscious"))
            throw new GameException("check_context_unavailable", "当前角色无法进行主动检定。", 409);
        if (!args.Passive && args.EncounterId is null && args.Dc is null)
            throw new GameException("invalid_ruling_check", "主动检定或豁免必须在投掷前确定DC；没有作者阈值时由AI DM选择DC 5..30并提供reason，不可先投骰再定难度。");
        // Reuse the check/save validator; 10 is validation-only, never a saved DC.
        RulingEngine.ValidateCheck(args.Ability, args.Skill, args.Dc ?? 10, args.Mode, checkType);
        if (args.EncounterId is { } named && WrittenEncounter(c, named)) throw IsWritten();
        var opposition = args.EncounterId is null ? null : RuntimeEncounters.Current(c);
        if (args.EncounterId is not null && (savingThrow || args.Dc is not null || args.Ability != "wisdom" || args.Skill != "Perception" ||
            opposition?.Definition.Id != args.EncounterId || opposition.Concealment is not { Length: > 0 } ||
            args.SourceId != opposition.SourceId || args.Quote != opposition.Quote))
            throw new GameException("check_source_unavailable", "对抗检定必须引用已保存的当前遭遇隐匿记录，不接收模型DC。", 409);
        if (args.Passive && (savingThrow || args.Ability != "wisdom" || args.Skill != "Perception"))
            throw new GameException("invalid_ruling_check", "被动判断只支持 Wisdom (Perception)。");
        string quote = WorldMemories.Text(args.Quote, 800, multiline: true);
        if (onFailure is not null && (args.Passive || args.EncounterId is not null || args.Dc is null))
            throw new GameException("invalid_check_harm", "失败后果只用于有DC的主动检定或豁免。");
        teammates ??= [];
        if ((wholeParty || teammates.Length > 0) && (args.Passive || args.EncounterId is not null || args.Dc is null))
            throw new GameException("invalid_ruling_check", "队友同检只用于有DC的主动检定或豁免。");
        if (wholeParty && teammates.Length > 0)
            throw new GameException("invalid_ruling_check", "wholeParty与teammates只能选一个。");
        RequireTeammates(c, teammates, checkType == "save");
        var harm = onFailure is null ? null : Harm(c, onFailure, quote, savingThrow);
        // What the table has already been told of this place is as good a ground as the script's words, except for numbers of harm.
        bool Told(string words) => HarnessSceneContexts.Build(c, context).PublicEvidence.Any(e => e.Id == args.SourceId && Quotations.Said(e.Summary, words)) ||
            args.SourceId == c.SceneId && c.Events.Any(e => e.Origin?.SceneId == c.SceneId && !e.HostOnly && e.ReviewActorId.Length == 0 && !ActionUnderstanding.PrivateDelivery(e) &&
                (Quotations.Said(e.Narrative, words) || e.Resolution is { Summary: var settled } && Quotations.Said(settled, words)));
        // A quote may skip over words with an ellipsis: every piece of it has to be there.
        string[] pieces = quote.Split(["……", "…", "..."], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool grounded = opposition is not null || HasSceneEvidence(c, context, args.SourceId, quote) || onFailure is null && Told(quote) ||
            pieces.Length > 0 && pieces.All(piece => HasSceneEvidence(c, context, args.SourceId, piece) || onFailure is null && Told(piece));
        if (!grounded) throw new GameException("check_source_unavailable", "quote 要照抄剧本正文或已经讲给玩家的叙事，sourceId 填它的出处（当前地点的 id）。", 409);
        // The DC and the dice are read out of the quoted words only to hold the call to its own evidence: "DC 15" and "2d6+3" are
        // the rules' fixed notation, not words to be understood.
        if (args.Dc is { } threshold)
        {
            bool matchingDc = System.Text.RegularExpressions.Regex.IsMatch(quote,
                @"(?i)(?<![A-Z0-9])DC\s*[:：]?\s*" + threshold.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"(?!\d|\.\d)");
            if (!matchingDc)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(quote, @"(?i)(?<![A-Z0-9])DC\s*[:：]?\s*\d"))
                    throw new GameException("check_source_unavailable", "所引原文已给出DC，须使用对应阈值，不能用裁定理由替换。", 409);
                if (reason.Length == 0)
                    throw new GameException("invalid_ruling_check", "普通场景未预写DC时，由AI DM在投掷前确定难度并提供reason说明判断目标、环境与难度依据，无需人工主持发起。");
            }
        }
        // Publish only distinct numeric targets, not creature identities/counts/positions.
        // Freeze before consent.
        int[]? difficulties = !args.Passive && opposition is not null
            ? EncounterConcealment.Difficulties(c) : null;
        // Failed concealment is automatically discoverable but may not yet have been
        // delivered to this actor. Resolve it through the existing zero-dice observation.
        bool noUncertainOpposition = difficulties is { Length: 0 };
        if (noUncertainOpposition) args = args with { Passive = true };
        var (intent, root) = HarnessRoot(c, runId, input);
        var circumstances = !savingThrow && opposition is null ? HarnessSceneContexts.Build(c, context) : null;
        var specification = new SceneCheckSpecification(c.SceneId, args.Ability, args.Skill, args.Dc, args.Mode, args.SourceId, quote, args.EncounterId,
            Because: args.Mode == "normal" || string.IsNullOrWhiteSpace(args.Because) ? null : WorldMemories.Text(args.Because, 40),
            WaitForNarrative: true, CheckType: checkType, Reason: reason, SingleAttempt: !savingThrow,
            CircumstancesHash: circumstances is not null
                ? HarnessJson.Fingerprint(HarnessJson.Element(new { character = c.ActingCharacter, scene = Adventure.Current(c).Summary,
                    evidence = circumstances.PublicEvidence.Concat(circumstances.DmOnly)
                        .Where(e => e.Id == args.SourceId).Select(e => e.Summary).ToArray() })) : null, DifficultyClasses: difficulties, Harm: harm,
            Finds: finds && !savingThrow && !args.Passive && ContentRuntime.AvailableEncounter(c) is { Hidden: true } waiting ? waiting.Id : null);
        bool SameTask(SceneCheckSpecification check) => check.SceneId == c.SceneId && check.Ability == args.Ability &&
            check.Skill == args.Skill && check.SourceId == args.SourceId && check.Quote == quote && (check.CheckType ?? "ability") == checkType;
        if (specification.SingleAttempt) RequireUnusedSceneCheck(c, specification, args.Passive, runId);
        if (!specification.SingleAttempt && (c.PendingRolls.Any(r => r.IntentId == runId && r.SceneCheck is { } check && SameTask(check)) ||
            intent.PassiveChecks?.Any(SameTask) == true))
            throw new GameException("check_already_requested", "本次行动已有此项判断，请承接结果，不要更换阈值或重新检定。", 409);
        if (args.Passive)
        {
            (intent.PassiveChecks ??= []).Add(specification);
            int modifier = RulesEngine.TestModifier(c.ActingCharacter, "wisdom", "Perception", false);
            int score = RulesEngine.PassivePerception(c.ActingCharacter, args.Mode);
            var check = new DiceCheck("wisdom", "Perception", [], 0, modifier, score, args.Dc ?? 0, args.Dc is { } dc && score >= dc, "passive", HasDc: args.Dc.HasValue);
            if (args.EncounterId is not null) EncounterConcealment.Search(c, args.EncounterId, runId, score, specification.WaitForNarrative,
                specification.SingleAttempt ? "passive" : null);
            var passive = new Resolution("resolved", "check.passive", args.EncounterId is not null
                ? noUncertainOpposition ? "当前对抗无需掷骰；已登记本人可知的观察，等待叙事交付。"
                    : "已完成被动察觉；发现记录仅供本人和主持使用，未掷骰。" : args.Dc.HasValue
                ? "已按当前角色能力完成被动察觉判断；未掷骰。发现与后续反应由DM继续处理。"
                : "已记录当前被动察觉数值；没有已确认的阈值，尚未判定发现与否，未掷骰。", check, [], IntentId: runId);
            RecordIntent(c, intent, passive, root ? "intent.request" : passive.Kind);
            ActionUnderstanding.Complete(c, passive, intent.ResultOrigin);
            return (ToolOutcome(c, new { version = c.Version, resolution = passive }), passive);
        }
        string label = savingThrow ? "行动豁免" : Revealed.Check;
        bool automaticFailure = savingThrow && RulesEngine.AutomaticSaveFailure(c.ActingCharacter, args.Ability);
        string description = savingThrow
            ? $"{args.Ability} 豁免 · {args.Mode}。" + (automaticFailure
                ? "当前状态按规则自动失败，直接保存结果，不需投掷。" : "确认后由服务端投掷。") + (harm is null ? "此步骤不会自动改变角色资源或应用剧情后果。" : "")
            : $"{args.Ability} / {args.Skill} · {args.Mode}。确认后由服务端投掷；不会自动公开发现" + (harm is null ? "或改变角色资源。" : "。");
        if (harm is not null) description += ExplorationHarm.Text(harm);
        var roll = new PendingRoll
        {
            Id = Guid.NewGuid().ToString(), ActorId = c.ActingActorId, IntentId = runId, Version = c.Version + 1,
            Label = label, Description = description +
                (difficulties is not null ? "DC " + string.Join(" / ", difficulties) + "。分别与已保存的对抗阈值比较。"
                    : args.EncounterId is not null ? "服务端将与已保存的对抗记录比较，不公开对方阈值。"
                    : args.Dc is null ? "当前未确认难度，只记录骰点，不预判成功或失败。" : "DC " + args.Dc + "。"),
            SceneCheck = specification
        };
        c.PendingRolls.Add(roll);
        // The same hazard for the rest of the party: each teammate rolls it alone, whenever they confirm.
        var joined = wholeParty || teammates.Length > 0 ? PartyRolls(c, roll, specification, wholeParty ? null : teammates) : [];
        if (automaticFailure)
        {
            // The existing save rules require no dice here. Keep the same persisted result
            // link/deduplication as a confirmed roll, without inventing a consent step.
            var automatic = CompleteSceneCheck(c, roll);
            roll.Status = "resolved";
            roll.Result = automatic;
            RecordIntent(c, intent, automatic, root ? "intent.request" : automatic.Kind);
            ActionUnderstanding.Complete(c, automatic, intent.ResultOrigin);
            return (ToolOutcome(c, new { version = c.Version, resolution = automatic }), automatic);
        }
        var resolution = new Resolution("awaiting_roll", "check.request", $"等待本人确认{label}，尚未产生结果。" +
            (joined.Length > 0 ? $"队友{string.Join("、", joined)}各自投掷同一{label}，结果分别结算。" : ""), null, [], RollId: roll.Id, IntentId: runId);
        RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind);
        ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
        return (ToolOutcome(c, new { version = c.Version, resolution }, WaitFor(resolution)), resolution);
    }

    // Living teammates without a roll of their own waiting; one who cannot make an ability check sits it out.
    // Named teammates must each be able to take the roll now; the whole party skips who cannot.
    private static void RequireTeammates(Campaign c, string[] ids, bool save)
    {
        var party = PartyEngine.Characters(c).Where(p => p.Id != c.ActingActorId && !GameLifecycle.Dead(p.Character)).ToDictionary(p => p.Id, p => p.Character);
        string known = party.Count == 0 ? "当前没有可同检的队友。" : "可选队友：" + string.Join("、", party.Select(p => p.Key + "（" + p.Value.Name + "）")) + "。";
        if (ids.Length != ids.Distinct().Count() || ids.Any(id => !party.ContainsKey(id)))
            throw new GameException("invalid_ruling_check", "teammates须是party里活着的队友actorId，不含当前角色。" + known);
        foreach (var id in ids)
        {
            var ch = party[id];
            if (ContextualRolls.Current(c, id) is not null) throw new GameException("check_context_unavailable", $"{ch.Name}仍有待处理的投掷，不能同时加入此检定。", 409);
            if (ch.Exhaustion >= 6 || !save && ch.Conditions.Contains("Unconscious")) throw new GameException("check_context_unavailable", $"{ch.Name}当前无法进行主动检定。", 409);
        }
    }
    private static string[] PartyRolls(Campaign c, PendingRoll asked, SceneCheckSpecification spec, string[]? only)
    {
        bool save = spec.CheckType == "save"; var named = new List<string>();
        foreach (var (id, ch) in PartyEngine.Characters(c).Where(p => p.Id != c.ActingActorId && (only is null || only.Contains(p.Id))).ToArray())
        {
            if (GameLifecycle.Dead(ch) || ContextualRolls.Current(c, id) is not null || ch.Exhaustion >= 6 || !save && ch.Conditions.Contains("Unconscious")) continue;
            c.PendingRolls.Add(new PendingRoll { Id = Guid.NewGuid().ToString(), ActorId = id, Version = c.Version + 1, Label = asked.Label, Description = asked.Description, SceneCheck = spec, JoinsRollId = asked.Id });
            named.Add(ch.Name);
        }
        return named.ToArray();
    }

    private static object ReadSceneChecks(Campaign c, HarnessCheckReadArgs args)
    {
        var entries = c.PendingRolls.Where(r => r.ActorId == c.ActingActorId && r.SceneCheck?.SceneId == c.SceneId)
            .Select(r => new HarnessSceneCheckRecord(r.Id, r.IntentId, r.Status, r.SceneCheck!, r.Result))
            .Concat(c.PendingIntents.Where(i => i.ActorId == c.ActingActorId).SelectMany(i =>
                (i.PassiveChecks ?? []).Select((s, index) => new HarnessSceneCheckRecord(
                    i.Id, i.Id, "passive", s, i.HarnessSteps?.Count(step => step.Result.Kind == "check.passive") == i.PassiveChecks?.Count
                        ? i.HarnessSteps?.Where(step => step.Result.Kind == "check.passive").ElementAtOrDefault(index)?.Result : null))
                    .Where(r => r.Specification.SceneId == c.SceneId)))
            // A check is told as it was rolled: armor and conditions may have turned the mode that was asked for.
            .Select(r => r.Result?.Check is { } rolled ? r with { Specification = r.Specification with { Mode = rolled.Mode } } : r).ToArray();
        return new { version = c.Version, scope = "scene", actorId = c.ActingActorId, entries = entries.Skip(args.Offset).Take(args.Limit).ToArray(),
            total = entries.Length, nextOffset = args.Offset + args.Limit < entries.Length ? (int?)(args.Offset + args.Limit) : null };
    }

    private static bool SameSceneCheckTask(SceneCheckSpecification first, SceneCheckSpecification second) =>
        first.SceneId == second.SceneId && (first.CheckType ?? "ability") == (second.CheckType ?? "ability") &&
        (first.EncounterId is not null || second.EncounterId is not null
            ? first.EncounterId is not null && first.EncounterId == second.EncounterId
            : first.SourceId == second.SourceId && first.Quote == second.Quote &&
                first.Ability == second.Ability && first.Skill == second.Skill);

    private static void RequireUnusedSceneCheck(Campaign c, SceneCheckSpecification specification, bool passive,
        string intentId, string? confirmingRollId = null)
    {
        // These are persisted authoritative records, not a bounded event/history window.
        // Encounter identity survives a new input, changed phrasing and tactical-map binding.
        // A new input or map is not a changed task. A real character/source change can
        // permit a new attempt, but the DM must explain its relevance in reason. The hash
        // is evidence of change, not a claim that every equipment/condition change matters.
        bool Unchanged(SceneCheckSpecification prior) => specification.EncounterId is not null ||
            prior.CircumstancesHash is null || string.IsNullOrWhiteSpace(specification.Reason) ||
            prior.CircumstancesHash == specification.CircumstancesHash;
        bool active = c.PendingRolls.Any(r => r.Id != confirmingRollId && r.ActorId == c.ActingActorId &&
            r.SceneCheck is { } prior && SameSceneCheckTask(prior, specification) &&
            (r.IntentId == intentId || r.Status == "resolved" && r.Result?.Check is not null && Unchanged(prior)));
        bool repeatedPassive = passive && c.PendingIntents.Any(i => i.ActorId == c.ActingActorId &&
            i.PassiveChecks?.Any(prior => SameSceneCheckTask(prior, specification) && (i.Id == intentId || Unchanged(prior))) == true);
        if (active || repeatedPassive)
            throw new GameException("check_already_requested", "此项判断已有记录。请承接已保存结果，不因换一句输入、阈值或地图重新检定；可用checks_result读取本人场景记录。", 409);
    }

    private Resolution CompleteSceneCheck(Campaign c, PendingRoll roll)
    {
        var spec = roll.SceneCheck!;
        bool savingThrow = spec.CheckType == "save";
        if (c.SceneId != spec.SceneId || (savingThrow ? CombatEngine.InCombat(c) : CombatEngine.Restricted(c)) || c.ActingCharacter.Exhaustion >= 6 ||
            !savingThrow && c.ActingCharacter.Conditions.Contains("Unconscious"))
            throw new GameException("roll_context_changed", "原场景或角色状态已变化，请放弃旧请求。", 409);
        RulingEngine.ValidateCheck(spec.Ability, spec.Skill, spec.Dc ?? 10, spec.Mode, spec.CheckType ?? "ability");
        if (spec.SingleAttempt) RequireUnusedSceneCheck(c, spec, passive: false, roll.IntentId, roll.Id);
        string[] use = RollAids.Take(c);
        var check = rules.SheetTest(c.ActingCharacter, new("", "", spec.Ability, spec.Skill, 0, savingThrow), spec.Mode, RollAids.Lifts(use), spec.Because);
        check = ExplorationSpells.Lend(c, c.ActingActorId, check with { HasDc = spec.Dc.HasValue, Dc = spec.Dc ?? 0,
            Success = check.Mode != "automatic-failure" && spec.Dc is { } dc && check.Total >= dc, DifficultyClasses = spec.DifficultyClasses }, rules);
        check = RollAids.Finish(c, c.ActingActorId, check, use, rules);
        if (spec.EncounterId is not null) EncounterConcealment.Search(c, spec.EncounterId, roll.IntentId, check.Total, spec.WaitForNarrative,
            spec.SingleAttempt ? "active" : null);
        if (spec.Harm is { } harm)
        {
            string id = c.ActingActorId, name = c.ActingCharacter.Name;
            string text = check.Success && !(harm.HalfOnSuccess && harm.Damage is not null) ? "成功，未受影响。" : ExplorationHarm.Apply(c, id, harm, check, rules);
            // The outcome is told under the roll line; a teammate's roll belongs to no DM run, so there the summary is no more than that.
            return new("resolved", "check.resolve", roll.IntentId == "" ? $"{name}：{text}" : (savingThrow ? "行动豁免" : "行动检定") + $"已完成：{name}" + text + "后续叙事按此结果承接。",
                check, ["character:" + PartyEngine.CharacterFor(c, id).Id], RollId: roll.Id, IntentId: roll.IntentId, Outcome: $"{name}：{text}");
        }
        return new("resolved", "check.resolve", spec.EncounterId is not null
            ? "搜寻检定已完成；发现记录仅供本人和主持使用，不自动公开或发动攻击。" : check.Mode == "automatic-failure"
            ? "已按角色当前状态记录豁免自动失败；未掷骰，也未自动应用剧情后果。" : spec.Dc.HasValue
            ? savingThrow ? "行动豁免已完成，后续反应由AI DM根据结果继续处理；此步骤未自动应用剧情后果。"
                : HarnessHistorySources.CheckedOnlyNote
            : "行动骰点已记录；当前没有已确认的难度，尚未判定成功或失败，不得据此宣称发现或安全。", check, [], RollId: roll.Id, IntentId: roll.IntentId);
    }
}
