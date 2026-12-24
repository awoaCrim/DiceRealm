namespace DiceRealm.Server.Domain;

public sealed record PartyRestRequest(string RequestId, int ExpectedVersion, string Kind);
public sealed record PartyTravelRequest(string RequestId, int ExpectedVersion, string Target);
public sealed record PartySkipRequest(string RequestId, string ActorId);
public sealed record PartyRestOption(string Kind, string Label, long Seconds, bool Available, string Reason);
public sealed record PartyRestView(int Version, PartyRestOption[] Options, string[] Participants);

// Host-owned team time (the AI host's party_rest or the DM workbench); personal dice/source choices stay on the
// original player's command path.
public static class PartyRest
{
    public static bool IsInitiation(string kind) => kind is "rest.short" or "rest.long" or "rest.wait";
    public static void RequirePlayerAction(string kind)
    {
        if (IsInitiation(kind)) throw new GameException("rest_host_required", "休整由主持安排：在剧情里提出休息即可；休整后各人再选择自己的生命骰和恢复方式。", 409);
    }
    private static bool Recovering(Campaign c, string actor) => c.Combat?.Units.Any(u => u.Id == actor && u.RecoveryRestRequired) == true
        || actor == PartyEngine.HostId && c.Combat?.RecoveryRestRequired == true;
    private static long WaitSeconds(Campaign c) => Math.Max(0, PartyEngine.Characters(c).Select(p => p.Character.NextLongRestAtSeconds).DefaultIfEmpty(0).Max() - c.ElapsedSeconds);
    public static PartyRestView View(Campaign c)
    {
        PartyEngine.RequireHost(c);
        return new(c.Version, new[] { "short", "long", "wait" }.Select(kind => new PartyRestOption(kind,
            kind == "short" ? "全队短休" : kind == "long" ? "全队长休" : "度过长休间隔",
            kind == "short" ? 3600 : kind == "long" ? 28800 : WaitSeconds(c), Block(c, kind, comeRound: true) == "", Block(c, kind, comeRound: true))).ToArray(),
            PartyEngine.Characters(c).Select(p => p.Character.Name).ToArray());
    }
    public static void Require(Campaign c, string kind, string until = "")
    {
        if (kind is not ("short" or "long" or "wait")) throw new GameException("invalid_rest", "请选择短休、长休或等待。", 400);
        _ = Seconds(c, kind, until);
        if (Block(c, kind, comeRound: true, until: until) is { Length: > 0 } reason) throw new GameException("rest_unavailable", reason, 409);
    }
    // Who lies stable at 0 HP. A short rest is its hour: whoever has not come round by then lies on. A long one waits for them first
    // (1d4 hours each, 1 HP) and gives them its benefits like anyone; waiting with no hour named is waiting for them.
    private static string[] Stable(Campaign c) => PartyEngine.Characters(c)
        .Where(p => !GameLifecycle.Dead(c, p.Id) && p.Character.HitPoints <= 0 && p.Character.Dying?.Stable == true).Select(p => p.Id).ToArray();
    public static string Label(Campaign c, string kind, string until = "") => (kind == "short" ? "全队短休" : kind == "long" ? "全队长休" : until.Length > 0 ? "全队等待" : Stable(c) is { Length: > 0 } down ? "等" + Names(c, down) + "醒来" : "等到可以长休") +
        (until.Length > 0 ? "到 " + until + "（" + Span(Seconds(c, kind, until)) + "）" : kind == "short" ? " 1 小时" : kind == "long" ? " 8 小时" : "");
    private static string Names(Campaign c, IEnumerable<string> actors) => string.Join("、", actors.Select(id => PartyEngine.CharacterFor(c, id).Name));
    // The longest any of them still lies there; one whose hours are not rolled yet counts for the most it can be.
    private static long Waking(Campaign c) => Stable(c).Select(id => (PartyEngine.CharacterFor(c, id).Dying!.WakesAt ?? c.ElapsedSeconds + 4 * 3600) - c.ElapsedSeconds).DefaultIfEmpty(0).Max();
    public static string Span(long seconds)
    {
        long minutes = Math.Max(1, (seconds + 59) / 60);
        return minutes < 60 ? minutes + " 分钟" : minutes / 60 + " 小时" + (minutes % 60 > 0 ? " " + minutes % 60 + " 分钟" : "");
    }
    // "long 06:00": what the party agreed to, kept as one word on the waiting proposal.
    public static string Target(string kind, string until) => until.Length > 0 ? kind + " " + until : kind;
    public static (string Kind, string Until) Read(string target) => target.Split(' ') is [var kind, var until] ? (kind, until) : (target, "");

