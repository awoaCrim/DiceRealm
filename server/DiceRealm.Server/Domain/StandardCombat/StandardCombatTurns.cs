namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    private void Start(Campaign c)
    {
        var definition = ContentRuntime.AvailableEncounter(c)!;
        EncounterFit.Freeze(c, definition.Id);
        var preparation = BoardCombat.Prepare(c, definition, c.BoardMapContext);
        // Taking up a fight the party fled or lost does not open it a second time.
        bool again = ContentRuntime.Unfinished(c, definition.Id);
        if (!again) ContentRuntime.Apply(c, definition.OnStart);
        if (preparation is not null) preparation = BoardCombat.Prepare(c, definition, c.BoardMapContext);
        if (!c.AttemptedEncounters.Contains(definition.Id)) c.AttemptedEncounters.Add(definition.Id);
        c.SettledEncounters.Remove(definition.Id);
        var enemyDefinitions = preparation is null ? NpcNames.EncounterInstances(c, definition).Where(e => !EscapedFoes.Away(c, definition.Id, e.Id)).ToArray() : definition.Enemies;
        var players = preparation is not null ? Array.Empty<CombatUnit>() : PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select((entry, index) =>
        {
            var ch = entry.Character;
            var unit = new CombatUnit
            {
                Id = entry.Id, Team = "party", Name = ch.Name, X = 1, Y = new[] { 2, 1, 3, 4 }[index], HitPoints = ch.HitPoints,
                MaxHitPoints = ch.MaxHitPoints, ArmorClass = ch.ArmorClass, Speed = BuildRuntime.Speed(ch), InitiativeRoll = Roll(20),
                InitiativeModifier = BoardCombat.InitiativeModifier(ch),
                Standard = new() { Conditions = ch.Conditions.ToArray(), TemporaryHitPoints = ch.TemporaryHitPoints }
            };
            unit.Initiative = unit.InitiativeRoll + unit.InitiativeModifier;
            return unit;
        });
        var enemies = preparation is not null ? Array.Empty<CombatUnit>() : enemyDefinitions.Select(e =>
        {
            var unit = new CombatUnit
            {
                Id = e.Id, Team = "enemy", Name = e.Name, X = e.X, Y = e.Y, HitPoints = e.HitPoints, MaxHitPoints = e.HitPoints,
                ArmorClass = e.ArmorClass, Speed = e.Speed, InitiativeRoll = Roll(20), InitiativeModifier = e.InitiativeModifier, Standard = new()
            };
            unit.Initiative = unit.InitiativeRoll + unit.InitiativeModifier;
            return unit;
        });
        var units = preparation?.Units ?? players.Concat(enemies).ToArray();
        bool open = preparation is null && c.OpenField;
        if (open) foreach (var u in units) { u.X = BoardCombat.OpenX(u.X); u.Y = BoardCombat.OpenY(u.Y); }
        foreach (var u in units.Where(u => u.Team == "enemy"))
            if (NpcNames.Kind(c, BoardCombat.EnemyProfile(c, definition, u)) is var kind && kind != u.Name) u.Kind = kind;
        var runtime = c.RuntimeEncounters?.SingleOrDefault(e => e.Definition.Id == definition.Id);
        var initiativeChecks = new Dictionary<string, DiceCheck>();
        // An authored ambush springs: each hidden enemy's Stealth against each member's passive Perception
        // (XPHB p.372). One who noticed none is surprised: Disadvantage on Initiative, no surprise round.
        var ambush = new List<(string Actor, string Text, DiceCheck? Check, string Shown)>();
        var ambushed = new HashSet<string>(); var hiding = new List<(string Id, string Name, int Total)>(); var lurking = new Dictionary<string, (int Total, string[] Found)>();
        if (runtime is null && definition.Hidden && !again && CombatAgentSessions.Current(c)?.Handoff.Met != true && units.Any(u => u.Team == "party"))
        {
            int lowest = int.MaxValue;
            foreach (var u in units.Where(u => u.Team == "enemy"))
            {
                int die = Roll(20), modifier = StandardMonsters.Skill(BoardCombat.EnemyProfile(c, definition, u), "stealth", "dexterity");
                lowest = Math.Min(lowest, die + modifier); hiding.Add((u.Id, u.Name, die + modifier));
                ambush.Add((u.Id, $"{u.Name} 隐匿 d20 [{die}] {modifier:+0;-0;+0} = {die + modifier}。",
                    new("dexterity", "Stealth", [die], die, modifier, die + modifier, 0, false, "normal", HasDc: false), ""));
            }
            // What each member would notice with: the passive score, or the check they searched this place with if that was better.
            var noticed = new List<(CombatUnit Unit, int Passive, int Score, string Outcome, string Shown)>(); var known = FoundBefore(c, definition.Id);
            foreach (var u in units.Where(u => u.Team == "party"))
            {
                int passive = RulesEngine.PassivePerception(PartyEngine.CharacterFor(c, u.Id));
                if (known.Contains(u.Id)) { noticed.Add((u, passive, int.MaxValue, FoundOut, "早就看出了埋伏。")); continue; }
                int score = Math.Max(passive, SearchedHere(c, u.Id) ?? 0); bool surprised = score < lowest && !WarnedHere(c, u.Id, lowest);
                var found = hiding.Where(f => score >= f.Total).Select(f => f.Name).ToArray();
                if (surprised) ambushed.Add(u.Id);
                noticed.Add((u, passive, score, surprised ? "没有察觉埋伏，遭到突袭。" : found.Length > 0 ? hiding.Count > 1 && found.Length == hiding.Count ? "看破了埋伏。" : "发觉了藏着的" + string.Join("、", found) + "。" : "已得到队友示警。",
                    surprised ? "没有察觉埋伏，遭到突袭。" : found.Length > 0 ? "察觉了埋伏。" : "早有防备。"));
            }
            // From whoever did not notice it a foe stays hidden as the fight begins (XPHB, Hide): it takes its turn all the same. A
            // search that found some of them says nothing of those who hid better.
            foreach (var foe in hiding.Where(f => noticed.Any(n => n.Score < f.Total))) lurking[foe.Id] = (foe.Total, [.. noticed.Where(n => n.Score >= foe.Total).Select(n => n.Unit.Id)]);
            // Those who fared alike share one line: the names of what they noticed are written once.
            foreach (var alike in noticed.GroupBy(n => n.Outcome).Select(g => g.ToArray()))
                ambush.Add((alike[0].Unit.Id, (alike[0].Outcome == FoundOut ? string.Join("、", alike.Select(n => n.Unit.Name)) : alike.Length == 1 ? $"{alike[0].Unit.Name} 被动察觉 {alike[0].Passive}" : string.Join("、", alike.Select(n => $"{n.Unit.Name} {n.Passive}")) + " 被动察觉") + "：" + alike[0].Outcome, null,
                    // The table reads who was on guard and who was caught out; scores and the names of those in hiding are the host's.
                    string.Join("、", alike.Select(n => n.Unit.Name)) + alike[0].Shown));
        }
        // The party springs it after creeping up unseen (a Stealth check here that passed, not given away
        // since): every member's Stealth meets each enemy's passive Perception (XPHB p.370). A member who did
        // not roll here rolls now, armor's Disadvantage and all. An enemy who noticed none of them is surprised. Foes faced
        // before can be crept up on again: what gave the party away then is in the events here, or long past.
        var asleep = new List<CombatUnit>(); var handoff = CombatAgentSessions.Current(c)?.Handoff;
        foreach (var u in units.Where(u => !definition.Hidden && u.Team == "enemy" && Told(c, definition, handoff?.Surprised, u)))
        {
            ambushed.Add(u.Id); ambush.Add((u.Id, u.Name + " 毫无防备，遭到突袭。", null, ""));
            if (Told(c, definition, handoff?.Asleep, u)) asleep.Add(u);
        }
        if (!definition.Hidden && runtime?.SurprisedActors is not { Length: > 0 } && CreptHere(c) is { } crept && units.Any(u => u.Team == "party") &&
            units.Any(u => u.Team == "enemy" && !ambushed.Contains(u.Id)))
        {
            int lowest = int.MaxValue;
            foreach (var u in units.Where(u => u.Team == "party"))
            {
                bool own = crept.TryGetValue(u.Id, out var check);
                if (!own) check = new RulesEngine(dice).SheetTest(PartyEngine.CharacterFor(c, u.Id), new("stealth", "Stealth", "dexterity", "Stealth", 0, false), "normal");
                lowest = Math.Min(lowest, check!.Total);
                ambush.Add((u.Id, $"{u.Name} 隐匿 {RollText(check)}" + (own ? "（先前潜行）。" : "。"), own ? null : check, ""));
            }
            foreach (var u in units.Where(u => u.Team == "enemy" && !ambushed.Contains(u.Id)))
            {
                var profile = BoardCombat.EnemyProfile(c, definition, u);
                int passive = profile.Stats?.PassivePerception ?? 10 + StandardMonsters.Skill(profile, "perception", "wisdom");
                // A sleeper hears with Disadvantage (-5); one who hears nothing sleeps on into the fight.
                bool sleeps = Told(c, definition, handoff?.Asleep, u); if (sleeps) passive -= 5;
                bool surprised = passive < lowest;
                if (surprised) ambushed.Add(u.Id);
                if (surprised && sleeps) asleep.Add(u);
                string outcome = sleeps ? surprised ? "没有醒，遭到突袭。" : "被惊醒了。" : surprised ? "没有察觉来袭，遭到突袭。" : "察觉到了来袭。";
                // The table sees who was caught out, not the foe's own number.
                ambush.Add((u.Id, $"{u.Name} {(sleeps ? "睡梦中" : "")}被动察觉 {passive}：{outcome}", null, u.Name + outcome));
            }
        }
        var groups = new Dictionary<string, int>();
        foreach (var unit in units)
            {
                bool surprised = runtime?.SurprisedActors?.Contains(unit.Id) == true || ambushed.Contains(unit.Id);
                if (preparation is null && !surprised) continue;
                int[] rolls;
                if (runtime is not null && Enemy(unit) && !surprised)
                {
                    string group = c.Board!.Entities.Single(e => e.Id == unit.BoardEntityId).Source.RulesId + ":" + unit.InitiativeModifier;
                    if (!groups.TryGetValue(group, out int shared)) groups[group] = shared = Roll(20);
                    rolls = [shared];
                }
                else rolls = surprised ? [Roll(20), Roll(20)] : [Roll(20)];
                unit.InitiativeRoll = rolls.Min();
                unit.Initiative = unit.InitiativeRoll + unit.InitiativeModifier;
                if (runtime is not null || surprised) initiativeChecks[unit.Id] = new("dexterity", "Initiative", rolls, unit.InitiativeRoll, unit.InitiativeModifier,
                    unit.Initiative, 0, false, surprised ? "disadvantage" : "normal", HasDc: false);
            }
        // The party brings what its spells still lend (Bless cast before the fight, Mage Armor...).
        foreach (var u in units.Where(u => u.Team == "party"))
        {
            var ch = PartyEngine.CharacterFor(c, u.Id);
            u.Standard!.Holds = ExplorationSpells.Bring(c, ch);
            // A character dying (or stable) outside the fight keeps its death saves in it.
            if (ch.Dying is { } saves) { u.Standard.DeathSuccesses = saves.Successes; u.Standard.DeathFailures = saves.Failures; u.Standard.Stable = saves.Stable; u.Standard.ZeroHitPointUnconscious = true; }
        }
        c.Pressure = null; // the standoff is over, and is not counted on from where it stood once the fight has ended
        var b = c.Combat = new()
        {
            Id = Guid.NewGuid().ToString(), DefinitionId = definition.Id, Title = definition.Title, Cells = preparation?.Cells ?? definition.Cells,
            Units = units, ActiveActorId = "", TurnOrder = units.OrderByDescending(u => u.Initiative).ThenByDescending(u => u.InitiativeModifier).Select(u => u.Id).ToArray(),
            Standard = new() { Ways = preparation is null ? null : BoardCombat.Ways(c, c.BoardMapContext, preparation.Layout) },
            BoardLayout = preparation?.Layout, Width = preparation?.Layout.Width ?? (open ? BoardCombat.OpenWidth : 7), Height = preparation?.Layout.Height ?? (open ? BoardCombat.OpenHeight : 5)
        };
        Measure(c);
        foreach (var u in units.Where(u => u.Team == "enemy")) Tether(c, definition, u);
        var session = CombatAgentSessions.Current(c);
        bool narrated = session is not null;
        c.StandardCombatFlow = new() { NarratedThrough = narrated ? 0 : null };
        foreach (var (id, (total, found)) in lurking)
            AddHold(c, Unit(c, id), new(id, HideAction, "埋伏", [], "", 0, Dc: Math.Clamp(total, 5, 30), Mods: Rules.NoMods with { Invisible = true, Breaks = true }, Found: found.Length == 0 ? null : found));
        foreach (var (actor, text, check, shown) in ambush) Add(c, check is null ? "perception" : "stealth", actor, text, check: check, displayText: shown);
        foreach (var u in units)
        {
            // Every initiative is recorded as a check: the roller's own is the result of their roll.
            if (!initiativeChecks.TryGetValue(u.Id, out var check))
                check = new("dexterity", "Initiative", [u.InitiativeRoll], u.InitiativeRoll, u.InitiativeModifier, u.Initiative, 0, false, "normal", HasDc: false);
            string detail = check is null ? u.InitiativeRoll.ToString() : string.Join(",", check.Rolls);
            Add(c, "initiative", u.Id, $"{u.Name}{(u.Team == "enemy" ? "（敌方）" : "")} 先攻 d20 [{detail}] {u.InitiativeModifier:+0;-0;+0} = {u.Initiative}" +
                (check?.Mode == "disadvantage" ? "；惊讶：先攻劣势（2024，无惊讶轮）。" : "。"), check: check);
        }
        // Unconscious until hurt, or until the din of the fight wakes them as their own turn comes.
        foreach (var u in asleep) AddHold(c, u, new(u.Id, SleepAction, "熟睡", ["Unconscious"], "target-turn-start", 0, Wake: true));
        // Drunk or bound before the first blow, and for the whole of the fight.
        foreach (var u in units.Where(u => u.Team == "enemy"))
            foreach (var a in handoff?.Afflicted?.Where(a => Told(c, definition, [a.Name], u)) ?? [])
            {
                AddHold(c, u, new(u.Id, AfflictedAction + a.Condition, a.Cause, [a.Condition], "", 0));
                Add(c, "condition", u.Id, $"{u.Name} {a.Cause}：{a.Condition}。");
            }
        b.ActiveActorId = b.TurnOrder[0]; BeginTurn(c, Unit(c, b.ActiveActorId)); Continue(c);
    }
    private const string SleepAction = "Asleep", AfflictedAction = "Afflicted/";
    private static bool Told(Campaign c, ContentEncounter fight, string[]? ids, CombatUnit u) => ids?.Contains(BoardCombat.EnemyProfile(c, fight, u).Id) == true;
    private const string FoundOut = "开战前就看出了这里藏着的每一个人。";
    // Who already knows of these foes and where each hides: whoever passed the check that looked for them, and the whole party once
    // one of those has told the table what it showed.
    private static HashSet<string> FoundBefore(Campaign c, string encounterId)
    {
        var finds = c.PendingRolls.Where(r => r.SceneCheck?.Finds == encounterId && r.Result?.Check?.Success == true).ToArray();
        string Asked(PendingRoll r) => c.PendingRolls.FirstOrDefault(a => a.Id == r.JoinsRollId)?.IntentId ?? r.IntentId;
        bool told = finds.Any(r => c.SharedStories?.Any(s => s.ActorId == r.ActorId &&
            c.Events.Any(e => e.Sequence == s.Source.Sequence && e.Resolution?.IntentId == Asked(r))) == true);
        return (told ? PartyEngine.Characters(c).Select(p => p.Id) : finds.Select(r => r.ActorId)).ToHashSet(StringComparer.Ordinal);
    }
    // The best total of the Perception checks this member made and passed since the party came to this place; null when there is
    // none. It counts against how well each foe hid, as the passive score does: one passed over something else guards nobody.
    private static int? SearchedHere(Campaign c, string actorId) => HereSince(c).Where(e => e.ActorId == actorId && Spotted(e)).Max(e => (int?)e.Resolution!.Check!.Total);
    // A teammate whose search beat one of those hiding and who then acted again before it sprang had the chance to warn the rest.
    private static bool WarnedHere(Campaign c, string actorId, int lowest)
    {
        var here = HereSince(c).Reverse().ToArray();
        return here.Select((e, i) => (e, i)).Any(x => x.e.ActorId != actorId && Spotted(x.e) && x.e.Resolution!.Check!.Total >= lowest && here.Skip(x.i + 1).Any(later => later.ActorId == x.e.ActorId));
    }
    // The party's Stealth checks here, newest per member, while still unseen: a failed one, words with
    // someone (a social check) or a fight here since gives them away. None when nobody crept, unless the host says that
    // nobody had noticed them: then all of them roll now.
    private static Dictionary<string, DiceCheck>? CreptHere(Campaign c)
    {
        var own = new Dictionary<string, DiceCheck>();
        foreach (var e in HereSince(c))
        {
            if (e.Kind.StartsWith("combat", StringComparison.Ordinal)) break;
            if (e.Resolution?.Check is not { HasDc: true } k) continue;
            if (k.Skill is "Persuasion" or "Deception" or "Intimidation" or "Performance") break;
            if (k.Skill != "Stealth") continue;
            // Whoever was heard, and has not crept again since, gives the whole party away: teammates who rolled the same check later do not hide it.
            if (!k.Success) { if (!own.ContainsKey(e.ActorId)) return null; break; }
            own.TryAdd(e.ActorId, k);
        }
        return own.Count > 0 || CombatAgentSessions.Current(c)?.Handoff.Unseen == true ? own : null;
    }
    // "d20 [18] +1 +4 = 23": the die, the roller's modifier and any bonus dice (Bless, Guidance) that count.
    private static string RollText(DiceCheck k) => $"d20 [{string.Join(",", k.Rolls)}] {k.Modifier:+0;-0;+0}" +
        (k.BonusRolls is { Length: > 0 } bonus ? " " + string.Join(" ", bonus.Select(d => d.ToString("+0;-0"))) : "") + $" = {k.Total}";
    private static bool Spotted(GameEvent e) => e.Resolution?.Check is { Skill: "Perception", Success: true, HasDc: true };
    // This place's events since the party came here, newest first.
    private static IEnumerable<GameEvent> HereSince(Campaign c)
    {
        for (int i = c.Events.Count - 1; i >= 0; i--)
        {
            var e = c.Events[i];
            if (e.Origin is { SceneId.Length: > 0 } origin && origin.SceneId != c.SceneId) yield break;
            yield return e;
        }
    }
    private void BeginTurn(Campaign c, CombatUnit u)
    {
        var b = Board(c);
        b.Standard!.TurnSerial++;
        foreach (var unit in b.Units) { unit.SavageAttackerUsed = false; SetTurn(unit, t => t with { Sneak = false }); } // Once per turn, not once per own turn.
        Body(u).Turn = null; Body(u).Readied = false;
        u.MovementRemaining = Speed(c, u); u.ActionAvailable = u.BonusActionAvailable = u.ReactionAvailable = true;
        u.Dodging = u.Disengaging = u.SavageAttackerUsed = u.SurgeAction = false;
        Body(u).ActionSurgeUsed = false; Body(u).AttacksRemaining = 0; Body(u).DashesThisTurn = 0;
        Body(u).WeaponSwitched = false; Body(u).BeamsRemaining = 0; Body(u).BeamSource = null; Body(u).BeamStruck = null; Body(u).Leap = null;
        Add(c, "turn", u.Id, $"第{b.Round}轮 · {u.Name}的回合。", displayText: $"第{b.Round}轮，轮到{u.Name}行动。");
        PointOut(c, u); HoldsTurnStart(c, u);
        u.MovementRemaining = Speed(c, u); // what held it may have let go just now
        ZonesTurnStart(c, u);
        if (!Npc(u) && Dying(u))
        {
            b.Standard.Wait = new("death", u.Id, u.Id, u.Name + "倒地昏迷，要进行死亡豁免。");
            Add(c, "death_wait", u.Id, "0HP开始回合：等待本人死亡豁免，尚未掷骰。", displayText: u.Name + "倒地昏迷，等待死亡豁免。");
        }
        else
        {
            AuraTurnStart(c, u);
            // Survivor's Heroic Rally: a Bloodied Champion of level 18 with at least 1 Hit Point regains some.
            if (!Npc(u) && u.HitPoints > 0 && Bloodied(u) && PartyEngine.CharacterFor(c, u.Id) is var hero && Subclass(hero, "fighter:champion", 18))
            {
                int healed = Heal(c, u, 5 + CharacterEngine.Ability(hero, "constitution"));
                if (healed > 0) Add(c, "heal", u.Id, $"英勇重振：浴血状态开始回合，恢复{healed}HP。", displayText: $"{u.Name}咬牙挺直了身子。");
            }
            if (Npc(u)) PlanNpc(c, u);
            // Stunned, paralysed and the like: the turn passes by itself while a teammate can still act.
            else if (!Able(u) && b.Units.Any(z => !Npc(z) && Able(z)))
            {
                Add(c, "turn_lost", u.Id, u.Name + "失能，这个回合什么也做不了。", displayText: u.Name + "动弹不得。");
                Queue(c, new() { Kind = "advance", ActorId = u.Id });
            }
        }
    }
    // A spell that must be kept each turn (Crown of Madness) ends when a later turn of its caster passes without it.
    private static void MaintainTurnEnd(Campaign c, CombatUnit u)
    {
        if (Npc(u) || ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, u.Id)) is not { } held || Card(held.SpellId) is not { Maintain: not "" } card || Turn(u).Maintained) return;
        var b = Board(c);
        if (Holds(b).Any(x => x.Hold.SourceId == u.Id && x.Hold.Action == card.Id && x.Hold.Since == b.Standard!.TurnSerial)) return;
        EndConcentration(c, u);
    }
    private static bool Finish(Campaign c)
    {
        var b = Board(c);
        if (b.Status != "active") return true;
        if (b.Standard!.Wait is not null || c.StandardCombatFlow!.Steps.Count > 0) return false;
        var party = b.Units.Where(u => !Npc(u)).ToArray();
        // A banished foe is still in the fight.
        bool livingEnemies = b.Units.Any(u => CombatGeometry.Hostile(u) && (!u.Withdrawn || Body(u).Holds.Any(h => h.Mods?.Banished == true)) && !Body(u).Dead);
        // A fallen player's required saves do not disappear when the last opponent falls.
        if (party.Any(Dying)) return false;
        bool livingParty = party.Any(u => (!u.Withdrawn || Body(u).Ethereal) && !Body(u).Dead && u.HitPoints > 0);
        string status;
        if (!livingEnemies) status = "victory";
        else if (livingParty) return false;
        else status = party.All(u => u.Withdrawn) ? "retreated" : "defeated";
        Close(c, status);
        if (status == "victory")
        {
            var definition = Definition(c);
            c.SettledEncounters.Add(definition.Id); c.ReopenedEncounters?.Remove(definition.Id);
            ContentRuntime.Apply(c, definition.Victory.Effects);
            string earned = string.Concat(ExperienceAwards.Won(c, definition));
            // Driven off is overcome too (2024: experience is for defeating them, however that comes about), but the words the
            // adventure ends the fight with take them all for beaten.
            var away = b.Units.Where(u => Enemy(u) && Escaped(u)).Select(u => u.Name).ToArray();
            Add(c, status, "system", (away.Length == 0 ? definition.Victory.Text : "这一仗打赢了，但" + string.Join("、", away) + "活着逃走了。") + earned, displayText: "战斗结束，队伍获胜" + (away.Length == 0 ? "。" : "，" + string.Join("、", away) + "逃走了。") + earned);
        }
        else Add(c, status, "system", status == "retreated" ? "全队已撤退。" : "队伍全员倒下，战斗结束。",
            displayText: status == "retreated" ? "全队撤离，战斗结束。" : "队伍全员倒下，战斗结束。");
        return true;
    }
    private static void Close(Campaign c, string status)
    {
        var b = Board(c);
        // Whoever is on the Ethereal Plane (Blink) comes back as the fight ends.
        foreach (var u in b.Units.Where(u => Body(u).Ethereal)) Reappear(c, u);
        b.Status = status; b.ActiveActorId = ""; b.Standard!.Wait = null; c.StandardCombatFlow!.Steps.Clear();
        EndHolds(c);
        // The fight is over: whoever is conscious gets back up, which costs nothing now.
        foreach (var u in b.Units.Where(u => !Npc(u) && u.HitPoints > 0 && !Body(u).Dead)) RemoveCondition(c, u, "Prone");
        // And everyone has back what they dropped or threw, the dead too: it goes with the body, and is in their hands again if
        // they are ever raised. Foes who take it from them say so (PartyGear).
        foreach (var u in b.Units.Where(u => !Npc(u) && Body(u).DroppedItems.Length > 0))
            PartyEngine.SetCharacter(c, u.Id, EquipmentLoadout.Recover(PartyEngine.CharacterFor(c, u.Id), Body(u).DroppedItems));
        CharacterEngine.Sync(c);
        if (status != "victory") Rejoin(c);
    }
    private void Continue(Campaign c)
    {
        var b = Board(c); var steps = c.StandardCombatFlow!.Steps;
        int iterations = 0;
        Sweep(c);
        // Killed outright on their own turn (an opportunity attack as they moved): no one is left to end it, so it ends.
        bool Over() => steps.Count == 0 && b.Units.Any(u => u.Id == b.ActiveActorId && !Npc(u) && Body(u).Dead);
        while (b.Status == "active" && b.Standard!.Wait is null && (steps.Count > 0 || Over()))
        {
            if (steps.Count == 0) Queue(c, new() { Kind = "advance", ActorId = b.ActiveActorId });
            Sweep(c);
            if (++iterations > 256) throw new GameException("combat_flow_limit", "本次战斗推进超过安全上限，未提交；请检查遭遇。", 409);
            var step = steps[0]; var actor = Unit(c, step.ActorId);
            if (step.Kind == "advance")
            {
                // Turns run on to the next player's decision and are narrated together, whatever the host has told so far.
                steps.RemoveAt(0);
                if (Finish(c)) return;
                actor.Disengaging = false; Crowded(c, actor); MasteryTurnEnd(b, actor.Id); FeatureTurnEnd(c, actor); MaintainTurnEnd(c, actor); HoldsTurnEnd(c, actor); ZonesTurnEnd(c, actor); Scorched(c, actor, "还在"); ZonesExpire(c, actor); DuelTurnEnd(c, actor);
                int next = (Array.IndexOf(b.TurnOrder, b.ActiveActorId) + 1) % b.TurnOrder.Length;
                if (next == 0) { b.Round++; CharacterEngine.Advance(c, 6); }
                b.ActiveActorId = b.TurnOrder[next];
                var unit = Unit(c, b.ActiveActorId);
                MasteryTurnStart(b, unit.Id);
                if (Body(unit).Ethereal)
                {
                    Reappear(c, unit);
                    Add(c, "spell_effect", unit.Id, $"{unit.Name}从以太位面回到({unit.X},{unit.Y})。", displayText: $"{unit.Name}重新出现了。");
                }
                // An enemy that has had enough gives up as its turn begins, as its adventure says it does.
                if (Enemy(unit) && !unit.Withdrawn && !Body(unit).Dead && !Body(unit).Yielded && unit.HitPoints > 0 &&
                    YieldProfile(c, unit) is { } yield && unit.HitPoints <= yield.HitPoints)
                    Surrender(c, unit, yield.Effects, $"{unit.Name}放下武器，投降了。");
                // Stable unconscious, dead, withdrawn and surrendered units do not get fake actions or saves.
                if (unit.Withdrawn || Body(unit).Dead || Body(unit).Yielded || unit.HitPoints == 0 && Body(unit).Stable)
                    steps.Insert(0, new() { Kind = "advance", ActorId = unit.Id });
                else BeginTurn(c, unit);
                continue;
            }
            if (step.Kind == "concentration")
            {
                if (ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, actor.Id)) is null) { steps.RemoveAt(0); continue; }
                if (!SaveIsAnswered(c, actor)) { ConcentrationSave(c, actor); if (Finish(c)) return; continue; }
                b.Standard!.Wait = new("concentration", actor.Id, actor.Id, $"受了伤，要过DC{step.SaveDc} Constitution豁免才能保持专注，也可以放弃专注。");
                Add(c, "concentration_wait", actor.Id, b.Standard.Wait.Description, displayText: actor.Name + "受伤后等待专注豁免。"); return;
            }
            if (step.Kind == "missile-shield")
            {
                var target = Unit(c, step.TargetId);
                if (step.Reacted.Contains(target.Id) || CastOptions(c, target, "hit", actor.Id).Length == 0) { steps.RemoveAt(0); continue; }
                b.Standard!.Wait = new("reaction", target.Id, actor.Id, $"{actor.Name}的魔法飞弹射向你。");
                Add(c, "reaction_wait", target.Id, b.Standard.Wait.Description, target: actor.Id,
                    displayText: target.Name + "被魔法飞弹锁定，等待反应。"); return;
            }
            if (step.Kind == "missed")
            {
                var target = Unit(c, step.TargetId);
                if (Reactions(c, target, "missed", actor.Id).Length == 0) { steps.RemoveAt(0); continue; }
                b.Standard!.Wait = new("reaction", target.Id, actor.Id, $"{actor.Name}的近战攻击没有命中你。");
                Add(c, "reaction_wait", target.Id, b.Standard.Wait.Description, target: actor.Id, displayText: target.Name + "避开攻击，等待反应。"); return;
            }
            if (step.Kind == "readied")
            {
                var target = Unit(c, step.TargetId);
                if (!Body(target).Readied || Down(target) || !Reacts(target) || !Able(actor) || !Strikes(c, target, actor)) { steps.RemoveAt(0); continue; }
                b.Standard!.Wait = new("readied", target.Id, actor.Id, $"{actor.Name}进入了你的攻击范围。");
                Add(c, "reaction_wait", target.Id, b.Standard.Wait.Description, target: actor.Id, displayText: actor.Name + "进入" + target.Name + "的攻击范围，等待出手。"); return;
            }
            if (step.Kind == "damaged")
            {
                var target = Unit(c, step.TargetId);
                if (CastOptions(c, target, "damaged", actor.Id).Length == 0) { steps.RemoveAt(0); continue; }
                b.Standard!.Wait = new("reaction", target.Id, actor.Id, $"{actor.Name}伤害了你。");
                Add(c, "reaction_wait", target.Id, b.Standard.Wait.Description, target: actor.Id,
                    displayText: target.Name + "受伤后，等待反应。"); return;
            }
            if (step.Kind == "missile-impact")
            {
                steps.RemoveAt(0); ImpactMissiles(c, step); if (Finish(c)) return; continue;
            }
            if (step.Kind == "area-save")
            {
                var target = Unit(c, step.TargetId);
                if (Body(target).Dead || target.Withdrawn) { steps.RemoveAt(0); continue; }
                if (!Npc(target) && SaveIsAnswered(c, target))
                {
                    // Named as the concentration wait is ("Constitution专注豁免"), never as raw ids.
                    var area = step.Area!; string spell = area.Monster is { } m ? actor.Name + "的" + m.Label : AdvancementCatalog.Spell(area.SpellId).Name;
                    b.Standard!.Wait = new("area-save", target.Id, actor.Id, $"{spell}波及你，要过DC{area.Dc} {char.ToUpperInvariant(area.Ability[0]) + area.Ability[1..]}豁免。");
                    Add(c, "area_wait", target.Id, b.Standard.Wait.Description, target: actor.Id,
                        displayText: target.Name + (area.Monster is null ? "受到法术波及，等待豁免。" : "受到" + spell + "波及，等待豁免。")); return;
                }
                steps.RemoveAt(0); ResolveAreaSave(c, step); if (Finish(c)) return; continue;
            }
            if (step.Kind == "hit")
            {
                if (!Npc(actor) && !step.Reacted.Contains(actor.Id) && RiderOptions(c, actor, step).Length > 0)
                {
                    b.Standard!.Wait = new("strike", actor.Id, step.TargetId, step.Strike!.Roll.Hit ? $"攻击命中{Unit(c, step.TargetId).Name}{(step.Strike.Roll.Critical ? "，重击" : "")}，掷伤害前可以附加能力。" :
                        $"攻击未命中{Unit(c, step.TargetId).Name}，结算前还可以施放法术。", step.Strike.Roll.Critical ? "critical" : step.Strike.Roll.Hit ? "hit" : "miss");
                    Add(c, "strike_wait", actor.Id, $"攻击总值{step.Strike.Roll.Total} vs AC {step.Strike.Roll.ArmorClass}：" + b.Standard.Wait.Description, target: step.TargetId, displayText: actor.Name + "击中了" + Unit(c, step.TargetId).Name + "。");
                    return;
                }
                steps.RemoveAt(0); ResolveStrike(c, step);
                if (Finish(c)) return;
                continue;
            }
            if (!Steps(c, actor, step)) { steps.RemoveAt(0); continue; }
            if (step.Kind is "move" or "retreat")
            {
                if (step.Kind == "move" && Blunder(c, actor, step.X, step.Y)) { Halt(c, actor); steps.Remove(step); continue; }
                foreach (var foe in b.Units.Where(z => Opposed(z, actor) && Able(z) && z.ReactionAvailable && !NoOpportunity(z) && !step.Reacted.Contains(z.Id)))
                {
                    if (actor.Disengaging || Features(c, actor)?.Flyby == true || !Sees(c, foe, actor) || !CanMelee(c, foe, actor) ||
                        Math.Max(Math.Abs(step.X - foe.X), Math.Abs(step.Y - foe.Y)) * 5 <= ReachFeet(c, foe)) continue;
                    if (!Npc(foe))
                    {
                        b.Standard.Wait = new("opportunity", foe.Id, actor.Id, actor.Name + "要离开你的触及范围，可以用反应借机攻击。");
                        Add(c, "reaction_wait", foe.Id, b.Standard.Wait.Description, target: actor.Id,
                            displayText: actor.Name + "即将离开" + foe.Name + "身旁，等待借机攻击反应。");
                        return;
                    }
                    step.Reacted = [.. step.Reacted, foe.Id]; foe.ReactionAvailable = false;
                    if (!Deterred(c, foe, actor)) Attack(c, foe, actor, true);
                    break; // Hit/Shield/concentration must resolve before this exact movement step.
                }
                if (steps[0] != step) continue;
                if (b.Status != "active" || b.Standard!.Wait is not null) return;
                steps.RemoveAt(0);
                if (!Steps(c, actor, step)) continue;
                int cost = step.Kind == "retreat" ? 5 : CombatGeometry.StepCost(b, actor, step.X, step.Y);
                if (actor.MovementRemaining < cost) continue;
                actor.MovementRemaining -= cost;
                if (step.Kind == "retreat")
                {
                    actor.Withdrawn = true;
                    if (Enemy(actor)) GotAway(c, actor);
                    else Add(c, "combat.retreat", actor.Id, actor.Name + "花费5尺撤退，敌人不追击区域外目标（本场政策）。", displayText: actor.Name + "撤离战场。");
                    if (!Npc(actor) && b.ActiveActorId == actor.Id) steps.Insert(0, new() { Kind = "advance", ActorId = actor.Id });
                }
                else
                {
                    int fromX = actor.X, fromY = actor.Y; var waiting = Waiting(c, actor);
                    actor.X = step.X; actor.Y = step.Y; Stepped(actor, fromX, fromY);
                    // Whoever it holds in a grapple is dragged into the space it left.
                    if (!Npc(actor) && Grappling(b, actor) is { } dragged && CombatGeometry.Distance(actor, dragged) > 5) (dragged.X, dragged.Y) = (fromX, fromY);
                    EncounterConcealment.RefreshSight(c, b); if (Lurks(actor)) StumbleOn(c, actor);
                    Add(c, "combat.move", actor.Id, $"{actor.Name}移动至({actor.X},{actor.Y})，消耗{cost}尺{Beside(c, actor)}。", displayText: actor.Name + "移动。", feet: cost);
                    if (!Enemy(actor) && StumbleOn(c, actor)) Halt(c, actor);
                    Entered(c, actor, fromX, fromY); Follow(c, actor); RefreshAuras(c);
                    if (Able(actor)) foreach (var held in waiting.Where(p => Strikes(c, p, actor))) steps.Insert(0, new() { Kind = "readied", ActorId = actor.Id, TargetId = held.Id });
                }
            }
            else if (step.Kind == "attack")
            {
                steps.RemoveAt(0);
                // One attack of the enemy's routine: the first spends its action, the rest are the same action's.
                var move = StandardMonsters.Attack(BoardCombat.EnemyProfile(c, actor), step.MonsterAttack)!;
                var prey = Prey(b, actor);
                bool Fits(CombatUnit z) => prey(z) && Able(actor) &&
                    (move.Melee && CombatGeometry.Reach(b, actor, z, move.Reach) || move.Ranged && ShotPosition(b, actor, z, move.LongRange));
                var target = Fits(Unit(c, step.TargetId)) ? Unit(c, step.TargetId) :
                    b.Units.Where(Fits).OrderBy(z => CombatGeometry.Distance(actor, z)).FirstOrDefault();
                bool allowed = actor.ActionAvailable || Body(actor).AttacksRemaining > 0;
                if (target is not null && allowed)
                {
                    if (actor.ActionAvailable) { actor.ActionAvailable = false; Body(actor).AttacksRemaining = steps.Count(s => s.ActorId == actor.Id && s.Kind == "attack"); }
                    else Body(actor).AttacksRemaining--;
                    // Sanctuary: turned away, it picks an unwarded creature in reach, or loses the attack.
                    if (Deterred(c, actor, target))
                        target = b.Units.Where(z => Fits(z) && !Modded(z, m => m.Deters != "").Any()).OrderBy(z => CombatGeometry.Distance(actor, z)).FirstOrDefault();
                    if (target is not null) Attack(c, actor, target, false, monsterAttack: move.Name);
                }
            }
            else if (step.Kind == "monster-action")
            {
                // A spell being cast: whoever can Counterspell it gets the chance first.
                if (Casting(c, actor, step) is { } spell && b.Units.FirstOrDefault(p => !Npc(p) && !step.Reacted.Contains(p.Id) && CastOptions(c, p, "cast", actor.Id).Length > 0) is { } counter)
                {
                    b.Standard!.Wait = new("reaction", counter.Id, actor.Id, $"{actor.Name}正在施放{spell.Label}。");
                    Add(c, "reaction_wait", counter.Id, b.Standard.Wait.Description, target: actor.Id, displayText: $"{actor.Name}开始施放{spell.Label}，{counter.Name}可以反应。"); return;
                }
                steps.RemoveAt(0); Emerge(c, actor, "出手"); UseSaveAction(c, actor, step);
            }
            else throw new InvalidOperationException("Unknown standard combat continuation.");
            if (Finish(c)) return;
        }
        if (b.Status == "active" && b.Standard!.Wait is null && Unit(c, b.ActiveActorId) is var acting && !Npc(acting)) Rise(c, acting);
    }
    private static (int X, int Y) Exit(CombatState b, CombatUnit u)
    {
        // Straight out over the nearest side: no fabricated diagonal corner crossing.
        var sides = new[] { (Off: u.X, To: (-1, u.Y)), (Off: b.Width - 1 - u.X, To: (b.Width, u.Y)), (Off: u.Y, To: (u.X, -1)), (Off: b.Height - 1 - u.Y, To: (u.X, b.Height)) };
        return sides.MinBy(s => s.Off).To;
    }
    // Dash as a Bonus Action (Cunning Action and the like), keeping the action for an attack.
    private static bool BonusDash(Campaign c, CombatUnit u)
    {
        if (!u.BonusActionAvailable || Features(c, u)?.BonusActions.Contains("Dash") != true) return false;
        u.BonusActionAvailable = false; Dash(c, u);
        Add(c, "combat.dash", u.Id, u.Name + "以附赠动作疾走（Dash），保留动作。", displayText: u.Name + "疾走。");
        return true;
    }
    // A monster that can Disengage as a Bonus Action (Nimble Escape, Cunning Action) does so when its path would provoke.
    private static void NimbleEscape(Campaign c, CombatUnit u)
    {
        if (!u.BonusActionAvailable || u.Disengaging || Features(c, u) is not { Flyby: false } f || !f.BonusActions.Contains("Disengage")) return;
        var b = Board(c);
        var cursor = new CombatUnit { Id = u.Id, Team = u.Team, BoardEntityId = u.BoardEntityId, X = u.X, Y = u.Y, Standard = u.Standard };
        foreach (var step in c.StandardCombatFlow!.Steps.Where(s => s.ActorId == u.Id && s.Kind is "move" or "retreat"))
        {
            if (b.Units.FirstOrDefault(z => Opposed(z, u) && Able(z) && z.ReactionAvailable && !NoOpportunity(z) &&
                Sees(c, z, cursor) && CanMelee(c, z, cursor) && Math.Max(Math.Abs(step.X - z.X), Math.Abs(step.Y - z.Y)) * 5 > ReachFeet(c, z)) is { } guard)
            {
                u.BonusActionAvailable = false; u.Disengaging = true;
                Add(c, "combat.nimble_escape", u.Id, $"{u.Name}以附赠动作撤离（Disengage），绕开{guard.Name}的借机攻击；本回合移动不触发借机攻击，不消耗动作。", target: guard.Id, displayText: $"{u.Name}灵巧脱身，避开{guard.Name}的借机攻击。");
                return;
            }
            cursor.X = step.X; cursor.Y = step.Y;
        }
    }
    // Whom the basic AI goes for: players still on their feet (held or paralyzed ones too); once none is, the
    // fallen who are not yet dead (each hit is a failed death save, two from a critical up close).
    private static Func<CombatUnit, bool> Prey(CombatState b, CombatUnit u)
    {
        bool anyStanding = b.Units.Any(z => Opposed(u, z) && Standing(z));
        return z => Opposed(u, z) && HiddenBy(z) is null && (anyStanding ? Standing(z) : !z.Withdrawn && !Body(z).Dead && z.HitPoints == 0);
    }
    private static void PlanRanged(Campaign c, CombatUnit u)
    {
        var b = Board(c); var npc = BoardCombat.EnemyProfile(c, u);
        var bow = StandardMonsters.Best(npc, true)!;
        var targets = b.Units.Where(Prey(b, u)).ToArray();
        // A legal current shot is preferred to a Dash. Close combat may use an affordable
        // escape route, but does not invent hidden positions, cover or an extra action.
        var target = targets.Where(z => ShotPosition(b, u, z, bow.LongRange))
            .OrderBy(z => CombatGeometry.Distance(u, z) > bow.Range).ThenBy(z => CombatGeometry.Cover(b, u, z))
            .ThenBy(z => CombatGeometry.Distance(u, z)).FirstOrDefault();
        List<(int X, int Y)> path = [];
        if (target is null || RangedThreatened(c, u))
        {
            bool escape = target is not null;
            var candidate = targets.Select(z => new
            {
                Unit = z,
                Path = CombatGeometry.Path(b, u, (x, y) =>
                {
                    var cursor = new CombatUnit { Id = u.Id, Team = u.Team, X = x, Y = y };
                    return ShotPosition(b, cursor, z, bow.LongRange) && (!escape || !RangedThreatened(c, cursor));
                }, Through(c, u))
            }).Where(x => x.Path.Count > 0).OrderBy(x => DuelOrder(u, x.Unit)).ThenBy(x => x.Path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y))).FirstOrDefault();
            if (candidate is not null && (target is null || candidate.Path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y)) <= u.MovementRemaining))
            { target = candidate.Unit; path = candidate.Path; }
        }
        if (path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y)) > u.MovementRemaining && !BonusDash(c, u))
        { u.ActionAvailable = false; Dash(c, u); Add(c, "combat.dash", u.Id, u.Name + "使用Dash前往可射击位置，放弃本回合动作攻击。", displayText: u.Name + "疾走，寻找射击位置。"); }
        foreach (var cell in Afforded(b, u, path.TakeWhile(s => !Leashed(c, u, s.X, s.Y)), u.MovementRemaining))
            Queue(c, new() { Kind = "move", ActorId = u.Id, X = cell.X, Y = cell.Y });
        var locked = Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.LocksAttack).Select(x => x.Hold.Action).ToArray();
        if (target is not null) foreach (var name in StandardMonsters.Routine(npc, true, locked).Take(Modded(u, m => m.Slowed).Any() ? 1 : 99))
            Queue(c, new() { Kind = "attack", ActorId = u.Id, TargetId = target.Id, MonsterAttack = name });
        Queue(c, new() { Kind = "advance", ActorId = u.Id });
        NimbleEscape(c, u);
    }
    // Confusion's d10: 1 spends all its movement in a d8 direction, 2–6 does nothing, 7–8 makes one melee attack on a random
    // creature in reach (nothing if none), 9–10 acts normally. Its Bonus Action is gone either way. True: its turn is settled.
    private bool Confused(Campaign c, CombatUnit u, StandardHold confusion, ContentEnemy definition)
    {
        var b = Board(c); u.BonusActionAvailable = false; int roll = Roll(10);
        string head = $"{u.Name} / {confusion.Label}：d10 [{roll}]，";
        if (roll >= 9) { Add(c, "spell_effect", u.Id, head + "正常行动（不能用附赠动作）。", target: confusion.SourceId, displayText: $"{u.Name}暂时清醒过来。"); return false; }
        if (roll == 1)
        {
            int dir = Roll(8) - 1, dx = new[] { 0, 1, 1, 1, 0, -1, -1, -1 }[dir], dy = new[] { -1, -1, 0, 1, 1, 1, 0, -1 }[dir];
            int x = u.X, y = u.Y, budget = u.MovementRemaining;
            Add(c, "spell_effect", u.Id, head + "向随机方向移动，不行动。", target: confusion.SourceId, displayText: $"{u.Name}晕头转向地乱走。");
            while (CombatGeometry.Inside(b, x + dx, y + dy) && !CombatGeometry.Obstacle(b, x + dx, y + dy) &&
                   !b.Units.Any(z => !z.Withdrawn && !Body(z).Dead && z.X == x + dx && z.Y == y + dy) && CombatGeometry.StepCost(b, u, x + dx, y + dy) <= budget)
            {
                x += dx; y += dy; budget -= CombatGeometry.StepCost(b, u, x, y);
                Queue(c, new() { Kind = "move", ActorId = u.Id, X = x, Y = y });
            }
            return true;
        }
        if (roll <= 6) { Add(c, "spell_effect", u.Id, head + "不移动也不行动。", target: confusion.SourceId, displayText: $"{u.Name}茫然呆立。"); return true; }
        var near = b.Units.Where(z => z.Id != u.Id && !z.Withdrawn && !Body(z).Dead && CanMelee(c, u, z)).ToArray();
        var arm = StandardMonsters.Best(definition, false);
        if (near.Length == 0 || arm is null) { Add(c, "spell_effect", u.Id, head + "触及内没有生物，什么也不做。", target: confusion.SourceId, displayText: $"{u.Name}胡乱挥舞。"); return true; }
        var victim = near[Roll(near.Length) - 1];
        Add(c, "spell_effect", u.Id, head + $"攻击触及内随机一名生物：{victim.Name}。", target: confusion.SourceId, displayText: $"{u.Name}失控地扑向{victim.Name}。");
        Queue(c, new() { Kind = "attack", ActorId = u.Id, TargetId = victim.Id, MonsterAttack = arm.Name });
        return true;
    }
    // Whoever can get up on their own turn does, for half their Speed: nobody fights lying down by choice.
    private static void Rise(Campaign c, CombatUnit u)
    {
        if (!Able(u) || !Body(u).Conditions.Contains("Prone") || Held(u, "Prone") || Speed(c, u) == 0 || u.MovementRemaining < Speed(c, u) / 2) return;
        u.MovementRemaining -= Speed(c, u) / 2; RemoveCondition(c, u, "Prone");
        Add(c, "combat.stand", u.Id, u.Name + "花费一半速度的移动额度起身。", displayText: u.Name + "站起身。");
    }
    // A character kept on the ground (held there, or out of movement) strikes nobody until they are up: they break free, guard themselves or wait.
    private static bool Down(CombatUnit u) => !Npc(u) && Body(u).Conditions.Contains("Prone");
    private void PlanNpc(Campaign c, CombatUnit u)
    {
        var b = Board(c); var definition = BoardCombat.EnemyProfile(c, u);
        if (Able(u)) Notice(c, u);
        if (Able(u) && Searches(c, u)) { Queue(c, new() { Kind = "advance", ActorId = u.Id }); return; }
        if (!Able(u)) { Retreat(c, u); Queue(c, new() { Kind = "advance", ActorId = u.Id }); return; }
        if (Modded(u, m => m.Confused).FirstOrDefault() is { } confusion && Confused(c, u, confusion, definition)) { Queue(c, new() { Kind = "advance", ActorId = u.Id }); return; }
        var locked = Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.LocksAttack).Select(x => x.Hold.Action).ToArray();
        bool slowed = Modded(u, m => m.Slowed).Any();
        double Worth(bool ranged) => StandardMonsters.Routine(definition, ranged, locked).Sum(n => Average(StandardMonsters.Attack(definition, n)!.Damage)) * 0.6;
        // Command: the turn goes as ordered; an approach that ends out of reach of the caster still leaves its action.
        if (Body(u).Holds.FirstOrDefault(h => h.Command is not null) is { } order)
        {
            if (Obey(c, u, order) is { } at)
                Act(at.X, at.Y, b.Units.FirstOrDefault(z => Opposed(u, z) && Standing(z) && CombatGeometry.Reach(b, new() { X = at.X, Y = at.Y, Id = u.Id }, z, StandardMonsters.Reach(definition))), false);
            Queue(c, new() { Kind = "advance", ActorId = u.Id }); return;
        }
        Rise(c, u);
        if (Strain(c, u, definition)) { Queue(c, new() { Kind = "advance", ActorId = u.Id }); return; }
        if (Body(u).Fleeing is null && Body(u).Tether is null && Breaks(c, u)) Bolt(c, u, definition.Flee?.To ?? "");
        // On the run, its turn goes to getting out; with no way open (or on a chain) it fights where it stands.
        var flight = Body(u).Tether is null ? WayOut(c, u) : null; bool withdraw = flight is not null;
        void Act(int x, int y, CombatUnit? target, bool ranged)
        {
            if (SaveActionPlan(c, u, x, y, target is null ? 0 : Worth(ranged)) is { } plan)
                Queue(c, new() { Kind = "monster-action", ActorId = u.Id, TargetId = plan.Aim.Id, MonsterAttack = plan.Action.Name });
            else if (target is not null) foreach (var name in StandardMonsters.Routine(definition, ranged, locked).Take(slowed ? 1 : 99))
                Queue(c, new() { Kind = "attack", ActorId = u.Id, TargetId = target.Id, MonsterAttack = name });
            // A save action that takes its Bonus Action (a trample, a moan), when it would catch anyone; Slow allows only one of the two.
            if (u.BonusActionAvailable && (!slowed || target is null && c.StandardCombatFlow!.Steps.All(s => s.ActorId != u.Id || s.Kind is not ("attack" or "monster-action"))) &&
                SaveActionPlan(c, u, x, y, 0, "bonus") is { } extra)
                Queue(c, new() { Kind = "monster-action", ActorId = u.Id, TargetId = extra.Aim.Id, MonsterAttack = extra.Action.Name });
        }
        // A monster holding someone stays and keeps striking them.
        if (!withdraw && Holds(b).Where(x => x.Hold.SourceId == u.Id && x.Hold.EscapeDc > 0).Select(x => x.Unit).FirstOrDefault(Standing) is { } held)
        {
            Act(u.X, u.Y, CanMelee(c, u, held) ? held : null, false); Queue(c, new() { Kind = "advance", ActorId = u.Id }); return;
        }
        bool melee = StandardMonsters.Best(definition, false) is not null;
        if (SaveActionPlan(c, u, u.X, u.Y, melee ? Worth(false) : Worth(true)) is not null && !withdraw)
        {
            Act(u.X, u.Y, null, false); Queue(c, new() { Kind = "advance", ActorId = u.Id }); return;
        }
        if (!withdraw && StandardMonsters.CanShoot(definition) && (definition.Tactic == "ranged" || !melee))
        { PlanRanged(c, u); return; }
        // Grappled with no one in reach, or wanting only to get away: the action goes to breaking free.
        if (Grip(u) is not null && !Unhindered(u) && (withdraw || !b.Units.Any(z => Opposed(u, z) && Standing(z) && CanMelee(c, u, z))))
        {
            EscapeGrapple(c, u); Queue(c, new() { Kind = "advance", ActorId = u.Id }); return;
        }
        // Held fast with no one in reach: spend the action pulling free and stay put this turn.
        if (Bond(u) is { } bond && SpellCards.Get(bond.Action).Escape is "self" or "reach" or "save" && (withdraw || !b.Units.Any(z => Opposed(u, z) && Standing(z) && CanMelee(c, u, z))))
        {
            Escape(c, u, u); Queue(c, new() { Kind = "advance", ActorId = u.Id }); return;
        }
        List<(int X, int Y)> path;
        CombatUnit? target = null;
        if (flight is not null) path = flight;
        else
        {
            var candidate = b.Units.Where(Prey(b, u)).Select(z => new
            {
                Unit = z,
                Path = CombatGeometry.Path(b, u, (x, y) => CombatGeometry.Reach(b, new() { X = x, Y = y, Id = u.Id }, z, StandardMonsters.Reach(definition)), Through(c, u))
            }).Where(x => CanMelee(c, u, x.Unit) || x.Path.Count > 0)
                .OrderBy(x => DuelOrder(u, x.Unit)).ThenBy(x => x.Path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y))).FirstOrDefault();
            path = candidate?.Path ?? []; target = candidate?.Unit;
            // No way to anyone (the places beside them are taken, or a gap lies between): shoot instead, or press as near as it can get.
            if (target is null && StandardMonsters.CanShoot(definition)) { PlanRanged(c, u); return; }
            if (target is null && b.Units.Where(Prey(b, u)).OrderBy(z => CombatGeometry.Distance(u, z)).FirstOrDefault() is { } wanted)
                for (int feet = 10; path.Count == 0 && feet < CombatGeometry.Distance(u, wanted); feet += 5)
                    path = CombatGeometry.Path(b, u, (x, y) => CombatGeometry.Distance(new() { X = x, Y = y }, wanted) <= feet, Through(c, u));
        }
        int total = path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y)) + (withdraw ? 5 : 0);
        if (total > u.MovementRemaining && !BonusDash(c, u)) { u.ActionAvailable = false; Dash(c, u); Add(c, "combat.dash", u.Id, u.Name + "使用Dash移动，放弃动作攻击。", displayText: u.Name + "疾走。"); }
        var walk = Afforded(b, u, path.TakeWhile(s => !Leashed(c, u, s.X, s.Y)), u.MovementRemaining);
        foreach (var cell in walk) Queue(c, new() { Kind = "move", ActorId = u.Id, X = cell.X, Y = cell.Y });
        if (withdraw && u.MovementRemaining - walk.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y)) >= 5 && total - 5 <= u.MovementRemaining &&
            !Modded(u, m => m.Duel).Any())
        {
            var last = path.Count == 0 ? (u.X, u.Y) : path[^1];
            var exit = Exit(b, new() { X = last.Item1, Y = last.Item2 });
            Queue(c, new() { Kind = "retreat", ActorId = u.Id, X = exit.X, Y = exit.Y });
        }
        else if (target is not null)
        {
            // The monster acts from where its walk ends.
            var end = walk.Count > 0 ? walk[^1] : (X: u.X, Y: u.Y);
            Act(end.X, end.Y, target, false);
        }
        Queue(c, new() { Kind = "advance", ActorId = u.Id });
        NimbleEscape(c, u);
    }
}
