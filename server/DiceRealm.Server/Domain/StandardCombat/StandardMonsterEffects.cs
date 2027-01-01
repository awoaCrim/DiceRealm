namespace DiceRealm.Server.Domain;

// A monster's effects from its stat block (RuleEffect): what a hit does beyond damage, and its save actions
// (breath, gaze, spores). The server applies them in one vocabulary. A condition that lasts lives in a hold on the
// creature, which knows its source, how it ends (an escape, a turn boundary, a repeated save, a time limit) and
// any damage it deals each turn. Whatever the stat block says beyond the vocabulary stays with the DM.
public sealed partial class StandardCombatEngine
{
    private static string Named(IEnumerable<string> conditions) => string.Join("、", conditions.Select(ConditionNames.Name));
    private static readonly string[] SizeOrder = ["T", "S", "M", "L", "H", "G"];

    // ── who an effect reaches ──
    private static string Size(Campaign c, CombatUnit u) => Npc(u) ? StandardMonsters.Size(BoardCombat.EnemyProfile(c, u)) ?? "M"
        : PartyEngine.CharacterFor(c, u.Id).BuildMechanics?.Size ?? "M";
    private static void Measure(Campaign c) { foreach (var u in Board(c).Units) Body(u).Tiny = Size(c, u) == "T"; }
    private static bool Fits(Campaign c, CombatUnit z, string? maxSize) =>
        maxSize is null || Array.IndexOf(SizeOrder, Size(c, z)) <= Array.IndexOf(SizeOrder, maxSize);
    private static bool Exempt(Campaign c, CombatUnit z, string[] exempt) => exempt.Any(x => Npc(z)
        ? StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), x.ToLowerInvariant())
        : string.Equals(PartyEngine.CharacterFor(c, z.Id).Build?.SpeciesId, x, StringComparison.OrdinalIgnoreCase));
    // Otiluke's Resilient Sphere: nothing more reaches one inside it.
    private static bool Affects(Campaign c, CombatUnit z, RuleEffect e) => Fits(c, z, e.MaxSize) && !Exempt(c, z, e.Exempt) && !Modded(z, m => m.Sealed).Any();
    // "Moved N+ feet straight toward it immediately before the hit": the run of same-direction steps that ends here.
    private static bool Charged(CombatUnit a, CombatUnit z, int feet)
    {
        var t = Turn(a);
        return t.Run >= feet && Math.Max(Math.Abs(z.X - a.X), Math.Abs(z.Y - a.Y)) <= Math.Max(Math.Abs(z.X - (a.X - t.RunDx)), Math.Abs(z.Y - (a.Y - t.RunDy))) - 1;
    }
    private static void Stepped(CombatUnit u, int fromX, int fromY) => SetTurn(u, t =>
    {
        int dx = u.X - fromX, dy = u.Y - fromY;
        return t with { Run = dx == t.RunDx && dy == t.RunDy ? t.Run + 5 : 5, RunDx = dx, RunDy = dy };
    });

    // A player still on their feet, though maybe held or paralyzed: the monsters' AI does not strike the fallen.
    private static bool Standing(CombatUnit z) => !z.Withdrawn && !Body(z).Dead && z.HitPoints > 0;

    // ── holds ──
    private static bool Held(CombatUnit u, string condition) => Body(u).Holds.Any(h => h.Conditions.Contains(condition));
    // The same effect from the same source again renews it rather than stacking.
    private static void AddHold(Campaign c, CombatUnit u, StandardHold hold)
    {
        // A Speed that rises on its own turn (Fly, Haste, Longstrider) gives the difference at once.
        int before = Board(c).ActiveActorId == u.Id ? Speed(c, u) : 0;
        Body(u).Holds = [.. Body(u).Holds.Where(h => h.SourceId != hold.SourceId || h.Action != hold.Action), hold];
        if (Board(c).ActiveActorId == u.Id) u.MovementRemaining += Math.Max(0, Speed(c, u) - before) * (1 + Body(u).DashesThisTurn);
        // An Unconscious creature also falls Prone, and stays so when it wakes.
        var added = hold.Conditions.Contains("Unconscious") ? [.. hold.Conditions, "Prone"] : hold.Conditions;
        Body(u).Conditions = Body(u).Conditions.Concat(added).Distinct().ToArray(); SyncCharacter(c, u);
    }
    // Back on the board where it left, or at the nearest free space.
    private static void Reappear(Campaign c, CombatUnit u)
    {
        var b = Board(c);
        bool Free(int x, int y) => CombatGeometry.Inside(b, x, y) && !CombatGeometry.Obstacle(b, x, y) && !b.Units.Any(o => o != u && !o.Withdrawn && !Body(o).Dead && o.X == x && o.Y == y);
        if (!Free(u.X, u.Y) && Enumerable.Range(1, Math.Max(b.Width, b.Height)).SelectMany(r => Block(u.X - r, u.Y - r, 2 * r + 1)).FirstOrDefault(xy => Free(xy[0], xy[1])) is { } spot)
            (u.X, u.Y) = (spot[0], spot[1]);
        u.Withdrawn = false; Body(u).Ethereal = false;
    }
    private static void EndHold(Campaign c, CombatUnit u, StandardHold hold, string text, string display)
    {
        Body(u).Holds = Body(u).Holds.Where(h => h != hold).ToArray();
        foreach (var condition in hold.Conditions.Where(x => !Held(u, x) && !(x == "Unconscious" && u.HitPoints == 0)))
            RemoveCondition(c, u, condition);
        Add(c, "effect_end", u.Id, text, target: hold.SourceId, displayText: display);
        if (hold.Mods is { MaxHp: > 0 } && !Npc(u)) { SyncCharacter(c, u); CharacterEngine.Sync(c); }
        // Banishment over: back where it was, or the nearest free space.
        if (hold.Mods is { Banished: true } && u.Withdrawn || hold.Mods is { Blinks: true } && Body(u).Ethereal)
        {
            Reappear(c, u);
            Add(c, "spell_effect", hold.SourceId, $"{hold.Label}结束：{u.Name}回到({u.X},{u.Y})。", target: u.Id, displayText: $"{u.Name}重新出现了。");
        }
        // Haste ending: a wave of lethargy, Incapacitated with Speed 0 until the end of its next turn.
        if (hold.Mods is { Hasted: true } && !Body(u).Dead && !u.Withdrawn)
        {
            AddHold(c, u, new(hold.SourceId, Lethargy, hold.Label + "倦怠", ["Incapacitated"], "target-turn-end", Board(c).Standard!.TurnSerial,
                Mods: Rules.NoMods with { Halted = true }));
            Add(c, "monster_effect", hold.SourceId, $"{hold.Label}结束：{u.Name}失能、速度为0，至其下回合结束。", target: u.Id, displayText: $"{u.Name}被一阵倦怠淹没。");
        }
    }
    public const string Lethargy = "haste:lethargy";
    private static IEnumerable<(CombatUnit Unit, StandardHold Hold)> Holds(CombatState b) => b.Units.SelectMany(u => Body(u).Holds.Select(h => (u, h))).ToArray();
    private static int Grips(CombatState b, string source, string action) => Holds(b).Count(x => x.Hold.SourceId == source && x.Hold.Action == action && x.Hold.EscapeDc > 0);
    // A monster cannot use an attack that holds someone while it holds them ("can't make Bite attacks").
    private static bool Locked(Campaign c, CombatUnit u, string action) => Holds(Board(c)).Any(x => x.Hold.SourceId == u.Id && x.Hold.Action == action && x.Hold.LocksAttack);
    // A grapple ends when its holder can't act, falls or leaves its reach; a turn-bound effect ends with its source.
    private static void SweepHolds(Campaign c)
    {
        var b = Board(c);
        foreach (var (u, hold) in Holds(b))
        {
            var source = b.Units.FirstOrDefault(x => x.Id == hold.SourceId);
            bool gone = source is null || Body(source).Dead || source.Withdrawn && !Body(source).Ethereal;
            if (hold.EscapeDc > 0 && (gone || !Able(source!) || CombatGeometry.Distance(source!, u) > (Npc(source!) ? Math.Max(5, StandardMonsters.Reach(BoardCombat.EnemyProfile(c, source!))) : 5)))
                EndHold(c, u, hold, $"{hold.Label}的擒抱结束：持有者无法维持。", $"{u.Name}摆脱了{hold.Label}。");
            else if (gone && hold.Ends is "source-turn-start" or "source-turn-end")
                EndHold(c, u, hold, $"{hold.Label}的效果随来源消失而结束。", $"{u.Name}身上的{hold.Label}效果消散了。");
            else if (SpellCards.All.TryGetValue(hold.Action, out var card) && card.Concentration && (gone || Npc(source!) ||
                     ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, source!.Id))?.SpellId != card.Id))
                EndHold(c, u, hold, $"{hold.Label}随施法者专注结束而终止。",
                    // Only a hold that kept its creature from acting gives it back its actions.
                    hold.Conditions.Length > 0 ? $"{hold.Label}散去，{u.Name}恢复了行动。" : $"{u.Name}身上的{hold.Label}散去了。");
            // Warding Bond: more than 60 feet apart, or its caster at 0 HP.
            else if (hold.Mods?.Bond == true && (gone || source!.HitPoints == 0 || CombatGeometry.Distance(source, u) > 60))
                EndHold(c, u, hold, $"{hold.Label}的联系断开，法术结束。", $"{u.Name}与施法者的守护联系断开了。");
            // Witch Bolt: the arc breaks when its creature is out of range or behind Total Cover, and the spell ends.
            else if (card is { Sustain.Length: > 0 } && (CombatGeometry.Distance(source!, u) > card.Range || CombatGeometry.Cover(b, source!, u) == 99))
            {
                EndConcentration(c, source!);
                EndHold(c, u, hold, $"{hold.Label}的电弧断开，法术结束。", $"{hold.Label}的电弧断开了。");
            }
            // Shillelagh: letting go of the weapon ends it.
            else if (card is { Weapon: { Strike: false } held } && hold.SourceId == u.Id && !Wields(c, u, held))
                EndHold(c, u, hold, $"{u.Name}放开了武器，{hold.Label}结束。", $"{u.Name}手中武器的{hold.Label}消散了。");
            // Armor of Agathys: it lasts only while its Temporary Hit Points do.
            else if (hold.Mods?.NeedsTempHp == true && Body(u).TemporaryHitPoints == 0)
                EndHold(c, u, hold, $"{hold.Label}的临时生命耗尽，法术结束。", $"{u.Name}身上的{hold.Label}消散了。");
        }
    }

    // ── landing an effect: on a hit, or on a failed save ──
    // The damage it dealt.
    private int Land(Campaign c, CombatUnit a, CombatUnit z, string action, string label, RuleEffect e, (int Amount, string Type)[] damage)
    {
        int dealt = damage.Length == 0 ? 0 : Damage(c, z, a.Id, damage);
        if (e.Drain && dealt > 0) Drain(c, z, dealt, label);
        if (Body(z).Dead || z.Withdrawn) return dealt;
        var conditions = e.Conditions.Where(x => (!Npc(z) || !StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, z), x)) && !Prevented(c, z, a, x)).ToArray();
        // One already on the ground is not knocked down again.
        var told = conditions.Where(x => x != "Prone" || !Body(z).Conditions.Contains("Prone")).ToArray();
        if (e.EscapeDc > 0 && e.Grapples > 0 && Grips(Board(c), a.Id, action) >= e.Grapples) conditions = told = [];
        // Prone lasts only as long as its effect does when the effect has an end; otherwise standing up ends it.
        var lasting = conditions.Where(x => x != "Prone" || e.Ends != "").ToArray();
        if (lasting.Length > 0 || e.Mods is not null || e.TurnDamage.Length > 0 || e.Command is not null)
        {
            var save = e.Save;
            AddHold(c, z, new(a.Id, action, label, lasting, e.Ends, Board(c).Standard!.TurnSerial, save?.Ability ?? "", save?.Dc ?? 0, e.EscapeDc,
                e.Minutes * 10, e.Wake, e.TurnDamage, e.TurnDamageAt, e.Then, e.LocksAttack, e.Mods, e.HurtSave, Command: e.Command));
        }
        if (conditions.Contains("Prone")) Prone(c, z);
        if (told.Length > 0)
            Add(c, "monster_effect", a.Id, $"{label}：{z.Name}获得{string.Join("/", told)}" + (e.EscapeDc > 0 ? $"（逃脱DC{e.EscapeDc}）" : "") + Lasts(e) + "。",
                target: z.Id, displayText: $"{z.Name}{(e.EscapeDc > 0 ? "被" + a.Name + "擒住" : "陷入" + Named(told))}。");
        if (e.Push != 0) Push(c, a, z, Math.Abs(e.Push) / 5, "monster_effect", label, pull: e.Push < 0);
        if (e.Distracts && !Npc(z) && PartyEngine.CharacterFor(c, z.Id).Concentration is not null) EndConcentration(c, z);
        if (e.Flee) Flee(c, a, z, label);
        return dealt;
    }
    private static string Lasts(RuleEffect e) => e.Ends switch
    {
        "target-turn-end" => "，至其下回合结束",
        "source-turn-start" => "，至来源下回合开始",
        "source-turn-end" => "，至来源下回合结束",
        "repeat" => "，每回合结束时重复豁免",
        "repeat-unseen" => "，回合结束时看不见来源则重复豁免",
        "repeat-three" => "，每回合结束时重复豁免，累计三次成功结束、三次失败加深",
        "repeat-start" => "，每回合开始受伤后重复豁免",
        "repeat-source-start" => "，来源下回合开始时再豁免",
        "target-turn-end-save" => "，其下回合结束时再豁免一次",
        _ => e.Minutes > 0 ? $"，最多{e.Minutes}分钟" : ""
    };
    // Life Drain: the Hit Point maximum drops by the damage taken until a Long Rest; at 0 the creature dies.
    private static void Drain(Campaign c, CombatUnit z, int amount, string label)
    {
        // Aura of Life: the maximum can't be reduced.
        if (Modded(z, m => m.Undrained).Any()) return;
        int lost = Math.Min(amount, z.MaxHitPoints);
        z.MaxHitPoints -= lost; z.HitPoints = Math.Min(z.HitPoints, z.MaxHitPoints);
        if (!Npc(z))
        {
            var ch = PartyEngine.CharacterFor(c, z.Id);
            PartyEngine.SetCharacter(c, z.Id, ch with { MaxHitPoints = z.MaxHitPoints, HitPoints = z.HitPoints, DrainedHitPoints = ch.DrainedHitPoints + lost });
        }
        Add(c, "monster_effect", z.Id, $"{label}：{z.Name}的HP上限降低{lost}点（长休后恢复），现为{z.MaxHitPoints}。", displayText: $"{z.Name}感到生命被抽走。");
        if (z.MaxHitPoints == 0) Die(c, z);
    }
    private (int Amount, string Type)[] RollDamage(Campaign c, CombatUnit z, RuleDamage[] damage) =>
        damage.Select(d => (Enumerable.Range(0, d.Count).Sum(_ => Roll(d.Die)) + d.Bonus, MonsterDamageType(c, z, d))).Where(p => p.Item1 > 0).ToArray();

    // A monster's hit lands its attack's effect, or queues the save it calls for. An effect the vocabulary only
    // partly covers is not applied in part: the DM rules on all of it.
    private void MonsterHit(Campaign c, CombatUnit a, CombatUnit z, MonsterAttack attack, int dealt)
    {
        var e = attack.Effect;
        if (e is null || Body(z).Dead || z.Withdrawn) return;
        if (!e.Complete)
        {
            Add(c, "monster_ruling", a.Id, $"{attack.Label}命中{z.Name}后的附加效果超出自动结算范围，需主持按规则正文裁定。", target: z.Id);
            return;
        }
        if (!Affects(c, z, e) || e.Charge > 0 && !Charged(a, z, e.Charge)) return;
        if (e.Drain && dealt > 0 && e.Save is null && e.Damage.Length == 0) { Drain(c, z, dealt, attack.Label); if (e.Conditions.Length == 0 && e.Push == 0) return; }
        var damage = RollDamage(c, z, e.Damage);
        if (e.Save is null) { Land(c, a, z, attack.Name, attack.Label, e with { Drain = false }, damage); return; }
        c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "area-save", ActorId = a.Id, TargetId = z.Id,
            Area = new("", e.Save.Ability, e.Save.Dc, [], e.Half, Monster: new(attack.Name, attack.Label, e, damage.Select(p => new StandardDamagePart(p.Amount, p.Type)).ToArray())) });
    }
    private void MonsterSave(Campaign c, StandardCombatStep step, CombatUnit z, DiceCheck check)
    {
        var area = step.Area!; var m = area.Monster!; var a = Unit(c, step.ActorId); var e = m.Effect;
        var parts = m.Damage.Select(p => (p.Amount, p.Type)).ToArray();
        var half = parts.Select(p => (p.Amount / 2, p.Type)).ToArray();
        var taken = Evades(c, z, area.Ability, e.Half) ? check.Success ? [] : half : check.Success ? e.Half ? half : [] : parts;
        Add(c, "area_save", z.Id, $"{z.Name} / {m.Label}：{area.Ability} {RollText(check)} vs DC{area.Dc}；" +
            (check.Success ? "成功" : "失败") + (taken.Length > 0 ? "，" + string.Join("+", taken.Select(p => $"{p.Item1} {p.Item2}")) + "伤害" : "") + "。",
            check: check, target: a.Id, displayText: z.Name + (check.Success ? $"抵抗了{a.Name}的{m.Label}。" : $"没能抵抗{a.Name}的{m.Label}。"));
        if (check.Success)
        {
            int dealt = taken.Length == 0 ? 0 : Damage(c, z, a.Id, taken);
            if (e.Drain && dealt > 0) Drain(c, z, dealt, m.Label);
            if (e.ImmuneOnSave) Body(z).ActionImmunities = [.. Body(z).ActionImmunities, a.Id + "/" + m.Action];
            Damaged(c, a, z, dealt);
            return;
        }
        Damaged(c, a, z, Land(c, a, z, m.Action, m.Label, e, taken));
    }

    // ── the held creature's and the source's turns ──
    private void HoldsTurnStart(Campaign c, CombatUnit u)
    {
        var b = Board(c); EndTurnedWithoutSource(c);
        // A held creature that can take neither an action nor a Bonus Action (Resilient Sphere) begins each turn without them.
        if (Modded(u, m => m.NoActions).Any()) u.ActionAvailable = u.BonusActionAvailable = false;
        // Bestow Curse: a failed save leaves it only the Dodge action this turn.
        foreach (var hold in Body(u).Holds.Where(h => h.Mods?.Dodges == true && h.Ability != "").DistinctBy(h => h.Action).ToArray())
        {
            var check = OwnSave(c, u, hold.Ability, hold.Dc);
            Add(c, "area_save", u.Id, $"{u.Name} / {hold.Label}：{hold.Ability} {RollText(check)} vs DC{hold.Dc}；" +
                (check.Success ? "成功，本回合可正常行动。" : "失败，本回合只能采取 Dodge。"), check: check, target: hold.SourceId,
                displayText: check.Success ? $"{u.Name}挣脱了诅咒的牵制。" : $"{u.Name}在诅咒下只能自保。");
            if (!check.Success) { u.ActionAvailable = false; u.Dodging = true; }
        }
        foreach (var (z, hold) in Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.Ends == "source-turn-start"))
            EndHold(c, z, hold, $"{hold.Label}的效果在{u.Name}回合开始时结束。", $"{z.Name}从{hold.Label}中恢复。");
        foreach (var hold in Body(u).Holds.Where(h => h.Ends == "target-turn-start" && b.Standard!.TurnSerial > h.Since).ToArray())
            EndHold(c, u, hold, hold.Action == SleepAction ? $"{u.Name}被打斗声惊醒。" : $"{hold.Label}的效果在{u.Name}回合开始时结束。", hold.Action == SleepAction ? $"{u.Name}被打斗声惊醒。" : $"{u.Name}从{hold.Label}中恢复。");
        // Prismatic Spray's violet ray: the save comes at the start of its source's next turn.
        foreach (var (z, hold) in Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.Ends == "repeat-source-start" && b.Standard!.TurnSerial > x.Hold.Since).ToArray())
            if (!Body(z).Dead && !z.Withdrawn) RepeatSave(c, z, hold);
        // Phantasmal Force: the damage comes on each of its source's turns.
        foreach (var (z, hold) in Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.TurnDamageAt == "source").ToArray())
            if (!Body(z).Dead && !z.Withdrawn) TurnDamage(c, z, hold);
        // Conjure Elemental: a save at the start of its turn, its damage only on a failure.
        foreach (var hold in Body(u).Holds.Where(h => h.TurnDamageAt == "start" || h.Ends == "repeat-start").ToArray())
        {
            if (hold.TurnDamageAt == "start") TurnDamage(c, u, hold);
            if (hold.Ends == "repeat-start" && !Body(u).Dead) RepeatSave(c, u, hold);
        }
        // Heroism: Temporary Hit Points equal to the caster's spellcasting modifier, the higher of these and any it has.
        foreach (var hold in Modded(u, m => m.TurnTempHp).ToArray())
        {
            int amount = SpellModifier(c, hold.SourceId, hold.Action);
            if (amount <= Body(u).TemporaryHitPoints || Body(u).Dead) continue;
            Body(u).TemporaryHitPoints = amount; SyncCharacter(c, u);
            Add(c, "spell_effect", u.Id, $"{hold.Label}：{u.Name}获得{amount}临时HP。", target: hold.SourceId, displayText: $"{u.Name}心中涌起勇气。");
        }
        if (!Npc(u)) return;
        var stats = BoardCombat.EnemyProfile(c, u).Stats;
        // Regeneration, unless damage of the kind that stops it landed since its last turn.
        if (stats?.Features.Regeneration is > 0 and var regain && u.HitPoints > 0 && !Body(u).Dead)
        {
            if (Body(u).RegenerationStopped)
                Add(c, "regeneration", u.Id, $"{u.Name}受到{string.Join("或", stats.Features.RegenerationStoppedBy)}伤害，本回合不能再生。", displayText: $"{u.Name}的伤口没有愈合。");
            else if (Heal(c, u, regain) is > 0 and var healed)
                Add(c, "regeneration", u.Id, $"{u.Name}再生{healed}HP，现为{u.HitPoints}/{u.MaxHitPoints}。", displayText: $"{u.Name}的伤口迅速愈合。");
        }
        Body(u).RegenerationStopped = false;
        // Recharge: a d6 at the start of its turn for each spent action.
        foreach (string name in Body(u).Spent.ToArray())
        {
            var action = stats?.SaveActions.FirstOrDefault(s => s.Name == name);
            if (action is not { Recharge: > 0 }) continue;
            int die = Roll(6);
            if (die >= action.Recharge) Body(u).Spent = Body(u).Spent.Where(s => s != name).ToArray();
            Add(c, "recharge", u.Id, $"{action.Label}充能：d6 [{die}]，{(die >= action.Recharge ? "恢复可用" : "仍未就绪")}（需{action.Recharge}+）。");
        }
    }
    private void TurnDamage(Campaign c, CombatUnit u, StandardHold hold)
    {
        if (Body(u).Dead) return;
        var parts = RollDamage(c, u, hold.TurnDamage ?? []);
        Add(c, "monster_effect", u.Id, $"{hold.Label}：{u.Name}受到" + string.Join("+", parts.Select(p => $"{p.Amount} {p.Type}")) + "伤害。", target: hold.SourceId,
            displayText: $"{hold.Label}继续伤害着{u.Name}。");
        Damage(c, u, hold.SourceId, parts);
    }
    private void HoldsTurnEnd(Campaign c, CombatUnit u)
    {
        var b = Board(c); int serial = b.Standard!.TurnSerial;
        if (Modded(u, m => m.Blinks).FirstOrDefault() is { } blink && !Body(u).Dead && u.HitPoints > 0 && !u.Withdrawn)
        {
            int roll = Roll(6);
            if (roll >= 4) { u.Withdrawn = true; Body(u).Ethereal = true; }
            Add(c, "spell_effect", u.Id, $"{u.Name} / {blink.Label}：d6 [{roll}]，" + (roll >= 4 ? "进入以太位面，至其下回合开始。" : "留在原处。"), target: blink.SourceId,
                displayText: roll >= 4 ? $"{u.Name}的身影闪烁着消失了。" : $"{u.Name}的身影闪烁了一下。");
        }
        foreach (var hold in Body(u).Holds.ToArray())
        {
            if (Body(u).Dead) return;
            if (!Body(u).Holds.Contains(hold)) continue;
            if (hold.TurnDamageAt == "end") TurnDamage(c, u, hold);
            if (hold.Ends == "target-turn-end" && serial > hold.Since)
                EndHold(c, u, hold, $"{hold.Label}的效果在{u.Name}回合结束时结束。", $"{u.Name}从{hold.Label}中恢复。");
            else if (hold.Ends is "repeat" or "repeat-three" || hold.Ends == "target-turn-end-save" && serial > hold.Since ||
                     hold.Ends == "repeat-unseen" && (b.Units.FirstOrDefault(x => x.Id == hold.SourceId) is not { } from || !Sees(c, u, from))) RepeatSave(c, u, hold);
            // A timed effect counts its holder's turn ends, whatever else ends it sooner.
            if (hold.RoundsLeft > 0 && Body(u).Holds.Contains(hold))
            {
                if (hold.RoundsLeft == 1) EndHold(c, u, hold, $"{hold.Label}到时结束。", $"{u.Name}从{hold.Label}中恢复。");
                else Body(u).Holds = Body(u).Holds.Select(h => h == hold ? h with { RoundsLeft = h.RoundsLeft - 1 } : h).ToArray();
            }
        }
        foreach (var (z, hold) in Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.Ends == "source-turn-end" && serial > x.Hold.Since))
            EndHold(c, z, hold, $"{hold.Label}的效果在{u.Name}回合结束时结束。", $"{z.Name}从{hold.Label}中恢复。");
        AuraTurnEnd(c, u);
    }
    // The held creature's repeated save: a success ends it; a failure keeps it, or deepens it into Then.
    // hurt: the save that damage calls for (with Advantage). Protection from Evil and Good gives Advantage against a charm or fear from a guarded type.
    private void RepeatSave(Campaign c, CombatUnit u, StandardHold hold, bool hurt = false)
    {
        int serial = Board(c).Standard!.TurnSerial;
        bool guarded = hold.Conditions.Any(x => x is "Charmed" or "Frightened") && Board(c).Units.FirstOrDefault(x => x.Id == hold.SourceId) is { } source && Guarded(c, u, source);
        var check = OwnSave(c, u, hold.Ability, hold.Dc, magic: SpellCards.All.ContainsKey(hold.Action), advantage: hurt || guarded || Favored(u, hold.Ability, hold.Conditions));
        Add(c, "area_save", u.Id, $"{u.Name} / {hold.Label}：{hold.Ability} {RollText(check)} vs DC{hold.Dc}；" +
            (check.Success ? "成功，效果结束。" : hold.Then is null ? "失败，效果持续。" : "失败，效果加深。"), check: check, target: hold.SourceId,
            displayText: check.Success ? $"{u.Name}摆脱了{hold.Label}。" : $"{u.Name}仍受{hold.Label}影响。");
        // Flesh to Stone, Contagion: three of a kind decide it.
        if (hold.Ends == "repeat-three")
        {
            var tallied = check.Success ? hold with { Passed = hold.Passed + 1 } : hold with { Failed = hold.Failed + 1 };
            if (tallied.Passed >= 3) { EndHold(c, u, hold, $"{hold.Label}：累计三次成功，效果结束。", $"{u.Name}摆脱了{hold.Label}。"); return; }
            if (tallied.Failed < 3) { Body(u).Holds = Body(u).Holds.Select(h => h == hold ? tallied : h).ToArray(); if (!check.Success && hold.TurnDamageAt == "failed") TurnDamage(c, u, tallied); return; }
            if (hold.Then is null)
            {
                Body(u).Holds = Body(u).Holds.Select(h => h == hold ? tallied with { Ends = "spell", Failed = 0, Passed = 0 } : h).ToArray();
                Add(c, "monster_effect", u.Id, $"{hold.Label}：累计三次失败，效果持续。", target: hold.SourceId, displayText: $"{u.Name}深陷{hold.Label}。");
                return;
            }
        }
        if (check.Success) EndHold(c, u, hold, $"{hold.Label}结束。", "");
        // Phantasmal Killer, Weird: a failed save brings the damage again.
        else if (hold.TurnDamageAt == "failed") TurnDamage(c, u, hold);
        // Prismatic Spray's violet ray: off to another plane for good, out of the fight.
        else if (hold.Then is { Mods.Banished: true, Ends: "" })
        {
            EndHold(c, u, hold, $"{hold.Label}：{u.Name}被送往另一个位面。", $"{u.Name}消失在光芒中。");
            u.Withdrawn = true;
        }
        else if (hold.Then is { } then)
        {
            Body(u).Holds = Body(u).Holds.Where(h => h != hold).ToArray();
            foreach (var condition in hold.Conditions.Where(x => !Held(u, x) && !then.Conditions.Contains(x))) RemoveCondition(c, u, condition);
            AddHold(c, u, new(hold.SourceId, hold.Action, hold.Label, then.Conditions, then.Ends, serial, hold.Ability, hold.Dc, 0, then.Minutes * 10, then.Wake));
            Add(c, "monster_effect", u.Id, $"{hold.Label}：{u.Name}获得{string.Join("/", then.Conditions)}{Lasts(then)}。", target: hold.SourceId,
                displayText: $"{u.Name}陷入{Named(then.Conditions)}。");
        }
    }
    // Hellish Rebuke and the like: a player who took damage from a creature may answer it with a reaction, before anything else goes on.
    private static void Damaged(Campaign c, CombatUnit a, CombatUnit z, int dealt)
    {
        if (dealt <= 0 || Npc(z) || !Opposed(a, z) || c.StandardCombatFlow!.Steps.Any(s => s.Kind == "damaged" && s.TargetId == z.Id) ||
            CastOptions(c, z, "damaged", a.Id).Length == 0) return;
        // After the Concentration save the same damage already called for.
        var steps = c.StandardCombatFlow!.Steps;
        steps.Insert(steps.Count > 0 && steps[0] is { Kind: "concentration" } held && held.ActorId == z.Id ? 1 : 0, new() { Kind = "damaged", ActorId = a.Id, TargetId = z.Id });
    }
    // The fight's end: what the party's spells still lend its members goes back on their characters; every other effect ends.
    private static void EndHolds(Campaign c)
    {
        foreach (var u in Board(c).Units.Where(u => !Npc(u) && !u.Withdrawn)) ExplorationSpells.Keep(c, u.Id, Body(u).Holds);
        // Drink and ropes do not wear off with the fight: nothing is told of them.
        foreach (var (u, hold) in Holds(Board(c)).Where(x => !x.Hold.Action.StartsWith(AfflictedAction, StringComparison.Ordinal)))
            if (Npc(u) || u.Withdrawn || !PartyEngine.CharacterFor(c, u.Id).Effects!.Any(e => e.Hold == hold with { Since = 0, RoundsLeft = 0, Spent = 0 }))
                EndHold(c, u, hold, $"战斗结束，{hold.Label}的效果随之结束。", "");
        foreach (var u in Board(c).Units) Body(u).Holds = [];
    }
    // Damage wakes a creature an effect put to sleep, unless it fells it there and then.
    private static void WakeHolds(Campaign c, CombatUnit u, bool felled)
    {
        foreach (var hold in Body(u).Holds.Where(h => h.Wake).ToArray())
            EndHold(c, u, hold, felled ? $"{u.Name}没能醒来。" : $"{u.Name}受到伤害，从{hold.Label}中醒来。", felled ? $"{u.Name}没能醒来。" : $"{u.Name}被痛醒了。");
    }

    // ── breaking a grapple: Athletics or Acrobatics against the escape DC ──
    private static StandardHold? Grip(CombatUnit u) => Body(u).Holds.FirstOrDefault(h => h.EscapeDc > 0);
    private void EscapeGrapple(Campaign c, CombatUnit u)
    {
        var hold = Grip(u)!;
        // Freedom of Movement: 5 feet of movement and the grapple ends.
        if (Unhindered(u))
        {
            u.MovementRemaining -= 5;
            EndHold(c, u, hold, $"{u.Name}花费5尺移动，自动挣脱{hold.Label}。", $"{u.Name}轻松挣脱了擒抱。");
            return;
        }
        u.ActionAvailable = false; DiceCheck check;
        if (Npc(u))
        {
            var npc = BoardCombat.EnemyProfile(c, u);
            int modifier = Math.Max(StandardMonsters.Skill(npc, "athletics", "strength"), StandardMonsters.Skill(npc, "acrobatics", "dexterity")); int roll = Roll(20);
            check = new("strength", "Athletics", [roll], roll, modifier, roll + modifier, hold.EscapeDc, roll + modifier >= hold.EscapeDc, "normal");
        }
        else
        {
            var ch = PartyEngine.CharacterFor(c, u.Id);
            bool acrobatics = RulesEngine.TestModifier(ch, "dexterity", "Acrobatics", false) > RulesEngine.TestModifier(ch, "strength", "Athletics", false);
            check = new RulesEngine(dice).SheetTest(ch, acrobatics ? new("escape", "Acrobatics", "dexterity", "Acrobatics", 0, true) : new("escape", "Athletics", "strength", "Athletics", 0, true), "normal");
            check = CheckDice(c, u, check with { Dc = hold.EscapeDc, HasDc = true, Success = check.Total >= hold.EscapeDc });
        }
        Add(c, "combat.escape", u.Id, $"{u.Name}挣脱{hold.Label}：{check.Skill} {RollText(check)} vs DC{hold.EscapeDc}；" +
            (check.Success ? "成功。" : "失败，仍被擒住。"), check: check, target: hold.SourceId,
            displayText: check.Success ? $"{u.Name}挣脱了{hold.Label}。" : $"{u.Name}没能挣脱。");
        if (check.Success) EndHold(c, u, hold, $"{u.Name}挣脱{hold.Label}。", "");
    }

    // ── traits and reactions ──
    private static MonsterFeatures? Features(Campaign c, CombatUnit u) => Npc(u) ? StandardMonsters.Features(BoardCombat.EnemyProfile(c, u)) : null;
    private static bool Bloodied(CombatUnit u) => u.HitPoints <= u.MaxHitPoints / 2;
    // Pack Tactics, Bloodied Fury, Blood Frenzy.
    private static string? FeatureAdvantage(Campaign c, CombatUnit a, CombatUnit z, bool melee) => Features(c, a)?.Advantage.Select(x => x switch
    {
        "ally-near-target" when Board(c).Units.Any(o => o.Id != a.Id && !Opposed(o, a) && Able(o) && Math.Max(Math.Abs(o.X - z.X), Math.Abs(o.Y - z.Y)) <= 1) => "同伙夹击",
        "bloodied" when Bloodied(a) => "负伤发狠",
        "bloodied-melee" when melee && Bloodied(a) => "负伤发狠",
        "target-hurt" when z.HitPoints < z.MaxHitPoints => "闻到血腥",
        _ => null
    }).FirstOrDefault(why => why is not null);
    // Evasion: on a DEX save for half damage, none on a success and half on a failure.
    private static bool Evades(Campaign c, CombatUnit z, string ability, bool half) => half && ability == "dexterity" && Able(z) &&
        (Npc(z) ? Features(c, z)?.Evasion == true : RulesEngine.Evasion(PartyEngine.CharacterFor(c, z.Id)));
    // Legendary Resistance: a failed save becomes a success, so many times a day.
    private static DiceCheck Legendary(Campaign c, CombatUnit z, DiceCheck check)
    {
        int uses = Features(c, z)?.LegendaryResistance ?? 0, used = Body(z).Used.Count(n => n == "Legendary Resistance");
        if (check.Success || uses == used || Body(z).Dead) return check;
        Body(z).Used = [.. Body(z).Used, "Legendary Resistance"];
        Add(c, "legendary_resistance", z.Id, $"{z.Name}使用传奇抗性（{used + 1}/{uses}），豁免失败改为成功。", displayText: $"{z.Name}凭意志硬抗了下来。");
        return check with { Success = true };
    }
    private static bool Reacts(CombatUnit u) => Able(u) && u.ReactionAvailable && !NoReactions(u);
    // Uncanny Dodge halves the attack's damage, rounded down, across its parts.
    private static (int Amount, string Type)[] Halved((int Amount, string Type)[] parts)
    {
        var halves = parts.Select(p => (Amount: p.Amount / 2, p.Type)).ToArray();
        if (halves.Length > 0) halves[0].Amount += parts.Sum(p => p.Amount) / 2 - halves.Sum(p => p.Amount);
        return halves;
    }

    // ── conditions on rolls, movement and targets ──
    // Grappled: Disadvantage on attacks against anyone but the grappler. Frightened: while its source is in sight.
    private static bool ConditionDisadvantage(Campaign c, CombatUnit a, CombatUnit z) =>
        Body(a).Holds.Any(h => h.EscapeDc > 0 && h.SourceId != z.Id) || Fears(c, a).Any();
    private static IEnumerable<CombatUnit> Fears(Campaign c, CombatUnit u) => Body(u).Holds.Where(h => h.Conditions.Contains("Frightened"))
        .Select(h => Board(c).Units.FirstOrDefault(x => x.Id == h.SourceId)).OfType<CombatUnit>().Where(s => !Body(s).Dead && Sees(c, u, s));
    // Charmed: the charmer can't be attacked or targeted by harmful effects. Frightened: no willing move closer to the source.
    private static ActionChoice[] Constrained(Campaign c, CombatUnit p, ActionChoice[] choices)
    {
        var charmers = Body(p).Holds.Where(h => h.Conditions.Contains("Charmed")).Select(h => h.SourceId).ToHashSet();
        var fears = Fears(c, p).ToArray();
        bool Names(ActionChoice a) => charmers.Count > 0 && (a.Target.Split('/', ',', ';', ':').Any(charmers.Contains) || a.Area?.Targets.Any(charmers.Contains) == true);
        bool Closer(ActionChoice a)
        {
            if (fears.Length == 0 || a.Kind != "combat.move" || a.Target.Split(',') is not [var xs, var ys] || !int.TryParse(xs, out int x) || !int.TryParse(ys, out int y)) return false;
            var cell = new CombatUnit { X = x, Y = y };
            return fears.Any(s => CombatGeometry.Distance(cell, s) < CombatGeometry.Distance(p, s));
        }
        return choices.Where(a => !Names(a) && !Closer(a) && (!Down(p) || a.Kind is "combat.escape" or "combat.dodge" or "combat.end_turn" or "combat.concentration_end" or "combat.second_wind" or "combat.pick_up")).ToArray();
    }

    // ── save actions on a monster's turn ──
    // Only a save action the vocabulary fully covers is used on its own; the rest stay the DM's.
    private static bool Ready(CombatUnit u, MonsterSaveAction s) => s.Area.Shape != "" && s.Effect.Complete && (!s.WhileAble || Able(u)) && !Body(u).Spent.Contains(s.Name) &&
        (s.Uses == 0 || Body(u).Used.Count(x => x == s.Name) < s.Uses) && (s.Spell == 0 || !Modded(u, m => m.NoSpells).Any());
    private static double Average(RuleDamage[] damage) => damage.Sum(d => d.Count * (d.Die + 1) / 2.0 + d.Bonus);
    // The creatures one use would catch from where the monster stands, best placement first, with its worth to the monster.
    // A creature the action can reach at all: present, of a kind and size it affects, not immune, seeing the monster if it must.
    // An effect of conditions alone passes over a creature immune to all of them.
    private static bool Open(Campaign c, CombatUnit u, CombatUnit from, MonsterSaveAction s, CombatUnit z) =>
        z.Id != u.Id && !z.Withdrawn && !Body(z).Dead && Affects(c, z, s.Effect) && Fits(c, z, s.Area.MaxSize) && (!s.Area.Foes || Opposed(z, u)) &&
        (s.Effect.Damage.Length > 0 || !Npc(z) || s.Effect.Conditions.Any(x => !StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, z), x))) &&
        !Body(z).ActionImmunities.Contains(u.Id + "/" + s.Name) && (!s.Area.Seeing || Sees(c, z, from)) && (s.Spell == 0 || !Globed(c, from, z, s.Spell));
    // Globe of Invulnerability: a spell no higher than it stops, cast from outside, can't reach one within.
    private static bool Globed(Campaign c, CombatUnit from, CombatUnit z, int level) => Board(c).Standard!.Zones.Any(zone =>
        SpellCards.Get(zone.SpellId) is { ZoneGlobe: > 0 } card && level <= card.ZoneGlobe + Above(card, zone.Slot) &&
        Shielded(zone, z.X, z.Y) && !Shielded(zone, from.X, from.Y));
    // An emanation laid around its caster: its cells and the caster's space at their middle.
    private static bool Shielded(StandardZone zone, int x, int y) => Inside(zone, x, y) ||
        x == (zone.Cells.Min(xy => xy[0]) + zone.Cells.Max(xy => xy[0])) / 2 && y == (zone.Cells.Min(xy => xy[1]) + zone.Cells.Max(xy => xy[1])) / 2;
    // Everyone in an area centred on the monster ("space", "emanation"): a death burst, an aura.
    private static CombatUnit[] Around(Campaign c, CombatUnit u, MonsterSaveAction s)
    {
        var b = Board(c); int reach = s.Area.Shape == "space" ? 1 : Math.Max(1, s.Area.Size / 5);
        return b.Units.Where(z => Open(c, u, u, s, z) && Math.Max(Math.Abs(z.X - u.X), Math.Abs(z.Y - u.Y)) <= reach && CombatGeometry.Cover(b, u, z) != 99).ToArray();
    }
    private static (CombatUnit[] Targets, double Worth) Catch(Campaign c, CombatUnit u, MonsterSaveAction s, int x, int y, string? aim = null)
    {
        var b = Board(c); var from = new CombatUnit { Id = u.Id, Team = u.Team, X = x, Y = y, BoardEntityId = u.BoardEntityId, Standard = u.Standard };
        bool Open(CombatUnit z) => StandardCombatEngine.Open(c, u, from, s, z);
        IEnumerable<CombatUnit[]> Sets()
        {
            var a = s.Area; int cells = Math.Max(1, a.Size / 5);
            switch (a.Shape)
            {
                case "one":
                    foreach (var z in b.Units.Where(z => Opposed(from, z) && Standing(z) && Open(z) && CombatGeometry.Distance(from, z) <= a.Range && Sees(c, from, z))) yield return [z];
                    break;
                case "grappled":
                    foreach (var (z, _) in Holds(b).Where(h => h.Hold.SourceId == u.Id && h.Hold.EscapeDc > 0)) if (Open(z)) yield return [z];
                    break;
                case "space" or "emanation":
                    int reach = a.Shape == "space" ? 1 : cells;
                    yield return b.Units.Where(z => Open(z) && Math.Max(Math.Abs(z.X - x), Math.Abs(z.Y - y)) <= reach && CombatGeometry.Cover(b, from, z) != 99).ToArray();
                    break;
                case "sphere":
                    foreach (var center in b.Units.Where(z => Opposed(from, z) && Standing(z) && Open(z) && CombatGeometry.Distance(from, z) <= a.Range && Sees(c, from, z)))
                        yield return b.Units.Where(z => Open(z) && Math.Max(Math.Abs(z.X - center.X), Math.Abs(z.Y - center.Y)) <= cells &&
                            CombatGeometry.Cover(b, center, z) != 99).ToArray();
                    break;
                default:
                    foreach (var shape in a.Shape == "cone" ? Cones(from, cells) : Lines(from, cells, Math.Max(1, a.Width / 5)))
                        yield return b.Units.Where(z => Open(z) && shape.Any(xy => xy[0] == z.X && xy[1] == z.Y) && CombatGeometry.Cover(b, from, z) != 99).ToArray();
                    break;
            }
        }
        // Expected damage, plus the conditions the creature doesn't already have.
        double Each(CombatUnit z) => Average(s.Effect.Damage) * (s.Effect.Save is null ? 1 : s.Effect.Half ? 0.75 : 0.5) + s.Effect.Conditions.Count(x => !Body(z).Conditions.Contains(x)) * 4;
        // Like its attacks, a monster aims at players still standing; one already down is worth nothing to it.
        double Worth(CombatUnit[] set) => set.Sum(z => !Opposed(from, z) ? -Each(z) * 1.5 : Standing(z) ? Each(z) : 0);
        bool Useful(CombatUnit[] set) => set.Any(z => Opposed(from, z) && Standing(z));
        var best = Sets().Where(set => Useful(set) && (aim is null || set.Any(z => z.Id == aim)))
            .OrderByDescending(Worth).FirstOrDefault() ?? (aim is null ? null : Sets().Where(Useful).OrderByDescending(Worth).FirstOrDefault());
        return best is null ? ([], 0) : (best, Worth(best));
    }
    // Cones and lines go out in the eight grid directions. A cone is as wide as it is far; diagonal shapes take the block off the corner.
    private static IEnumerable<int[][]> Cones(CombatUnit p, int length) => Directions.Select(d => d.X != 0 && d.Y != 0
        ? Block(d.X > 0 ? p.X + 1 : p.X - length, d.Y > 0 ? p.Y + 1 : p.Y - length, length)
        : (from step in Enumerable.Range(1, length) from side in Enumerable.Range(-(step / 2), step / 2 * 2 + 1)
            select d.X != 0 ? new[] { p.X + d.X * step, p.Y + side } : new[] { p.X + side, p.Y + d.Y * step }).ToArray());
    private static IEnumerable<int[][]> Lines(CombatUnit p, int length, int width) => Directions.Select(d =>
        (from step in Enumerable.Range(1, length) from side in Enumerable.Range(-(width - 1) / 2, width)
            select d.X != 0 && d.Y != 0 ? new[] { p.X + d.X * step + side, p.Y + d.Y * step } :
                d.X != 0 ? new[] { p.X + d.X * step, p.Y + side } : new[] { p.X + side, p.Y + d.Y * step }).ToArray());
    // The save action worth more than the attack routine from the cell the monster would act from, if any.
    // when: "action", or "bonus" for one that takes its Bonus Action (routine 0: any worth using).
    private static (MonsterSaveAction Action, CombatUnit Aim)? SaveActionPlan(Campaign c, CombatUnit u, int x, int y, double routine, string when = "action")
    {
        var stats = BoardCombat.EnemyProfile(c, u).Stats;
        if (stats is null || (when == "bonus" ? !u.BonusActionAvailable : !u.ActionAvailable)) return null;
        var best = stats.SaveActions.Where(s => s.When == when && Ready(u, s)).Select(s => (Action: s, Catch: Catch(c, u, s, x, y)))
            .Where(p => p.Catch.Targets.Length > 0).OrderByDescending(p => p.Catch.Worth).FirstOrDefault();
        return best.Action is null || best.Catch.Worth <= 0 || best.Catch.Worth < routine ? null : (best.Action, best.Catch.Targets.First(z => Opposed(u, z) && Standing(z)));
    }
    // The spell a monster's queued action would cast now, if it is one and it would land on someone.
    private static MonsterSaveAction? Casting(Campaign c, CombatUnit u, StandardCombatStep step) =>
        BoardCombat.EnemyProfile(c, u).Stats?.SaveActions.FirstOrDefault(a => a.Name == step.MonsterAttack) is { Spell: > 0 } s && Able(u) &&
        (s.When == "bonus" ? u.BonusActionAvailable : u.ActionAvailable) && Ready(u, s) && Catch(c, u, s, u.X, u.Y, step.TargetId).Targets.Length > 0 ? s : null;
    private void UseSaveAction(Campaign c, CombatUnit u, StandardCombatStep step)
    {
        var npc = BoardCombat.EnemyProfile(c, u); var s = npc.Stats?.SaveActions.FirstOrDefault(a => a.Name == step.MonsterAttack);
        bool bonus = s?.When == "bonus";
        if (s is null || !Able(u) || !(bonus ? u.BonusActionAvailable : u.ActionAvailable) || !Ready(u, s)) return;
        var (targets, _) = Catch(c, u, s, u.X, u.Y, step.TargetId);
        if (targets.Length == 0) return;
        if (bonus) u.BonusActionAvailable = false; else u.ActionAvailable = false;
        if (s.Recharge > 0) Body(u).Spent = [.. Body(u).Spent, s.Name];
        if (s.Uses > 0) Body(u).Used = [.. Body(u).Used, s.Name];
        if (u.BoardEntityId is { } entityId) EncounterConcealment.Reveal(c, entityId);
        Unleash(c, u, s, targets, $"{u.Name}使用{s.Label}", $"{u.Name}使出{s.Label}。");
    }
    // One roll of the action's damage for everyone; each target then saves (players confirm theirs), or with no save it lands.
    private void Unleash(Campaign c, CombatUnit u, MonsterSaveAction s, CombatUnit[] targets, string head, string display)
    {
        var e = s.Effect; var rolled = e.Damage.Select(d => (Rolls: Enumerable.Range(0, d.Count).Select(_ => Roll(d.Die)).ToArray(), Damage: d)).ToArray();
        Add(c, "monster_action", u.Id, head + (e.Save is { } save ? $"（{save.Ability} DC{save.Dc}）" : "") +
            (rolled.Length > 0 ? "：伤害" + string.Join("+", rolled.Select(r => $"{r.Damage.Count}d{r.Damage.Die}[{string.Join(",", r.Rolls)}]{r.Damage.Bonus:+0;-0;''} = {r.Rolls.Sum() + r.Damage.Bonus} {r.Damage.Type}")) : "") +
            "。目标：" + string.Join("、", targets.Select(z => z.Name)) + "。", targets: targets.Select(z => z.Id).ToArray(), displayText: display);
        for (int i = 0; i < targets.Length; i++)
        {
            var parts = rolled.Select(r => new StandardDamagePart(r.Rolls.Sum() + r.Damage.Bonus, MonsterDamageType(c, targets[i], r.Damage))).Where(p => p.Amount > 0).ToArray();
            if (e.Save is null) { Damaged(c, u, targets[i], Land(c, u, targets[i], s.Name, s.Label, e, parts.Select(p => (p.Amount, p.Type)).ToArray())); continue; }
            c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "area-save", ActorId = u.Id, TargetId = targets[i].Id,
                Area = new("", e.Save.Ability, e.Save.Dc, [], e.Half, Monster: new(s.Name, s.Label, e, parts)) });
        }
    }
    private static IEnumerable<MonsterSaveAction> Triggered(Campaign c, CombatUnit u, string when) =>
        Npc(u) && BoardCombat.EnemyProfile(c, u).Stats is { } stats
            ? stats.SaveActions.Where(s => s.When == when && s.Effect.Complete && s.Area.Shape is "emanation" or "space" &&
                (when != "near-turn-start" || s.Effect.Damage.Length == 0 && s.Effect.TurnDamage.Length == 0)) : [];
    // A death burst: as the monster dies, everyone around it saves.
    private void DeathThroes(Campaign c, CombatUnit u)
    {
        foreach (var s in Triggered(c, u, "death"))
            if (Around(c, u, s) is { Length: > 0 } targets) Unleash(c, u, s, targets, $"{u.Name}死亡时触发{s.Label}", $"{u.Name}在死亡时爆发出{s.Label}。");
    }
    // An aura at the end of the monster's turns.
    private void AuraTurnEnd(Campaign c, CombatUnit u)
    {
        if (Body(u).Dead) return;
        // An aura that burns those "of its choice" spares players already down, as the monsters' attacks do.
        foreach (var s in Triggered(c, u, "own-turn-end").Where(s => !s.WhileAble || Able(u)))
            if (Around(c, u, s).Where(z => !s.Area.Foes || Standing(z)).ToArray() is { Length: > 0 } targets) Unleash(c, u, s, targets, $"{u.Name}的{s.Label}", $"{u.Name}的{s.Label}灼伤了周围的人。");
    }
    // A stench or a frightful presence: a creature starting its turn in the area saves. A player dying at 0 HP
    // makes the death save instead; only effects that impose conditions qualify, and those change nothing for them.
    private void AuraTurnStart(Campaign c, CombatUnit z)
    {
        foreach (var u in Board(c).Units.Where(u => u.Id != z.Id && Npc(u) && !Body(u).Dead && !u.Withdrawn).ToArray())
            foreach (var s in Triggered(c, u, "near-turn-start").Where(s => !s.WhileAble || Able(u)))
                if (Around(c, u, s).Contains(z)) Unleash(c, u, s, [z], $"{z.Name}在{u.Name}的{s.Label}中开始回合", $"{z.Name}陷入{u.Name}的{s.Label}。");
    }
}
