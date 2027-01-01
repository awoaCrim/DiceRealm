namespace DiceRealm.Server.Domain;

// Standard-mode operations never enter the historical nonlethal engine. The queue belongs
// to the campaign transaction; it pauses before a player's reaction or required roll.
public sealed partial class StandardCombatEngine(IDice dice)
{
    public const string Mode = "standard-2024";
    public static bool IsStandard(Campaign c) => c.Combat?.Standard is not null;
    public static bool Uses(Campaign c, string kind) => kind == "combat.start"
        ? ContentRuntime.AvailableEncounter(c)?.Mode == Mode : IsStandard(c) && kind.StartsWith("combat.", StringComparison.Ordinal);
    private static CombatState Board(Campaign c) => c.Combat!;
    private static StandardCombatUnit Body(CombatUnit u) => u.Standard!;
    private static CombatUnit Unit(Campaign c, string id) => Board(c).Units.Single(u => u.Id == id);
    private static ContentEncounter Definition(Campaign c) => ContentRuntime.FindEncounter(c, Board(c).DefinitionId)!;
    // Teams: "party" (the players' characters), "enemy" (the encounter's monsters), "ally" (a creature on the party's side run from
    // a stat block: a summoned spirit). Enemy: against the party; Npc: run from a stat block, not a character sheet.
    private static bool Enemy(CombatUnit u) => u.Team == "enemy";
    private static bool Npc(CombatUnit u) => u.Team != "party";
    private static bool Opposed(CombatUnit a, CombatUnit z) => CombatGeometry.Opposed(a, z);
    private static bool Incapacitated(CombatUnit u) => Body(u).Conditions.Any(s => s is "Unconscious" or "Incapacitated" or "Paralyzed" or "Stunned" or "Petrified");
    private static bool Able(CombatUnit u) => !u.Withdrawn && !Body(u).Dead && u.HitPoints > 0 && !Incapacitated(u);
    // Nobody of the party is on their feet and somebody can still be saved: what becomes of them is up to the foes.
    public static bool PartyFallen(Campaign c) => c.Combat is { Status: "active", Standard: not null } b &&
        b.Units.Where(u => !Npc(u)).ToArray() is var party && !party.Any(Standing) && party.Any(Dying);
    private static bool Dying(CombatUnit u) => !u.Withdrawn && !Body(u).Dead && !Body(u).Stable && u.HitPoints == 0;
    private static bool Boundary(CombatState b, CombatUnit u) => Edge(b, u.X, u.Y) || Doorsteps(b).Contains((u.X, u.Y));
    private static int Exhaustion(Campaign c, CombatUnit u) => Npc(u) ? 0 : PartyEngine.CharacterFor(c, u.Id).Exhaustion;
    // Gaseous Form: its Fly Speed and nothing else.
    private static int Speed(Campaign c, CombatUnit u) => Modded(u, m => m.Mist).FirstOrDefault() is { } mist ? mist.Mods!.Fly : Incapacitated(u) && Body(u).Conditions.Any(s => s is "Unconscious" or "Paralyzed" or "Petrified")
        || Turn(u).Rooted || Restrained(u) || Modded(u, m => m.Halted).Any() && !Unhindered(u) || Body(u).Conditions.Contains("Grappled") ? 0 : Math.Max(0, Math.Max(u.Speed, Modded(u, m => m.Fly > 0).Select(h => h.Mods!.Fly).DefaultIfEmpty(0).Max()) - 5 * Exhaustion(c, u) - (HasMasteryEffect(u, "slow") ? 10 : 0) + SpeedMods(u)) *
            (Modded(u, m => m.Hasted).Any() ? 2 : 1) / (Modded(u, m => m.Slowed).Any() && !Unhindered(u) || Modded(u, m => m.Sealed).Any() ? 2 : 1);
    // Slow: once the action or the Bonus Action is spent, the other is gone too.
    private static void Sluggish(CombatUnit u)
    {
        if (Modded(u, m => m.Slowed).Any() && (!u.ActionAvailable && Body(u).AttacksRemaining == 0 || !u.BonusActionAvailable)) u.ActionAvailable = u.BonusActionAvailable = false;
    }
    private static void Dash(Campaign c, CombatUnit u) { u.MovementRemaining += Speed(c, u); Body(u).DashesThisTurn++; }
    // An Invisible creature is not seen (stat blocks here carry no Truesight or Blindsight).
    private static bool Sees(Campaign c, CombatUnit a, CombatUnit z) => KnownTarget(c, a, z) && !Body(a).Conditions.Contains("Blinded") && (z.Standard?.Conditions.Contains("Invisible") != true && z.Standard?.Holds.Any(h => h.Mods?.Invisible == true && h.Found?.Contains(a.Id) != true) != true || a.Standard?.Holds.Any(h => h.Mods?.SeesInvisible == true) == true) && !Obscured(c, a, z) &&
        !EncounterConcealment.IsHidden(c, z.BoardEntityId ?? z.Id) && CombatGeometry.Cover(Board(c), a, z) != 99;
    // Attacking or casting ends a potion's invisibility (MagicItems.Reveal), on the sheet and on the board.
    private static void Reveal(Campaign c, CombatUnit u)
    {
        if (Npc(u)) { Emerge(c, u, "出手"); return; }
        var ch = PartyEngine.CharacterFor(c, u.Id); var shown = MagicItems.Reveal(ch);
        if (ReferenceEquals(shown, ch)) return;
        PartyEngine.SetCharacter(c, u.Id, shown);
        Body(u).Conditions = Body(u).Conditions.Where(x => shown.Conditions.Contains(x) || !ch.Conditions.Contains(x)).ToArray();
        Add(c, "combat.reveal", u.Id, u.Name + "的隐形结束。", displayText: u.Name + "现出身形。");
    }
    private static bool KnownTarget(Campaign c, CombatUnit observer, CombatUnit target) => !Enemy(observer) && LurksFrom(target, observer.Id) ? Senses(c, observer, target) : target.Team != "enemy" || target.BoardEntityId is null ||
        c.Board!.Entities.Single(e => e.Id == target.BoardEntityId).Appearance.Visibility == "player" || EncounterConcealment.KnownTo(c, target.BoardEntityId, observer.Id) || Senses(c, observer, target);
    // Candidate labels are player-facing. Keep mechanical sight/knowledge unchanged.
    private static bool PresentedTarget(Campaign c, CombatUnit observer, CombatUnit target) => !Enemy(observer) && LurksFrom(target, observer.Id) ? Senses(c, observer, target) : target.Team != "enemy" || target.BoardEntityId is null ||
        c.Board!.Entities.Single(e => e.Id == target.BoardEntityId).Appearance.Visibility == "player" || EncounterConcealment.PresentedTo(c, target.BoardEntityId, observer.Id) || Senses(c, observer, target);
    // A fight can break out over somebody already down: they come into it with their death saves, as long as anyone is on their feet.
    public static bool CanStart(Campaign c)
    {
        var living = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => p.Character).ToArray();
        return living.Any(ch => ch.HitPoints > 0) && living.All(ch => ch.Exhaustion < 6 && (ch.HitPoints > 0
            ? ch.Conditions.All(s => s is "Deafened" or "Poisoned" or "Blinded" or "Invisible") : ch.Dying is not null));
    }
    public static ActionChoice[] Choices(Campaign c)
    {
        var own = SeatChoices(c);
        return Absent(c) is { } away ? [.. own, Choice("combat.cover", away.Id, c.SkippedBy is { } by ? by + "代为行动" : "代" + away.Name + "行动", away.Name, "不在桌前",
            "用手里的武器打够得着的敌人，几步能走到就走过去；伤势过半或够不着时闪避。该投的豁免照常投，反应放弃。")] : own;
    }
    // The member the fight waits on (their turn, or a save or reaction asked of them) who is not at the table.
    // A teammate at the table may have the engine act for them, so the fight goes on and they still pull their weight.
    private static CombatUnit? Absent(Campaign c)
    {
        if (!IsStandard(c)) return null;
        var b = Board(c);
        if (b.Status != "active" || !b.Units.Any(u => u.Id == c.ActingActorId && !Npc(u))) return null;
        var wait = b.Standard!.Wait;
        if (wait?.Kind == "missile-allocation") return null;
        var who = b.Units.FirstOrDefault(u => u.Id == (wait?.ActorId ?? b.ActiveActorId));
        return who is null || Npc(who) || Body(who).Dead || c.SkippedBy is null && (who.Id == c.ActingActorId || SeatPresence.Online(c.Id, who.Id)) ? null : who;
    }
    // What the absent member does, as their own choices would: the save asked of them, no reaction, and on their turn what Stand says.
    private Resolution Cover(Campaign c, CombatUnit away)
    {
        var b = Board(c); int before = b.LogSequence; string seat = c.ActingActorId;
        string why = away.Name + (c.SkippedBy is { } by ? "这一轮由" + by + "代为行动。" : "不在桌前，由同伴代为行动。");
        Add(c, "combat.cover", away.Id, why, displayText: why);
        // What they had asked to roll in the fight is answered here: it goes, so nothing stale waits for their return.
        foreach (var roll in c.PendingRolls.Where(r => r.ActorId == away.Id && r.Status == "pending" && r.Action?.Kind.StartsWith("combat.", StringComparison.Ordinal) == true))
            roll.Status = "cancelled";
        c.ActingActorId = away.Id;
        try
        {
            // Everything asked of them until the fight waits on somebody else.
            for (int step = 0; step < 24 && b.Status == "active" && (b.Standard!.Wait?.ActorId ?? b.ActiveActorId) == away.Id; step++)
            {
                var (kind, target) = b.Standard!.Wait?.Kind switch
                {
                    "death" => ("combat.death_save", ""),
                    "area-save" => ("combat.area_save", ""),
                    "concentration" => ("combat.concentration_save", ""),
                    "reaction" or "opportunity" or "strike" or "readied" => ("combat.react", "pass"),
                    null => Stand(c, away),
                    _ => throw Unavailable()
                };
                if (!SeatChoices(c).Concat(kind == "combat.move" ? FarMoves(c) : []).Any(a => a.Kind == kind && a.Target == target)) break;
                ResolveCore(c, kind, target);
                if (kind == "combat.end_turn") break;
            }
        }
        finally { c.ActingActorId = seat; }
        return Result(c, "combat.cover", before);
    }
    // An absent member fights plainly: the weapon in hand (or drawn, when the hands are empty) against the weakest foe it reaches, after a walk nobody can strike at when
    // that brings one within reach. Nothing with a limited number of uses is spent for them; one hurt past half, or with nobody to reach, dodges.
    private static (string Kind, string Target) Stand(Campaign c, CombatUnit p)
    {
        var choices = SeatChoices(c); var b = Board(c);
        CombatUnit? Foe(string id) => b.Units.FirstOrDefault(z => z.Id == id && Opposed(z, p) && Standing(z));
        // A friend bleeding out comes before any foe: whoever is beside them, or can get there without being struck at, sees to the wounds.
        if (choices.FirstOrDefault(a => a.Kind == "combat.stabilize") is { } aid) return ("combat.stabilize", aid.Target);
        if (p.ActionAvailable && b.Units.Where(z => z.Id != p.Id && !Npc(z) && Dying(z)).ToArray() is { Length: > 0 } dying &&
            choices.Where(a => a.Kind == "combat.move").Concat(FarMoves(c)).Where(a => a.Risks is null && a.Target.Split(',') is [var x, var y] &&
                dying.Any(z => Math.Max(Math.Abs(int.Parse(x) - z.X), Math.Abs(int.Parse(y) - z.Y)) == 1)).MinBy(a => a.Feet) is { } rush) return ("combat.move", rush.Target);
        if (!Bloodied(p))
        {
            // With nothing in hand, the hardest hitting melee weapon carried is drawn: that is part of the attack.
            if (p.ActionAvailable && Weapon(c, p) is null && choices.Where(a => a.Kind == "combat.switch" && a.Target.Split(':', 3) is ["assign", var slot, _] && slot.EndsWith("-main", StringComparison.Ordinal))
                    .Select(a => (a.Target, Arm: Profile(PartyEngine.CharacterFor(c, p.Id), a.Target.Split(':', 3)[2], false))).Where(a => a.Arm is { Ranged: false })
                    .MaxBy(a => a.Arm!.Dice * (a.Arm.Die + 1) / 2.0 + a.Arm.Flat) is { Arm: not null } drawn) return ("combat.switch", drawn.Target);
            if (choices.Where(a => a.Kind == "combat.attack" && Foe(a.Target) is not null).MinBy(a => Foe(a.Target)!.HitPoints) is { } blow) return ("combat.attack", blow.Target);
            if (p.ActionAvailable && Weapon(c, p) is { Ranged: false } &&
                choices.Where(a => a.Kind == "combat.move").Concat(FarMoves(c)).Where(a => a.Risks is null && b.Units.Any(z => Opposed(z, p) && Standing(z) && PresentedTarget(c, p, z) && Strikes(c, p, z, a.Target)))
                    .MinBy(a => a.Feet) is { } walk) return ("combat.move", walk.Target);
        }
        return choices.Any(a => a.Kind == "combat.dodge") ? ("combat.dodge", "") : ("combat.end_turn", "");
    }
    private static ActionChoice[] SeatChoices(Campaign c)
    {
        if (!IsStandard(c)) return [];
        var b = Board(c);
        // A character admitted after this battle has no historical unit or recovery action.
        if (b.Status != "active" && !b.Units.Any(u => u.Id == c.ActingActorId)) return [];
        var p = Unit(c, c.ActingActorId);
        ActionChoice[] end = ConcentrationEffects.Current(c, c.ActingCharacter) is not null ?
            [Choice("combat.concentration_end", "", "主动结束专注", p.Name, "不消耗动作、不掷骰", "立即结束当前专注效果；不退还资源。")] : [];
        if (b.Status != "active") return end;
        if (b.Standard!.Wait is { } wait)
        {
            if (wait.ActorId != p.Id) return end;
            if (wait.Kind == "missile-allocation") return MissileChoices(c, p).Concat(end).ToArray();
            if (wait.Kind == "readied") return new ActionChoice[] {
                Choice("combat.react", "attack", "准备好的攻击 / " + Unit(c, wait.TargetId).Name, Unit(c, wait.TargetId).Name, "1 次反应；一次攻击", wait.Description),
                Choice("combat.react", "pass", "不出手", "", "", "")
            }.Concat(end).ToArray();
            if (wait.Kind == "reaction") return Reactions(c, p, Trigger(c), wait.TargetId).Concat([
                Choice("combat.react", "pass", "不用反应", "", "", "")]).Concat(end).ToArray();
            if (wait.Kind == "area-save") return new[] {
                Choice("combat.area_save", "", "区域效果 / 本人豁免", p.Name, "当前法术的对应豁免；无动作消耗", wait.Description)
            }.Concat(end).ToArray();
            if (wait.Kind == "concentration") return new[] {
                Choice("combat.concentration_save", "", "维持专注 / CON豁免", p.Name, "受伤后的专注豁免", wait.Description)
            }.Concat(end).ToArray();
            if (wait.Kind == "death") return [Choice("combat.death_save", "", "进行死亡豁免", p.Name, "开始回合的死亡豁免", "掷 d20：10 以上成功，自然 1 记两次失败，自然 20 恢复 1 点生命；三次成功伤势稳定，三次失败死亡。")];
            if (wait.Kind == "strike") return RiderOptions(c, p, c.StandardCombatFlow!.Steps[0]).Select(o => o.Choice).Concat([
                Choice("combat.react", "pass", "直接结算伤害", "", "", "")]).Concat(end).ToArray();
            if (wait.Kind == "opportunity") return new ActionChoice[]
            {
                Choice("combat.react", "attack", "借机攻击 / " + Unit(c, wait.TargetId).Name, Unit(c, wait.TargetId).Name, "1 次反应；一次近战攻击", wait.Description),
                Choice("combat.react", "pass", "放弃此次借机攻击", Unit(c, wait.TargetId).Name, "不消耗反应、不掷骰", "敌人将继续原移动；这只放弃当前触发。")
            }.Concat(OptionalMastery(c, p, Unit(c, wait.TargetId)) ? new[] {
                Choice("combat.react", "attack/mastery", "借机攻击并使用精通 / " + Unit(c, wait.TargetId).Name, Unit(c, wait.TargetId).Name, "1 次反应；一次近战攻击", MasteryNote(c, p))
            } : []).Concat(end).ToArray();
            return [];
        }
        if (b.ActiveActorId != p.Id) return end;
        var result = new List<ActionChoice>(end);
        if (Able(p))
        {
            result.AddRange(CastOptions(c, p).Select(o => SpellChoice(c, o)));
            if (p.BonusActionAvailable && Modded(p, m => m.Dash).FirstOrDefault() is { } quick)
                result.Add(Choice("combat.quick_dash", "", quick.Label + " / 附赠疾走", p.Name, "1附赠动作", "法术持续期间，增加当前速度的移动额度。"));
            var threats = Threats(c, p);
            foreach (var (x, y) in CombatGeometry.Steps(b, p).Where(s => CombatGeometry.StepCost(b, p, s.X, s.Y) <= p.MovementRemaining))
                result.Add(Step(c, p, x, y, CombatGeometry.StepCost(b, p, x, y), [(x, y)], threats));
            result.AddRange(AttackOptions(c, p).Where(o => o.Reason == "").Select(o => o.Choice));
            result.AddRange(SwitchChoices(c, p));
            result.AddRange(FeatureChoices(c, p));
            // Gaseous Form: no attack of any kind.
            if (Modded(p, m => m.Mist).Any()) result.RemoveAll(a => a.Kind is "combat.attack" or "combat.unarmed" or "combat.shove" or "combat.offhand" or "combat.cleave" or "combat.martial_arts" or "combat.flurry");
            if (p.ActionAvailable)
            {
                result.Add(Choice("combat.search", "", "Search / 搜寻", p.Name, "1 个动作；Wisdom (Perception)", "找出藏着的敌人。"));
                result.Add(Choice("combat.dodge", "", "Dodge / 闪避", p.Name, "1 个动作", "可见攻击具有劣势，DEX豁免优势；失能或速度0时失效。"));
                result.Add(Choice("combat.dash", "", "Dash / 疾走", p.Name, "1 个动作", "本回合增加 " + Speed(c, p) + " 尺移动。"));
                result.Add(Choice("combat.disengage", "", "Disengage / 撤离", p.Name, "1 个动作", "本回合移动不触发借机攻击。"));
                foreach (var z in b.Units.Where(u => !Npc(u) && Dying(u) && CombatGeometry.Reach(b, p, u)))
                    result.Add(HealersKit.Left(PartyEngine.CharacterFor(c, p.Id)) is > 0 and var uses
                        ? Choice("combat.stabilize", z.Id, "急救稳定 / " + z.Name, z.Name, $"1 个 Utilize 动作；医疗包 ×1（剩 {uses} 次）", "不用检定，直接稳定；不恢复HP、不让目标自动起身。")
                        : Choice("combat.stabilize", z.Id, "急救稳定 / " + z.Name, z.Name, "1 个 Help 动作；DC10 Wisdom (Medicine)", "确认后检定；成功稳定，不恢复HP、不让目标自动起身。"));
            }
            foreach (var item in Body(p).DroppedItems.Where(item => CanPickUp(c, p, item) && (FreePick(p, item) || PickAction(p))).DistinctBy(PickTarget))
                result.Add(Choice("combat.pick_up", PickTarget(item), "拾起 / " + (PlayCatalog.Equipment(item.Id)?.Name ?? item.Id), p.Name,
                    FreePick(p, item) ? FreeWeapon : "1 个 Utilize 动作", "掉在脚下的自己的东西，拾起就握在手里。", FreePick(p, item) ? "free" : "action"));
            var ch = c.ActingCharacter;
            if (p.BonusActionAvailable && NaturalActions.ClassLevel(ch, "fighter") > 0 && CharacterEngine.Value(ch, "Second Wind") > 0 && p.HitPoints < p.MaxHitPoints)
                result.Add(Choice("combat.second_wind", "", "Second Wind / 回气", p.Name, "1 附赠动作 + Second Wind ×1", "1d10 + Fighter 职业等级，保持临时HP。"));
            // Haste: one more action each turn, for one attack, a Dash or a Disengage.
            if (!Turn(p).Hasted && Modded(p, m => m.Hasted).FirstOrDefault() is { } haste)
            {
                result.Add(Choice("combat.haste", "attack", haste.Label + " / 一次攻击", p.Name, "加速动作；每回合一次", "额外进行一次攻击。"));
                result.Add(Choice("combat.haste", "dash", haste.Label + " / 疾走", p.Name, "加速动作；每回合一次", "本回合增加 " + Speed(c, p) + " 尺移动。"));
                result.Add(Choice("combat.haste", "disengage", haste.Label + " / 撤离", p.Name, "加速动作；每回合一次", "本回合移动不触发借机攻击。"));
            }
            if (!p.ActionAvailable && !Body(p).ActionSurgeUsed && NaturalActions.ClassLevel(ch, "fighter") >= 2 && CharacterEngine.Value(ch, "Action Surge") > 0)
                result.Add(Choice("combat.action_surge", "", "Action Surge / 动作如潮", p.Name, "Action Surge ×1；每回合一次", "额外一个非 Magic 动作；不重置每回合特性限额。"));
            if (Boundary(b, p) && p.MovementRemaining >= 5)
                result.Add(Choice("combat.retreat", "", "离开棋盘 / 撤退", p.Name, "5 尺移动", "按明确向外一步检查借机攻击；本场敌人不追击区域外角色。"));
        }
        result.Add(Choice("combat.end_turn", "", "结束回合", p.Name, "放弃当前剩余额度", "敌人继续行动；需要玩家回应时暂停，不代玩家掷骰。"));
        return Constrained(c, p, result.ToArray());
    }
    public static bool ExpandedChoice(Campaign c, ActionChoice a) => IsStandard(c) &&
        (FeatureKinds.Contains(a.Kind) || a.Kind is "combat.missile_allocate" or "combat.missile_cast" or "combat.switch" || a.Kind == "combat.attack" && a.Target.StartsWith("mastery/", StringComparison.Ordinal) ||
         a.Kind == "combat.attack" && Weapon(c, Unit(c, c.ActingActorId)) is { } w && !(OldMeleeWeapons.Contains(w.Id) && CanMelee(c, Unit(c, c.ActingActorId), Unit(c, a.Target))) ||
         a.Kind == "combat.react" && a.Target == "attack/mastery" || a.Kind == "combat.cast" &&
         CastOptions(c, Unit(c, c.ActingActorId)).Any(o => o.Key == a.Target && Settled(o.Source.SpellId) is { } card && (card.Darts > 0 || card.Level == 0)));
    private static readonly string[] OldMeleeWeapons = ["club", "greatsword", "quarterstaff", "dagger", "mace", "longsword", "warhammer", "flail", "rapier", "shortsword", "greataxe", "maul"];
    // 2024: equipping a weapon as part of the Attack action includes picking it up, one change between attacks; anything
    // else (a shield), or a second weapon, takes the action.
    private static bool FreePick(CombatUnit p, StandardDroppedItem item) => FreeChange(p) && PlayCatalog.Equipment(item.Id)?.WeaponCategory is { Length: > 0 };
    private static bool PickAction(CombatUnit p) => p.ActionAvailable && Body(p).AttacksRemaining == 0;
    private static string PickTarget(StandardDroppedItem item) => item.Slot is null ? item.Id : item.Slot + ":" + item.Id;
    private static bool CanPickUp(Campaign c, CombatUnit p, StandardDroppedItem item)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); var equipment = PlayCatalog.Equipment(item.Id);
        if (item.Slot is { } slot)
        {
            var l = EquipmentLoadout.Read(ch); var next = EquipmentLoadout.Set(l, slot, item.Id);
            int remaining = Body(p).DroppedItems.Count(d => d.Id == item.Id) - 1;
            int held = EquipmentLoadout.HandSlots.Count(s => s.StartsWith(l.ActiveSet + "-", StringComparison.Ordinal) && EquipmentLoadout.Id(next, s) == item.Id);
            return slot.StartsWith(l.ActiveSet + "-", StringComparison.Ordinal) && EquipmentLoadout.Id(l, slot) == "" &&
                p.X == item.X && p.Y == item.Y && EquipmentLoadout.Validate(ch, next) == "" &&
                (ch.Inventory.SingleOrDefault(i => i.Id == item.Id)?.Quantity ?? 0) >= held + remaining;
        }
        return p.X == item.X && p.Y == item.Y && equipment is not null &&
            ch.Inventory.Any(i => i.Id == item.Id && i.Quantity > 0 && !i.Equipped) &&
            PlayCatalog.EquipmentBlock(ch, equipment, true) == "" &&
            (equipment.WeaponCategory == "" || PlayCatalog.ActiveWeapon(ch) is null);
    }
    // What opened the reaction wait: an attack that hit or darts aimed at the unit ("hit"), or damage it took ("damaged").
    private static string Trigger(Campaign c) => c.StandardCombatFlow!.Steps[0].Kind switch { "damaged" => "damaged", "monster-action" => "cast", "missed" => "missed", _ => "hit" };
    private static ActionChoice[] Reactions(Campaign c, CombatUnit p, string trigger, string foeId) =>
        [.. CastOptions(c, p, trigger, foeId).Select(o => SpellChoice(c, o)), .. ManeuverReactions(c, p, trigger, foeId)];
    private static ActionChoice Choice(string kind, string target, string label, string name, string cost, string note, string? economy = null) => new(kind, target, label,
        new(name, cost, "", note), Economy: economy ?? Economy(kind));
    // What of the turn each kind of choice takes; one that differs from its kind says so where it is offered.
    private static string Economy(string kind) => kind switch
    {
        "combat.move" or "combat.retreat" => "move",
        "combat.react" => "reaction",
        "combat.haste" or "combat.cleave" => "extra",
        "combat.quick_dash" or "combat.second_wind" or "combat.rage" or "combat.offhand" or "combat.martial_arts" or "combat.flurry" or "combat.patient_defense" or
            "combat.step_of_the_wind" or "combat.cunning" or "combat.steady_aim" or "combat.lay_on_hands" or "combat.potion" or "combat.innate_sorcery" or
            "combat.adrenaline_rush" or "combat.inspire" or "combat.maneuver" => "bonus",
        "combat.end_turn" or "combat.concentration_end" or "combat.concentration_save" or "combat.area_save" or "combat.death_save" or "combat.reckless" or
            "combat.action_surge" or "combat.missile_allocate" => "free",
        _ => "action"
    };
    private static string CoverText(CombatState b, CombatUnit p, CombatUnit z) => CombatGeometry.Cover(b, p, z) switch
    { 2 => " 目标半掩护：AC/DEX豁免+2。", 5 => " 目标四分之三掩护：AC/DEX豁免+5。", 99 => " 全掩护，不能直接攻击。", _ => " 无掩护。" };
    // The rolls a player makes by hand in a fight: initiative, and a death save. Every other die falls with the action itself;
    // what a seat would spend on it is chosen beforehand (ActionRequest.Use).
    public static string? RollDescription(Campaign c, Intent action) => Uses(c, action.Kind) ? action.Kind switch
    {
        "combat.start" => "标准致命遭遇：全队分别确认后掷先攻；可能受到致命伤害、倒地与死亡。",
        "combat.death_save" => "本人确认后进行此次死亡豁免；放弃投掷请求不会消除仍需处理的伤势。",
        _ => null
    } : null;
    // The d20 a seat's own action makes, for what it may spend on it (RollAids): an attack roll, or its save or check.
    public static (string Test, bool HasDc)? AidedTest(Campaign c, Intent action) => !Uses(c, action.Kind) || !CombatEngine.InCombat(c) ? null : action.Kind switch
    {
        "combat.attack" or "combat.unarmed" or "combat.martial_arts" or "combat.flurry" or "combat.offhand" or "combat.cleave" => ("attack", true),
        "combat.react" when action.Target is "attack" or "attack/mastery" => ("attack", true),
        "combat.cast" when CastOptions(c, Unit(c, c.ActingActorId)).FirstOrDefault(o => o.Key == action.Target) is { } cast && Settled(cast.Source.SpellId) is { } card &&
            (card.Attack != "" || card.Weapon is { Strike: true }) => ("attack", true),
        "combat.concentration_save" or "combat.area_save" or "combat.death_save" => ("save", true),
        "combat.stabilize" when HealersKit.Left(c.ActingCharacter) == 0 => ("ability", true),
        "combat.search" => ("ability", false),
        _ => null
    };
    // A save forced on a character waits for its player only while there is something to spend on it.
    private static bool SaveIsAnswered(Campaign c, CombatUnit u) => RollAids.Offered(c, PartyEngine.CharacterFor(c, u.Id), "save", true).Length > 0;
    public static RollPreview? PreviewRoll(Campaign c, Intent action)
    {
        if (action.Kind != "combat.death_save" || !Uses(c, action.Kind) || !CombatEngine.InCombat(c)) return null;
        var ch = c.ActingCharacter;
        return new("", "Death Saving Throw", "save", -ch.D20Penalty + WearableEquipment.SaveBonus(ch), "normal", true, 10, false,
            Parts: [.. new RollPart[] { new("equipment", WearableEquipment.SaveBonus(ch)), new("exhaustion", -2 * ch.Exhaustion), new("ordeal", -ch.Ordeal) }.Where(x => x.Value != 0)]);
    }
    public Resolution Resolve(Campaign c, string kind, string target)
    {
        bool writeBoard = kind == "combat.start" || CombatEngine.InCombat(c);
        var result = ResolveCore(c, kind, target);
        if (writeBoard) BoardCombat.Commit(c);
        return result;
    }
    private Resolution ResolveCore(Campaign c, string kind, string target)
    {
        if (kind == "combat.start")
        {
            if (ContentRuntime.AvailableEncounter(c)?.Mode != Mode || !CanStart(c)) throw Unavailable();
            Start(c);
            // The one who rolled sees their own initiative as the roll's result.
            var started = Result(c, kind, 0);
            return started with { Check = started.CombatLog?.FirstOrDefault(e => e.Kind == "initiative" && e.ActorId == c.ActingActorId)?.Check };
        }
        if (kind == "combat.cover") return Absent(c) is { } away && away.Id == target ? Cover(c, away) : throw Unavailable();
        if (!SeatChoices(c).Concat(kind == "combat.move" ? FarMoves(c) : []).Any(a => a.Kind == kind && a.Target == target)) throw Unavailable();
        var b = Board(c); var p = Unit(c, c.ActingActorId); int before = b.LogSequence;
        bool planEdit = IsUnpaidMissilePlan(c, new(kind, target));
        switch (kind)
        {
            case var feature when FeatureKinds.Contains(feature): ResolveFeature(c, p, kind, target); break;
            case "combat.move":
                SetTurn(p, t => t with { CleaveFrom = "" });
                var xy = target.Split(',').Select(int.Parse).ToArray();
                Walk(c, p, xy[0], xy[1]); break;
            case "combat.retreat":
                var exit = Exit(b, p);
                Queue(c, new() { Kind = "retreat", ActorId = p.Id, X = exit.X, Y = exit.Y }); break;
            case "combat.switch": Switch(c, p, target); break;
            case "combat.attack":
                SpendAttack(c, p);
                Attack(c, p, Unit(c, target.StartsWith("mastery/", StringComparison.Ordinal) ? target[8..] : target), false, target.StartsWith("mastery/", StringComparison.Ordinal)); break;
            case "combat.react":
                var wait = b.Standard!.Wait!;
                var step = c.StandardCombatFlow!.Steps[0];
                b.Standard.Wait = null;
                if (wait.Kind == "reaction")
                {
                    string? maneuver = target.StartsWith("maneuver/", StringComparison.Ordinal) ? target["maneuver/".Length..] : null;
                    var selected = target == "pass" || maneuver is not null ? null : CastOptions(c, p, Trigger(c), wait.TargetId).Single(o => o.Key == target);
                    if (step.Kind == "missile-shield") step.Reacted = [p.Id];
                    if (step.Kind == "monster-action") step.Reacted = [.. step.Reacted, p.Id];
                    if (step.Kind is "damaged" or "missed") c.StandardCombatFlow.Steps.RemoveAt(0);
                    if (maneuver is not null) ReactManeuver(c, p, step, maneuver);
                    else if (selected is not null) React(c, p, selected);
                    else Add(c, kind, p.Id, "放弃反应，继续原触发，未消耗反应/法术资源。", target: wait.TargetId, displayText: p.Name + "放弃反应。");
                }
                else if (wait.Kind == "readied")
                {
                    c.StandardCombatFlow.Steps.RemoveAt(0); Body(p).Readied = false;
                    if (target == "attack") { p.ReactionAvailable = false; Attack(c, p, Unit(c, wait.TargetId), false); }
                    else Add(c, kind, p.Id, "放弃准备好的攻击，未消耗反应。", target: wait.TargetId, displayText: p.Name + "没有出手。");
                }
                else if (wait.Kind == "strike")
                {
                    if (target == "pass") step.Reacted = [.. step.Reacted, p.Id];
                    else UseRider(c, p, step, target);
                }
                else
                {
                    step.Reacted = [.. step.Reacted, p.Id];
                    if (target is "attack" or "attack/mastery") { p.ReactionAvailable = false; Attack(c, p, Unit(c, wait.TargetId), true, target == "attack/mastery"); }
                    else Add(c, kind, p.Id, "放弃当前借机攻击，未消耗反应、未掷骰。", target: wait.TargetId,
                        displayText: p.Name + "放弃对" + Unit(c, wait.TargetId).Name + "的借机攻击。");
                }
                break;
            case "combat.cast": Cast(c, p, target); break;
            case "combat.missile_allocate": AllocateMissile(c, p, target); break;
            case "combat.missile_cast": ReleaseMissiles(c, p); break;
            case "combat.quick_dash": p.BonusActionAvailable = false; Dash(c, p); Add(c, kind, p.Id, Modded(p, m => m.Dash).First().Label + "期间使用附赠动作疾走。", displayText: p.Name + "加快脚步疾走。"); break;
            case "combat.area_save": AreaSave(c); break;
            case "combat.concentration_save": ConcentrationSave(c, p); break;
            case "combat.concentration_end":
                EndConcentration(c, p);
                if (b.Standard!.Wait is { Kind: "concentration" } cw && cw.ActorId == p.Id)
                { c.StandardCombatFlow!.Steps.RemoveAt(0); b.Standard.Wait = null; }
                break;
            case "combat.death_save":
                b.Standard!.Wait = null; DeathSave(c, p); break;
            case "combat.stabilize":
                p.ActionAvailable = false; Stabilize(c, p, Unit(c, target)); break;
            case "combat.search":
                p.ActionAvailable = false;
                var search = Aided(c, p, CheckDice(c, p, new RulesEngine(dice).SheetTest(c.ActingCharacter, new("", "", "wisdom", "Perception", 0, false), "normal", Lucky(c, p))
                    with { HasDc = false, Dc = 0, Success = false, DifficultyClasses = EncounterConcealment.Difficulties(c) }));
                if (RuntimeEncounters.Current(c) is { } prepared) EncounterConcealment.Search(c, prepared.Definition.Id, b.Id + ":" + b.Standard!.TurnSerial + ":" + b.LogSequence, search.Total);
                Add(c, kind, p.Id, "消耗1个Search动作完成搜寻。", check: search, displayText: p.Name + "搜寻周围。");
                foreach (var foe in b.Units.Where(z => Lurks(z) && Standing(z) && search.Total >= HiddenBy(z)!.Dc).ToArray()) Find(c, p, foe);
                break;
            case "combat.pick_up":
                var ch = c.ActingCharacter;
                var dropped = Body(p).DroppedItems.First(item => PickTarget(item) == target && CanPickUp(c, p, item));
                bool freely = FreePick(p, dropped); string pickedUp = PlayCatalog.Equipment(dropped.Id)?.Name ?? dropped.Id;
                if (freely) Body(p).WeaponSwitched = true; else p.ActionAvailable = false;
                c.ActingCharacter = dropped.Slot is { } droppedSlot
                    ? EquipmentLoadout.Commit(ch, EquipmentLoadout.Set(EquipmentLoadout.Read(ch), droppedSlot, dropped.Id))
                    : PlayCatalog.SetEquipment(ch, dropped.Id, true);
                var remaining = Body(p).DroppedItems.ToList(); remaining.Remove(dropped); Body(p).DroppedItems = remaining.ToArray();
                CharacterEngine.Sync(c);
                Add(c, kind, p.Id, p.Name + "拾起 " + pickedUp + (freely ? "，作为 Attack 动作的一部分。" : "，消耗 Utilize 动作。"), displayText: p.Name + "拾起" + pickedUp + "。"); break;
            case "combat.dodge": p.ActionAvailable = false; p.Dodging = true; Add(c, kind, p.Id, p.Name + "采取闪避。", displayText: p.Name + "采取闪避，留意来袭的攻击。"); break;
            case "combat.dash": p.ActionAvailable = false; Dash(c, p); Add(c, kind, p.Id, "Dash 增加移动额度。", displayText: p.Name + "疾走。"); break;
            case "combat.disengage": p.ActionAvailable = false; p.Disengaging = true; Add(c, kind, p.Id, "本回合移动不触发借机攻击。", displayText: p.Name + "谨慎撤离，避开借机攻击。"); break;
            case "combat.action_surge":
                CharacterEngine.Change(c, "Action Surge", -1); Body(p).ActionSurgeUsed = true; p.ActionAvailable = true; p.SurgeAction = true;
                Body(p).AttacksRemaining = 0; Add(c, kind, p.Id, "消耗 Action Surge ×1，获得额外非 Magic 动作。", displayText: p.Name + "奋力再行动一次。"); break;
            case "combat.haste":
                SetTurn(p, t => t with { Hasted = true });
                if (target == "attack") { Body(p).AttacksRemaining++; Add(c, kind, p.Id, "加速动作：额外一次攻击。", displayText: p.Name + "身形一闪，又出一击。"); }
                else if (target == "dash") { Dash(c, p); Add(c, kind, p.Id, "加速动作：Dash 增加移动额度。", displayText: p.Name + "飞快地疾走。"); }
                else { p.Disengaging = true; Add(c, kind, p.Id, "加速动作：本回合移动不触发借机攻击。", displayText: p.Name + "迅捷地撤离。"); }
                break;
            case "combat.second_wind":
                p.BonusActionAvailable = false; CharacterEngine.Change(c, "Second Wind", -1);
                int die = Roll(10), level = NaturalActions.ClassLevel(c.ActingCharacter, "fighter");
                int healed = Heal(c, p, die + level);
                Add(c, kind, p.Id, $"Second Wind：d10 [{die}] + Fighter {level}，实际恢复 {healed} HP。", displayText: $"{p.Name}回气，恢复{healed}点生命。"); break;
            case "combat.end_turn":
                Add(c, kind, p.Id, "结束当前回合。", displayText: p.Name + "结束回合。");
                Queue(c, new() { Kind = "advance", ActorId = p.Id }); break;
        }
        // Opening, editing or cancelling a Magic Missile plan spends nothing and changes no one: its
        // record stays in the battle log but is not a story beat. The paid cast narrates the volley.
        if (planEdit) PassOver(c, before);
        Sluggish(p);
        if (!Finish(c)) Continue(c);
        // A hit waiting for its rider is told once, with the damage.
        if (b.Standard!.Wait?.Kind == "strike") PassOver(c, before);
        return Result(c, kind, before);
    }
    private static Resolution Result(Campaign c, string kind, int before)
    {
        var entries = Board(c).Log.Where(e => e.Sequence > before).ToArray();
        return new("resolved", kind, string.Join("\n", entries.Select(e => e.Text)), null, ["combat:" + Board(c).Status], CombatLog: entries);
    }
    private static GameException Unavailable() => new("action_unavailable", "当前触发、席位、装备、目标或回合资源不允许此标准战斗行动。", 409);
    private int Roll(int sides)
    {
        int value = dice.Roll(sides);
        return value >= 1 && value <= sides ? value : throw new InvalidOperationException("Invalid dice source.");
    }
    private static void Queue(Campaign c, StandardCombatStep step) => c.StandardCombatFlow!.Steps.Add(step);
    private static void Add(Campaign c, string kind, string actor, string text, AttackRoll? attack = null, DiceCheck? check = null,
        string? target = null, string[]? targets = null, string displayText = "", int? feet = null, CombatMark? cue = null)
    {
        var b = Board(c);
        var involved = CombatPresentation.Involved(actor, target, targets);
        var audience = CombatPresentation.Audience(c, involved);
        b.Log.Add(new(++b.LogSequence, b.Round, kind, actor, text, attack, Check: check, Audience: audience,
            Presentation: CombatPresentation.Capture(c, displayText, involved, audience, cue), Feet: feet));
        if (b.Log.Count > 200) b.Log.RemoveRange(0, b.Log.Count - 200);
    }
}