    // How long it takes. Resting until a time of day waits first and sleeps last, so the rest ends as that hour strikes;
    // when the hour comes before the rest can be over, the rest is what decides.
    private static long Seconds(Campaign c, string kind, string until)
    {
        long least = kind == "short" ? 3600 : kind == "long" ? 28800 : until.Length > 0 ? 60 : Waking(c) is > 0 and var waking ? waking : WaitSeconds(c);
        if (until.Length == 0) return least;
        if (!TimeOnly.TryParseExact(until, "HH:mm", out var hour)) throw new GameException("invalid_rest", "until 写 24 小时制的时刻，例如 06:00；不定时刻就留空。", 400);
        if (WorldClock.Minute(c) is not { } now) throw new GameException("invalid_rest", "这个剧本没有记时刻，until 留空。", 409);
        return Math.Max(least, ((hour.Hour * 60 + hour.Minute - now + 1440) % 1440 is var wait and > 0 ? wait : 1440) * 60L - c.ElapsedSeconds % 60);
    }
    // `agreed`: the party's own waiting proposal to rest, which is what is being carried out.
    private static string Block(Campaign c, string kind, string agreed = "", bool comeRound = false, string until = "")
    {
        var stable = comeRound ? Stable(c).ToHashSet(StringComparer.Ordinal) : [];
        if (GameLifecycle.GameOver(c)) return "游戏已结束，请由 DM 读档或重开。";
        if (c.Archived) return "战役已归档。";
        if (!ContentRuntime.Ready(c)) return "请先启用冒险内容。";
        if (CombatEngine.InCombat(c)) return "请先结束战斗。";
        var people = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).ToArray();
        if (people.Length == 0) return "尚无审核通过的玩家角色，请先邀请玩家在客户端建卡加入。";
        var busy = people.Where(p => c.PendingRolls.Any(r => r.ActorId == p.Id && r.Status == "pending")
            || c.PendingIntents.Any(i => i.ActorId == p.Id && i.Status == "pending" && i.Id != agreed)).Select(p => p.Character.Name).ToArray();
        if (busy.Length > 0) return string.Join("、", busy) + "还有一次行动或投掷等着本人确认，完成或放弃之后才能休息。";
        if (people.Any(p => p.Character.HitPoints <= 0 && !stable.Contains(p.Id) || p.Character.Exhaustion >= 6))
            return "有角色无法通过普通休整恢复，请先处理濒死或其他特殊状态。";
        if (people.Any(p => p.Character.Conditions.Contains("Unconscious") && !stable.Contains(p.Id) && !(kind == "short" && Recovering(c, p.Id))))
            return "有角色尚未脱离昏迷；请先处理其恢复条件。";
        // A rest until an hour sleeps last: the day between long rests has to be over when the sleep begins, not now.
        if (kind == "long" && WaitSeconds(c) > Seconds(c, kind, until) - 28800) return "离上次长休还不够久，还要等约 " + Math.Max(1, (WaitSeconds(c) + 59) / 60) + " 分钟。";
        if (kind == "wait" && until.Length == 0 && stable.Count == 0 && WaitSeconds(c) == 0) return "已经可以开始长休，无需额外度过间隔。";
        return "";
    }
    public static Resolution Apply(Campaign c, string kind, RulesEngine rules)
    {
        PartyEngine.RequireHost(c);
        return Rest(c, kind, rules);
    }
    // The AI host rests the party from any seat's run; the rules and checks are the same as the DM's.
    public static Resolution Rest(Campaign c, string kind, RulesEngine rules, string agreed = "", string until = "")
    {
        if (kind is not ("short" or "long" or "wait")) throw new GameException("invalid_rest", "请选择短休、长休或等待。", 400);
        _ = Seconds(c, kind, until);
        var reason = Block(c, kind, agreed, comeRound: true, until: until);
        if (reason != "") throw new GameException("rest_unavailable", reason, 409);
        string woke = ""; var down = Stable(c);
        var left = down.ToDictionary(actor => actor, actor => ExplorationDying.Left(c, actor, rules));
        long seconds = Seconds(c, kind, until), began = c.ElapsedSeconds;
        if (kind == "long" && down.Length > 0)
        {
            CharacterEngine.Advance(c, left.Values.Max());
            foreach (var actor in down) PartyEngine.SetCharacter(c, actor, ExplorationDying.Wake(PartyEngine.Characters(c).Single(p => p.Id == actor).Character));
            woke = string.Join("，", down.Select(actor => PartyEngine.Characters(c).Single(p => p.Id == actor).Character.Name + "约 " + ExplorationDying.Hours(left[actor]) + " 小时后苏醒")) + "；";
        }
        // Waiting for someone to come round is part of the time until then.
        if (woke.Length > 0) seconds = Math.Max(28800, seconds - (until.Length > 0 ? c.ElapsedSeconds - began : 0));
        var actors = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => p.Id).ToArray();
        CharacterEngine.Advance(c, seconds); // A single shared clock advance, never once per seat.
        var asleep = Stable(c);
        if (kind != "long" && down.Except(asleep).ToArray() is { Length: > 0 } awake) woke = Names(c, awake) + "醒了过来，1 点生命；";
        string owner = c.ActingActorId;
        try
        {
            foreach (var actor in actors.Except(asleep))
            {
                c.ActingActorId = actor;
                var ch = PlayResources.Ensure(c.ActingCharacter);
                if (kind == "short")
                {
                    ch = PlayResources.ShortRest(ch) with { ShortRestDiceAvailable = true,
                        PlayState = ch.PlayState! with { PreparationOpen = false } };
                    if (Recovering(c, actor))
                    {
                        PartyEngine.FinishRecovery(c);
                        ch = ch with { Conditions = ch.Conditions.Where(s => s != "Unconscious").ToArray() };
                    }
                }
                else if (kind == "long")
                    ch = PlayResources.LongRest(ch) with { HitPoints = ch.MaxHitPoints + ch.DrainedHitPoints, NextLongRestAtSeconds = c.ElapsedSeconds + 16 * 3600,
                        ShortRestDiceAvailable = false };
                else ch = ch with { ShortRestDiceAvailable = false, PlayState = ch.PlayState! with { PreparationOpen = false } };
                c.ActingCharacter = ch with { Conditions = ch.Conditions.Where(s => s != "Prone").ToArray() }; // nobody rises from a rest still lying there
                c.ActingPendingAbilityCheck = null;
            }
        }
        finally { c.ActingActorId = owner; }
        CharacterEngine.Sync(c);
        string summary = woke + (kind == "short" ? "全队短休了 " + Span(seconds) + "，短休能力已恢复。没有自动治疗或消耗生命骰；每位玩家可自行选择生命骰和奥术回想。"
            : kind == "long" ? (seconds > 28800 ? "全队歇了 " + Span(seconds) + "，其中长休 8 小时" : "全队长休了 8 小时") + "，生命和长休能力都已恢复。准备法术和来源调整由各成员自行选择。"
            : "全队等了 " + Span(seconds) + (WaitSeconds(c) == 0 ? "，现在可以长休了" : "") + "。没有恢复生命或资源。") + string.Concat(asleep.Select(id => Names(c, [id]) + "还昏迷着，再过约 " + Span(ExplorationDying.Left(c, id, rules)) + "才会醒。")) + (WorldClock.Text(c) is { } clock ? "现在是" + clock + "。" : "");
        return new("resolved", "party.rest." + kind, summary, null, actors.Select(a => "character:" + PartyEngine.CharacterFor(c, a).Id).ToArray());
    }
}
