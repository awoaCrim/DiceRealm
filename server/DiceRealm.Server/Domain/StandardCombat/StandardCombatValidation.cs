namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    public static void ValidateState(Campaign c)
    {
        static void Require(bool valid)
        {
            if (!valid) throw new GameException("invalid_standard_combat", "标准战斗记录不完整或版本不受支持；保留原存档，请恢复一致备份或检查记录。", 409);
        }
        ConcentrationEffects.Validate(c);
        BoardCombat.ValidateState(c);
        var b = c.Combat;
        if (b?.Standard is null)
        {
            Require(c.StandardCombatFlow is null && (b?.Units?.All(u => u?.Standard is null) ?? true));
            return;
        }
        Require(b.Standard.SchemaVersion == 1 && b.Standard.TurnSerial > 0 && b.Round >= 1 &&
            b.Status is "active" or "victory" or "defeated" or "retreated" or "truce" &&
            (b.BoardLayout is null ? b.Width == 7 && b.Height == 5 || b.Width == BoardCombat.OpenWidth && b.Height == BoardCombat.OpenHeight : b.Width == b.BoardLayout.Width && b.Height == b.BoardLayout.Height) && b.CellFeet == 5);
        Require(b.Cells is not null && b.Cells.Length <= b.Width * b.Height && b.Cells.All(cell => cell is not null && CombatGeometry.Inside(b, cell.X, cell.Y) &&
            MapTerrain.Kinds.Contains(cell.Terrain)) && b.Cells.Select(cell => (cell.X, cell.Y)).Distinct().Count() == b.Cells.Length);
        Require(b.Standard.Zones is not null && b.Standard.Zones.Length <= 8 && b.Standard.Zones.All(z => z is not null && SpellCards.All.TryGetValue(z.SpellId, out var ground) && ground.Lasting &&
            b.Units.Any(u => u.Id == z.CasterId && !Npc(u)) && z.Cells is { Length: >= 1 and <= 2500 } && z.Slot is >= 0 and <= 9 && (z.Struck ?? []).Length <= 64 && z.Cells.All(xy => xy is { Length: 2 }) &&
            z.Dc is >= 0 and <= 30 && (ground.Concentration ? z.RoundsLeft == 0 : z.RoundsLeft is > 0 and <= 14400) && z.Since is >= 0 && z.Since <= b.Standard.TurnSerial &&
            (z.Type == "" || ground.DamageChoices.Contains(z.Type)) && (z.X == -1 && z.Y == -1 || CombatGeometry.Inside(b, z.X, z.Y) || ground.ZoneDrift > 0)) &&
            b.Standard.Zones.Where(z => z.RoundsLeft == 0).Select(z => z.CasterId).Distinct().Count() == b.Standard.Zones.Count(z => z.RoundsLeft == 0));
        Require(b.Log is not null && b.Log.Count <= 200 && b.Log.All(e => e is not null && (e.Audience is null ||
            e.Audience.Distinct().Count() == e.Audience.Length && e.Audience.All(id => PartyEngine.Characters(c, true).Any(p => p.Id == id)))));
        var flow = c.StandardCombatFlow;
        Require(flow is not null && flow.SchemaVersion == 1 && flow.Steps is not null && flow.Steps.Count <= 64 &&
            (flow.NarratedThrough is null || flow.NarratedThrough >= 0 && flow.NarratedThrough <= b.LogSequence));
        Require(b.Units is { Length: >= 2 } && b.Units.Count(u => u.Team != "ally") <= BoardCombat.MaximumUnits && b.Units.Count(u => u.Team == "ally") <= 12 && b.Units.All(u => u is not null && u.Standard is not null) &&
            b.TurnOrder is not null && b.TurnOrder.Length == b.Units.Length && b.Units.Select(u => u.Id).Distinct().Count() == b.Units.Length &&
            b.TurnOrder.Distinct().Count() == b.Units.Length && b.TurnOrder.All(id => b.Units.Any(u => u.Id == id)));
        var definition = ContentRuntime.FindEncounter(c, b.DefinitionId);
        Require(definition is not null && definition.Mode == Mode && !definition.Nonlethal);
        foreach (var u in b.Units!)
        {
            var state = u.Standard!;
            Require(!state.Ethereal || u.Withdrawn);
            Require(u.Id is { Length: > 0 } && u.Team is "party" or "enemy" or "ally" && (u.Team == "ally") == (state.Summon is not null) && (state.Half is not { } half || u.Team == "enemy" && SizeOrder.Contains(half.Size) &&
                (half.From is null || b.Units.Any(x => x.Id == half.From && x.Standard!.Half is { From: null }))) && CombatGeometry.Inside(b, u.X, u.Y) &&
                u.HitPoints >= 0 && u.HitPoints <= u.MaxHitPoints && u.MaxHitPoints > 0 && state.TemporaryHitPoints >= 0 &&
                state.DeathSuccesses is >= 0 and <= 2 && state.DeathFailures is >= 0 and <= 4 && state.AttacksRemaining is >= 0 and <= 8 && state.DashesThisTurn is >= 0 and <= 4 && state.SlotSpentTurn >= 0 && state.SlotSpentTurn <= b.Standard.TurnSerial &&
                state.Conditions is not null && state.Conditions.All(x => x is "Dead" or "Unconscious" or "Incapacitated" or "Paralyzed" or "Prone" or "Poisoned" or "Blinded" or "Deafened" or "Stunned" or "Restrained" or "Grappled" or "Frightened" or "Charmed" or "Petrified") &&
                state.Conditions.Distinct().Count() == state.Conditions.Length && state.DroppedItems is not null && state.DroppedItems.Length <= 24 &&
                state.DroppedItems.All(x => x is not null && x.Id is { Length: > 0 } && (x.Slot is null || EquipmentLoadout.HandSlots.Contains(x.Slot)) && CombatGeometry.Inside(b, x.X, x.Y)));
            Require(state.MasteryEffects is not null && state.MasteryEffects.Length <= 28 && state.MasteryEffects.All(e => e is not null &&
                e.Kind is "sap" or "slow" or "vex" or "help" && b.Units.Any(a => a.Id == e.SourceId && !Npc(a) && a.Id != u.Id) &&
                (e.Kind == "vex" ? e.TurnEndsRemaining is 1 or 2 : e.TurnEndsRemaining == 0)) &&
                state.MasteryEffects.Select(e => (e.Kind, e.SourceId)).Distinct().Count() == state.MasteryEffects.Length);
            Require(state.Leap is null || !Npc(u) && SpellCards.All.TryGetValue(state.Leap.SpellId, out var orb) && orb.Leap > 0 && b.Units.Any(x => x.Id == state.Leap.FromId) &&
                state.Leap.Remaining is >= 0 and <= 9 && state.Leap.Slot is >= 1 and <= 9 && Rules.DamageTypes.Contains(state.Leap.Type) && state.Leap.Struck is { Length: >= 1 and <= 10 });
            // Monster and spell effects: each hold names a present source and keeps its conditions on the creature.
            Require(state.Holds is { Length: <= 12 } && state.Holds.All(h => h is not null && b.Units.Any(a => a.Id == h.SourceId && (Npc(a) || SpellCards.All.ContainsKey(h.Action) || h.Action is ChannelDivinity.Turn or Lethargy or HideAction or GrappleAction || h.Action.StartsWith(RulingAction, StringComparison.Ordinal) || Maneuvers.All.ContainsKey(h.Action))) &&
                h.Label is { Length: > 0 and <= 120 } && h.Action is { Length: > 0 and <= 120 } &&
                h.Conditions is { Length: <= 4 } && (h.Conditions.Length > 0 || h.Mods is not null || h.TurnDamage is { Length: > 0 }) && Rules.Valid(h.Mods) &&
                h.Conditions.All(x => Rules.Conditions.Contains(x) && state.Conditions!.Contains(x)) &&
                h.Ends is "" or "target-turn-end" or "target-turn-start" or "source-turn-start" or "source-turn-end" or "repeat" or "repeat-start" or "repeat-source-start" or "target-turn-end-save" or "repeat-unseen" or "repeat-three" or "spell" && h.Since >= 0 && h.Since <= b.Standard.TurnSerial &&
                h.Passed is >= 0 and < 3 && h.Failed is >= 0 and < 3 && (h.Ends is "repeat" or "repeat-start" or "target-turn-end-save" or "repeat-unseen" or "repeat-three" ? Rules.AbilityNames.Contains(h.Ability) && h.Dc is >= 5 and <= 30 : true) &&
                (h.Found is null || h.Action == HideAction && h.Found.Length > 0 && h.Found.All(id => b.Units.Any(a => a.Id == id && !Npc(a)))) && h.EscapeDc is 0 or >= 5 and <= 30 && h.RoundsLeft is >= 0 and <= 14400 && (h.TurnDamage is null or { Length: <= 2 }) && h.TurnDamageAt is "" or "start" or "end" or "source" or "failed") &&
                state.Spent is { Length: <= 8 } && state.Used is { Length: <= 40 } && state.ActionImmunities is { Length: <= 40 } &&
                (state.Spent.Length + state.Used.Length == 0 || Npc(u) && BoardCombat.EnemyProfile(c, u).Stats is { } own &&
                    state.Spent.All(n => own.SaveActions.Any(a => a.Name == n && a.Recharge > 0)) &&
                    state.Used.All(n => n == "Legendary Resistance" ? state.Used.Count(x => x == n) <= own.Features.LegendaryResistance : n == own.Features.Rampage?.Name || own.SaveActions.Any(a => a.Name == n && a.Uses > 0))));
            Require(state.RageTurnEnds is >= 0 and <= 2 && (!Npc(u) || state.RageTurnEnds == 0) && (state.Turn is null || state.Turn.Flurry is >= 0 and <= 3 &&
                state.Turn.CleaveFrom is not null && (state.Turn.CleaveFrom == "" || b.Units.Any(z => z.Id == state.Turn.CleaveFrom))));
            Require((!state.Stable || u.HitPoints == 0 && !state.Dead && state.DeathFailures == 0 && state.DeathSuccesses == 0) &&
                (!state.Dead || u.HitPoints == 0 && state.Conditions!.Contains("Dead")) &&
                (!state.ZeroHitPointUnconscious || u.HitPoints == 0 && state.Conditions!.Contains("Unconscious")) &&
                (u.HitPoints != 0 || state.Conditions!.Contains("Unconscious")));
            Require(state.Fleeing is null || Enemy(u) && state.Fleeing.Length <= 120);
            if (Enemy(u))
            {
                Require(definition!.Enemies.Any(e => e.Id == (b.BoardLayout is null ? state.Half?.From ?? u.Id : BoardCombat.EnemyProfile(c, u).Id)));
                var enemy = BoardCombat.EnemyProfile(c, u);
                Require(enemy.Tactic != "ranged" || StandardMonsters.CanShoot(enemy));
            }
            else if (state.Summon is { } summon)
            {
                // A summon's stat block is its spell's form at the slot it was cast with, and its caster a party member in the fight.
                Require(SpellCards.All.TryGetValue(summon.SpellId, out var card) && card.Summon is { } spell && spell.Forms.Any(f => f.Id == summon.Form) &&
                    summon.Slot is >= 1 and <= 9 && summon.Slot >= card.Level && summon.Profile.Id == u.Id && summon.Profile.Stats is { } stats && stats.Valid() &&
                    u.MaxHitPoints == stats.HitPoints && u.ArmorClass == stats.ArmorClass && (summon.Profile.Tactic is null or "ranged") &&
                    b.Units.Any(p => p.Id == summon.CasterId && p.Team == "party"));
            }
            else
            {
                Require(PartyEngine.Characters(c, true).Any(p => p.Id == u.Id));
                var ch = PartyEngine.CharacterFor(c, u.Id);
                // Closed boards are historical, except stable recovery explicitly updates both.
                if (b.Status == "active") Require(ch.HitPoints == u.HitPoints && ch.TemporaryHitPoints == state.TemporaryHitPoints && ch.Conditions.SequenceEqual(state.Conditions!));
                if (b.Status == "active") Require(state.DroppedItems!.GroupBy(item => item.Id).All(g => ch.Inventory.Any(i => i.Id == g.Key && i.Quantity >= g.Count())));
            }
        }
        foreach (var step in flow!.Steps!)
        {
            Require(step is not null && step.Kind is "move" or "retreat" or "attack" or "advance" or "hit" or "concentration" or "area-save" or "missile-allocation" or "missile-shield" or "missile-impact" or "monster-action" or "damaged" or "missed" or "readied" && b.Units.Any(u => u.Id == step.ActorId) &&
                step.Reacted is not null && step.Reacted.Length <= b.Units.Length && step.Reacted.Distinct().Count() == step.Reacted.Length && step.Reacted.All(id => b.Units.Any(u => u.Id == id)));
            if (step!.Kind is "attack" or "hit" or "concentration" or "area-save" or "missile-allocation" or "missile-shield" or "missile-impact" or "monster-action" or "damaged" or "missed" or "readied") Require(b.Units.Any(u => u.Id == step.TargetId));
            // A player who took damage from a creature, waiting to answer it.
            if (step.Kind is "damaged" or "missed" or "readied") Require(Enemy(Unit(c, step.ActorId)) && !Npc(Unit(c, step.TargetId)));
            if (step.Kind == "attack")
            {
                var attacker = Unit(c, step.ActorId);
                Require(Npc(attacker) && StandardMonsters.Attacks(BoardCombat.EnemyProfile(c, attacker)).Any(a => a.Name == step.MonsterAttack));
            }
            else if (step.Kind == "monster-action")
                Require(Npc(Unit(c, step.ActorId)) && BoardCombat.EnemyProfile(c, Unit(c, step.ActorId)).Stats?.SaveActions.Any(a => a.Name == step.MonsterAttack) == true);
            else Require(step.MonsterAttack is null);
            if (step.Kind == "hit")
            {
                var strike = step.Strike;
                Require(strike is not null && strike.Dice is >= 0 and <= 40 && (strike.Dice == 0 ? strike.Die == 0 : strike.Die is 4 or 6 or 8 or 10 or 12) &&
                    strike.AbilityModifier is >= -5 and <= 10 && (!strike.UseMastery || !Npc(Unit(c, step.ActorId)) && OptionalMastery(c, Unit(c, step.ActorId), Unit(c, step.TargetId), strike.Arm)) &&
                    (strike.Extra is null || strike.Extra.Length <= 8 && strike.Extra.All(e => e is not null && e.Name is { Length: > 0 and <= 120 } && e.Dice is >= 0 and <= 20 &&
                        (e.Dice == 0 ? e.Die == 0 : e.Die is 4 or 6 or 8 or 10 or 12 or 20) && e.Flat is >= -10 and <= 40 && Rules.DamageTypes.Contains(e.DamageType))) &&
                    Rules.DamageTypes.Contains(strike.DamageType) && strike.Roll is not null);
                var roll = strike!.Roll!;
                Require(roll.Rolls is { Length: 1 or 2 } && roll.Rolls.All(n => n is >= 1 and <= 20) && roll.Rolls.Contains(roll.Selected) &&
                    roll.Total == roll.Selected + roll.Modifier && roll.DamageRolls is { Length: 0 } && roll.AlternateRolls is { Length: 0 } && roll.EffectiveDice is { Length: 0 });
                var attacker = Unit(c, step.ActorId);
                // An enemy's strike names one of its stat block's attacks; a player's, its weapon, spell or nothing for plain melee.
                if (Npc(attacker))
                    Require(StandardMonsters.Attacks(BoardCombat.EnemyProfile(c, attacker)).Any(a => a.Label == strike.Name && a.Name == strike.Arm) && strike.Mode is null or "ranged" &&
                        strike.SpellId is null && !strike.Savage && !strike.GreatWeaponFighting && strike.GrazeDamage == 0 && !strike.UseMastery && strike.AbilityModifier == 0 &&
                        roll.Mode is "normal" or "advantage" or "disadvantage" && roll.Rolls.Length == (roll.Mode == "normal" ? 1 : 2) &&
                        roll.Selected == (roll.Mode == "advantage" ? roll.Rolls.Max() : roll.Mode == "disadvantage" ? roll.Rolls.Min() : roll.Rolls[0]) &&
                        (!roll.Critical || roll.Hit) && roll.Damage == 0 && !roll.Graze);
                else Require(strike.Mode is null && strike.SpellId is null && strike.Name is null ||
                    (strike.Mode is null or "ranged" or "thrown") && strike.Name is { Length: > 0 } && (strike.SpellId is null || Settled(strike.SpellId)?.Attack is "melee" or "ranged") &&
                    strike.Explode is >= 0 and <= 5 && strike.Slot is >= 0 and <= 9);
            }
            else Require(step.Strike is null);
            if (step.Kind == "area-save")
            {
                var area = step.Area;
                // A monster's save: an action of its stat block that calls for this save, with damage already rolled.
                if (area?.Monster is { } m)
                {
                    var stats = Npc(Unit(c, step.ActorId)) ? BoardCombat.EnemyProfile(c, Unit(c, step.ActorId)).Stats : null;
                    // Or a cleric's Channel Divinity, the effect exactly as the class makes it.
                    string? channel = stats is not null ? null : System.Text.Json.JsonSerializer.Serialize(m.Action == ChannelDivinity.Spark ? ChannelDivinity.SparkEffect(area.Dc) :
                        m.Action == ChannelDivinity.Turn ? ChannelDivinity.TurnEffect(area.Dc) : null);
                    Require(area.SpellId == "" && area.Parts.Length == 0 && area.CoverBonus == 0 && area.Slot == 0 &&
                        (stats is not null ? stats.Attacks.Any(a => a.Name == m.Action && a.Label == m.Label && a.Effect?.Save is not null) || stats.SaveActions.Any(a => a.Name == m.Action && a.Label == m.Label)
                            : channel != "null" && channel == System.Text.Json.JsonSerializer.Serialize(m.Effect) && area.Dc == ChannelDivinity.SaveDc(PartyEngine.CharacterFor(c, step.ActorId), "cleric")) &&
                        m.Effect?.Save is { } save && save.Ability == area.Ability && save.Dc == area.Dc && m.Effect.Half == area.HalfOnSave &&
                        m.Damage is { Length: <= 8 } && m.Damage.All(p => p is not null && p.Amount is >= 1 and <= 1000 && Rules.DamageTypes.Contains(p.Type)));
                }
                else Require(area is not null && area.Dc is >= 1 and <= 40 && area.Parts is { Length: <= 3 } && area.Parts.All(p => p is not null && p.Amount is >= 1 and <= 1000 && Rules.DamageTypes.Contains(p.Type)) && area.CoverBonus is 0 or 2 or 5 && area.Slot is >= 0 and <= 9 &&
                    Card(area.SpellId) is { } card && (area.CoverBonus == 0 || card.Save == "dexterity" && !card.NoCover) &&
                        (card.Burst is { } burst ? area.Ability == burst.Save && area.HalfOnSave == burst.Half : area.Ability == card.Save && area.HalfOnSave == card.Half));
                Require(!Npc(Unit(c, step.TargetId)) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, Unit(c, step.TargetId)), area!.Ability) is not null);
            }
            else Require(step.Area is null);
            if (step.Kind is "missile-allocation" or "missile-impact")
            {
                var plan = step.Missiles;
                Require(plan is not null && plan.SourceKey is { Length: 70 } && plan.SourceKey.StartsWith("spell/", StringComparison.Ordinal) &&
                    Card(plan.SpellId) is { Darts: > 0 } darts && plan.SlotLevel is >= 0 and <= 9 && plan.Count == Darts(darts, plan.SlotLevel) && plan.Targets is not null && plan.Targets.Length <= plan.Count && plan.Targets.All(id => b.Units.Any(u => u.Id == id)) &&
                    (step.Kind == "missile-allocation" || plan.Targets.Length == plan.Count) && !Npc(Unit(c, step.ActorId)) && step.TargetId == step.ActorId);
            }
            else Require(step.Missiles is null);
            if (step.Kind == "missile-shield") Require(!Npc(Unit(c, step.TargetId)) &&
                flow.Steps.Any(s => s.Kind == "missile-impact" && s.ActorId == step.ActorId && s.Missiles?.Targets.Contains(step.TargetId) == true));
            if (step.Kind == "concentration") Require(step.SaveDc is >= 10 and <= 30 && step.ActorId == step.TargetId && !Npc(Unit(c, step.ActorId)));
            if (step.Kind == "move") Require(CombatGeometry.Inside(b, step.X, step.Y));
            if (step.Kind == "retreat") Require(((step.X == -1 || step.X == b.Width) && step.Y >= 0 && step.Y < b.Height) ||
                ((step.Y == -1 || step.Y == b.Height) && step.X >= 0 && step.X < b.Width));
        }
        Require(b.Status == "active" ? b.Units.Any(u => u.Id == b.ActiveActorId) : b.ActiveActorId == "" && flow.Steps.Count == 0 && b.Standard.Wait is null);
        if (b.Standard.Wait is { } wait)
        {
            Require(b.Status == "active" && wait.Kind is "death" or "opportunity" or "reaction" or "concentration" or "area-save" or "missile-allocation" or "strike" or "readied" && b.Units.Any(u => u.Id == wait.ActorId && !Npc(u)) &&
                b.Units.Any(u => u.Id == wait.TargetId) && wait.Description is { Length: > 0 and <= 500 });
            var actor = Unit(c, wait.ActorId);
            if (wait.Kind == "death") Require(b.ActiveActorId == actor.Id && Dying(actor) && flow.Steps.Count == 0);
            else if (wait.Kind == "strike") Require(flow.Steps.Count > 0 && flow.Steps[0].Kind == "hit" && flow.Steps[0].ActorId == actor.Id &&
                flow.Steps[0].TargetId == wait.TargetId && !flow.Steps[0].Reacted.Contains(actor.Id) && RiderOptions(c, actor, flow.Steps[0]).Length > 0);
            else if (wait.Kind == "readied") Require(flow.Steps.Count > 0 && flow.Steps[0].Kind == "readied" && flow.Steps[0].TargetId == actor.Id && flow.Steps[0].ActorId == wait.TargetId && Body(actor).Readied);
            else if (wait.Kind == "area-save") Require(flow.Steps.Count > 0 && flow.Steps[0].Kind == "area-save" && flow.Steps[0].TargetId == actor.Id &&
                flow.Steps[0].ActorId == wait.TargetId && !Body(actor).Dead && !actor.Withdrawn);
            else if (wait.Kind == "missile-allocation") Require(flow.Steps.Count == 1 && flow.Steps[0].Kind == "missile-allocation" &&
                flow.Steps[0].ActorId == actor.Id && wait.TargetId == actor.Id && b.ActiveActorId == actor.Id);
            // A spell a monster is casting may be answered by anyone who can (Counterspell), not only its target.
            else if (wait.Kind == "reaction") Require(flow.Steps.Count > 0 && flow.Steps[0].ActorId == wait.TargetId &&
                (flow.Steps[0].Kind == "monster-action" ? !flow.Steps[0].Reacted.Contains(actor.Id) : flow.Steps[0].TargetId == actor.Id &&
                (flow.Steps[0].Kind == "hit" && flow.Steps[0].Strike!.Roll.Hit || flow.Steps[0].Kind == "missile-shield" && !flow.Steps[0].Reacted.Contains(actor.Id) ||
                 flow.Steps[0].Kind is "damaged" or "missed")) && Reactions(c, actor, Trigger(c), wait.TargetId).Length > 0);
            else if (wait.Kind == "concentration") Require(flow.Steps.Count > 0 && flow.Steps[0].Kind == "concentration" && flow.Steps[0].ActorId == actor.Id && wait.TargetId == actor.Id &&
                ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, actor.Id)) is not null);
            else Require(flow.Steps.Count > 0 && flow.Steps[0].Kind is "move" or "retreat" && flow.Steps[0].ActorId == wait.TargetId &&
                actor.ReactionAvailable && !NoOpportunity(actor) && Able(actor) && !flow.Steps[0].Reacted.Contains(actor.Id) && CanMelee(c, actor, Unit(c, wait.TargetId)));
        }
        else Require(flow.Steps.Count == 0); // The queue stops only for a player's answer.
    }
}
