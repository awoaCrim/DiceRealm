namespace DiceRealm.Server.Domain;

// Presentation of the existing engine's choices. This module never grants permission:
// eligibility remains the exact Adventure.Choices kind/target set used by the resolver.
// Candidates are limited to public board state, carried equipment and known abilities.
public static class ActionInformation
{
    public static ActionChoice[] Build(Campaign c, ActionChoice[] allowed)
    {
        if(c.Archived || !ContentRuntime.Ready(c) || !PartyEngine.HasCharacter(c) || !GameLifecycle.CanAct(c)) return [];
        if (CombatEngine.InCombat(c)) return [.. allowed, .. StandardCombatEngine.ClosedChoices(c)];
        return allowed.Select(a=>a.Details is not null ? a : a with { Details=Describe(c,a) }).ToArray();
    }

    public const string Together = "全队同行", Stops = "；路上遇到情况会停下。";
    // Adventure time as a player reads it: hours and minutes, seconds only where they remain.
    private static string Time(long seconds) => seconds < 60 ? seconds + " 秒" : string.Join(" ", new[] {
        seconds >= 3600 ? seconds / 3600 + " 小时" : "", seconds % 3600 >= 60 ? seconds % 3600 / 60 + " 分钟" : "",
        seconds % 60 > 0 ? seconds % 60 + " 秒" : "" }.Where(part => part != ""));
    private static ActionDetails Describe(Campaign c,ActionChoice a)
    {
        var ch=c.ActingCharacter;
        string target=a.Target is "self" or ""?ch.Name:a.Target;
        string cost="无",range="",note="";
        switch(a.Kind)
        {
            case "observe": target=Revealed.Place(c,c.SceneId);note="看看四周，不用检定。";break;
            case "travel":
                target=Revealed.Way(c,a.Target);range="";
                var legs=Journeys.Route(c,a.Target)!;
                cost="约 "+Time(Journeys.Seconds(legs));
                note=legs.Length>1?"经"+string.Join("、",legs[..^1].Select(l=>Revealed.PublicPlace(c,l.Target)).Distinct())+"，"+Together+Stops:Together+"。";break;
            case "combat.start":target=ContentRuntime.AvailableEncounter(c) is { } fight?Revealed.Awaited(c,fight)?Revealed.Unseen:Revealed.Fight(c,fight,ahead:true):"当前遭遇";cost="全队各自确认后掷先攻";note="真刀真枪的战斗：可能倒地，甚至死亡。";break;
            case "equipment.equip":target=ch.Inventory.FirstOrDefault(i=>i.Id==a.Target)?.Name??a.Target;range="战斗外";note="收起原来的武器，换上这一把。";break;
            case "rest.short":
                range="任何地方（不安全处可能被打扰）";cost="约 1 小时";
                if(a.Target.Contains("hit_die",StringComparison.Ordinal))cost+=" + 1 颗生命骰";
                if(a.Target.Contains("arcane",StringComparison.Ordinal))cost+=" + 1 次 Arcane Recovery";
                note="只恢复你自己，不替队友休息。";
                if(ch.Advancement is not null && a.Target.Contains("arcane",StringComparison.Ordinal))
                {
                    var allocation=AdvancementRest.ArcaneChoices(ch).FirstOrDefault(x=>x.Target==(a.Target=="hit_die_arcane"?"arcane":a.Target));
                    if(allocation is not null)note+="本次选定恢复："+allocation.Label+"；不恢复契约法术位或六环以上法术位。";
                }
                break;
            case "rest.arcane":
                cost="1 次奥术回想";range="刚才的短休";
                note="找回你用掉的法术位（契约法术位和六环以上不算）。";
                if(ch.Advancement is not null && AdvancementRest.ArcaneChoices(ch).FirstOrDefault(x=>x.Target==a.Target) is { } recovered)note+="本次恢复："+recovered.Label+"。";
                break;
            case Revivals.Raise or Revivals.Repay: (target,cost,note)=Revivals.Details(c,a.Kind,a.Target);break;
            case "character.death_save":cost="6 秒";range="自身";note="d20：10以上成功，自然1记两次失败，自然20恢复1HP。";break;
            case "character.recover_stable":cost="约 1d4 小时";range="自身";note="恢复 1 点生命；不恢复别的。";break;
            case "rest.hit_die":cost="1 颗生命骰";range="刚完成的短休";note="掷生命骰加体质调整值，至少恢复 1 点生命，不超过上限。";break;
            case "rest.long":cost="约 8 小时";range="任何地方（不安全处可能被打扰）";note="恢复你的生命、生命骰和长休资源；两次长休之间要隔够时间。";break;
            case "rest.wait":cost="约 "+Time(Math.Max(0,ch.NextLongRestAtSeconds-c.ElapsedSeconds));range="任何地方";note="只是把时间等过去，不恢复生命或资源。";break;
            case "rest.recover":range="战斗结束后";note="站起来，捡回掉落的武器；不恢复生命。";break;
            case "character.tactical_mind":cost="检定因此成功时消耗 1 次 Second Wind；仍失败不消耗";range="紧接刚才的失败检定";note="额外 1d10 仅用于刚才的有效检定机会。";break;
            case "growth.level2":cost="升到 2 级";range="等级 1";note="生命上限和职业资源自动算好；现有伤势和已用资源保留。";break;
            default:
                if(ContentRuntime.FindAction(c,a.Kind,a.Target) is { } authored)
                {
                    // The target is an authored id: the person it names, else the scene the action happens in.
                    target=c.Adventure!.Npcs.FirstOrDefault(n=>n.Id==authored.Target) is { } person?ContentRuntime.PublicName(c,person):Revealed.Place(c,c.SceneId);
                    cost="无";
                    var times=authored.Always.Where(e=>e.Op=="advance").Sum(e=>e.Amount);
                    if(times>0)cost="约 "+Time(times);
                    string Items(ContentEffect[] effects) => string.Join("、", effects.Where(e => e.Op == "item" && e.Amount < 0)
                        .Select(e => (c.Adventure!.Items.FirstOrDefault(i => i.Id == e.Key)?.Name ?? e.Key) + " ×" + -e.Amount));
                    foreach (var (label, effects) in new[] { ("必定消耗", authored.Always), ("成功时消耗", authored.Success.Effects), ("失败时消耗", authored.Failure.Effects) })
                        if (Items(effects) is { Length: > 0 } items) cost = (cost == "无" ? "" : cost + "；") + label + items;
                    note=authored.Check is null?"不用检定。":$"要做一次 {(authored.Check.Skill.Length>0?authored.Check.Skill+" / ":"")}{authored.Check.Ability} 检定，结果决定后果。";
                }
                else { cost="无";note=""; }
                break;
        }
        return new(target,cost,range,note,"");
    }
}
