namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    // An enemy's ranged attack: within its long range and not behind total cover.
    private static bool ShotPosition(CombatState b, CombatUnit a, CombatUnit z, int range) => Opposed(a, z) && Standing(z) &&
        CombatGeometry.Distance(a, z) <= range && CombatGeometry.Cover(b, a, z) != 99;
    private static int ShotRange(Campaign c, CombatUnit a) => StandardMonsters.Best(BoardCombat.EnemyProfile(c, a), true)?.LongRange ?? 0;
    private static bool CanShoot(Campaign c, CombatUnit a, CombatUnit z) => Npc(a) && Able(a) && ShotPosition(Board(c), a, z, ShotRange(c, a));
    private static bool RangedThreatened(Campaign c, CombatUnit a) => Board(c).Units.Any(z => Opposed(z, a) && Able(z) &&
        CombatGeometry.Distance(a, z) <= 5 && Sees(c, z, a));
    // Attacks in one Attack action (Extra Attack, Two/Three Extra Attacks); the character sheet's action list states it too.
    public static int AttackCount(Character ch)
    {
        int fighter = NaturalActions.ClassLevel(ch, "fighter");
        if (fighter >= 20) return 4;
        if (fighter >= 11) return 3;
        return new[] { "fighter", "barbarian", "paladin", "ranger", "monk" }.Any(id => NaturalActions.ClassLevel(ch, id) >= 5) ? 2 : 1;
    }
    private static bool Feat(Character ch, string id) => ch.BuildMechanics?.Feats.Contains(id) ??
        (id == "savage-attacker" || ch.TemplateId == CharacterEngine.Fighter && id == "great-weapon-fighting");
    private static bool Mastery(Character ch, string id) { id = MagicItems.BaseId(id); return ch.BuildMechanics?.Masteries.Contains(BuildCatalog.MasteryWeapon(id)) ?? (ch.TemplateId == CharacterEngine.Fighter && id == "greatsword"); }
    private static bool WeaponProficient(Character ch, string id)
    {
        var training = ch.BuildMechanics?.WeaponTraining ?? BuildCatalog.Get().Classes.Single(x => x.Name == ch.ClassName).Weapons;
        return BuildCatalog.Trained(training, PlayCatalog.Equipment(id)!);
    }
    // What gives an attack roll Advantage, each reason in the words the players read. An attack with any is made with it.
    private static string[] Favoring(Campaign c, CombatUnit a, CombatUnit z, int distance)
    {
        var why = Modded(a, m => m.Advantaged).Concat(Modded(z, m => m.Exposed)).Select(h => h.Label).ToList(); // Foresight; Guiding Bolt
        foreach (string s in Body(z).Conditions.Where(s => s is "Unconscious" or "Paralyzed" or "Stunned" or "Blinded" or "Restrained" || s == "Prone" && distance <= 5)) why.Add("目标" + Named([s]));
        if (!Sees(c, z, a)) why.Add("目标看不见攻击者");
        if (HasMasteryEffect(z, "vex", a.Id)) why.Add("目标露出破绽");
        if (Turn(z).Reckless) why.Add("目标鲁莽攻击");
        if (Turn(a).SteadyAim) why.Add("稳定瞄准");
        if (Body(z).MasteryEffects.Any(e => e.Kind == "help" && e.SourceId != a.Id && Opposed(a, z))) why.Add("队友牵制");
        return [.. why.Distinct()];
    }
    // And what gives it Disadvantage.
    private static string[] Hampering(Campaign c, CombatUnit a, CombatUnit z, int distance, bool shot)
    {
        var why = Modded(a, m => m.Hampered).Concat(Modded(z, m => m.Blurred)).Concat(shot ? [] : Modded(a, m => (m.Hindered ?? []).Contains("strength")))
            .Concat(Modded(a, m => m.Duel || m.Goaded).Where(h => h.SourceId != z.Id)).Concat(Modded(a, m => m.Averse).Where(h => h.SourceId == z.Id))
            .Concat(Body(a).Holds.Where(h => h.EscapeDc > 0 && h.SourceId != z.Id)).Select(h => h.Label).ToList();
        if (HasMasteryEffect(a, "sap")) why.Add("攻势受挫");
        foreach (string s in Body(a).Conditions.Where(s => s is "Blinded" or "Poisoned" or "Prone" or "Restrained")) why.Add(Named([s]));
        if (Fears(c, a).Any()) why.Add(Named(["Frightened"]));
        if (Guarded(c, z, a)) why.Add("目标受防护");
        if (Body(z).Conditions.Contains("Prone") && distance > 5) why.Add("目标倒地，离得远");
        if (z.Dodging && Able(z) && Speed(c, z) > 0 && Sees(c, z, a)) why.Add("目标在闪避");
        if (shot && RangedThreatened(c, a)) why.Add("敌人贴身，不好瞄准");
        return [.. why.Distinct()];
    }
    // The attack roll of a weapon or a spell, frozen before any Shield wait. Hide ends on making it.
    private (AttackRoll Roll, int Ward) RollAttack(Campaign c, CombatUnit attacker, CombatUnit defender, int distance, int modifier, string[] favoring, string[] hampering, int damageModifier, int criticalFrom = 20)
    {
        ConsumeAttackMasteries(attacker, defender); Unward(c, attacker); Challenged(c, attacker, [defender]);
        var (mode, why) = RulesEngine.Edge(Lucky(c, attacker) ? [.. favoring, "幸运点"] : favoring, hampering);
        int[] rolls = mode == "normal" ? [D20(c, attacker)] : [D20(c, attacker), D20(c, attacker)];
        int selected = mode == "advantage" ? rolls.Max() : mode == "disadvantage" ? rolls.Min() : rolls[0];
        SetTurn(attacker, t => t with { Attacked = true, SteadyAim = false });
        if (Body(attacker).RageTurnEnds > 0 && Opposed(attacker, defender)) Body(attacker).RageTurnEnds = Board(c).ActiveActorId == attacker.Id ? 2 : 1;
        // XPHB Hide ends on making the attack roll, before a Shield/damage wait.
        if (attacker.BoardEntityId is { } entityId) EncounterConcealment.Reveal(c, entityId);
        int ward = Modded(defender, m => m.Warded > 0).Sum(h => Roll(h.Mods!.Warded));
        var (marks, source) = RollDice(c, attacker, false);
        modifier += marks.Sum() - ward;
        // Guiding Bolt's Advantage and Vicious Mockery's Disadvantage are spent by this attack roll.
        Spend(c, defender, Modded(defender, m => m.Exposed));
        Spend(c, attacker, Modded(attacker, m => m.Hampered));
        int armor = Armor(c, attacker, defender);
        bool hit = selected == 20 || selected != 1 && selected + modifier >= armor;
        // A miss the attacker answers with Heroic Inspiration or a Bardic die (RollAids).
        var aided = Aided(c, attacker, new("", "Attack", rolls, selected, modifier, selected + modifier, armor, hit, mode, TestKind: "attack"), naturals: true);
        if (aided.Rerolled is not null || aided.BonusRolls is not null)
        {
            rolls = aided.Rolls; selected = aided.Selected; modifier = aided.Total - aided.Selected; hit = aided.Success;
            marks = [.. marks, .. aided.BonusRolls ?? []]; source = string.Join("、", new[] { source, aided.BonusSource }.Where(x => !string.IsNullOrEmpty(x)));
        }
        bool critical = hit && (selected >= criticalFrom || distance <= 5 && Body(defender).Conditions.Any(s => s is "Unconscious" or "Paralyzed"));
        return (new AttackRoll(rolls, selected, modifier, selected + modifier, armor, mode, hit, critical, [], [], [], damageModifier, 0, false,
            BonusRolls: marks.Length == 0 ? null : marks, BonusSource: marks.Length == 0 ? null : source, Why: why), ward);
    }
    private void QueueHit(Campaign c, CombatUnit attacker, CombatUnit defender, StandardStrike strike, int ward)
    {
        var b = Board(c); var roll = strike.Roll;
        c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "hit", ActorId = attacker.Id, TargetId = defender.Id, Strike = strike });
        if (ward > 0) Add(c, "blade_ward", defender.Id, $"{string.Join("、", Modded(defender, m => m.Warded > 0).Select(h => h.Label))}：此次攻击掷骰减 [{ward}]，已计入攻击修正。",
            target: attacker.Id, displayText: defender.Name + "的防护干扰了来袭的攻击。");
        if (roll.Hit && !Npc(defender) && Reactions(c, defender, "hit", attacker.Id).Length > 0)
        {
            b.Standard!.Wait = new("reaction", defender.Id, attacker.Id, $"{attacker.Name}的攻击命中你：{roll.Total} 对 AC {roll.ArmorClass}。");
            Add(c, "reaction_wait", defender.Id, b.Standard.Wait.Description, target: attacker.Id,
                displayText: attacker.Name + "的攻击即将命中" + defender.Name + "，等待反应。");
        }
    }
    // `how` is "" for the weapon in hand, or "unarmed", "offhand" (Light property) and "cleave".
    // An enemy's attack is one from its stat block by name (null: its best melee attack).
    // spell: True Strike's cast, whose attack this is.
    private void Attack(Campaign c, CombatUnit attacker, CombatUnit defender, bool opportunity, bool useMastery = false, string? monsterAttack = null, string how = "",
        SheetSpellOption? spell = null)
    {
        var (profile, move, ch, distance, mode, shot, magicExtra, ability, modifier, damageModifier, strong, favoring, hampering) =
            SetUpAttack(c, attacker, defender, monsterAttack, how, spell);
        Reveal(c, attacker);
        var (roll, ward) = RollAttack(c, attacker, defender, distance, modifier, favoring, hampering, damageModifier, ch is null ? 20 : CriticalFrom(ch));
        // Wind Wall: no hit to add a rider to (the miss itself is told as the strike resolves).
        if (shot && CombatGeometry.Deflected(Board(c), attacker, defender)) roll = roll with { Hit = false, Critical = false };
        // The roll may have spent Heroic Inspiration or a Bardic die; what is written back below starts from that.
        if (ch is not null) ch = PartyEngine.CharacterFor(c, attacker.Id);
        bool hit = roll.Hit, critical = roll.Critical;
        bool graze = !hit && ch is not null && !shot && WeaponMastery(ch, profile!.Id) == "graze";
        int count = (move?.Damage[0].Count ?? profile!.Dice) * (critical ? 2 : 1), sides = move?.Damage[0].Die ?? profile!.Die;
        bool savage = hit && ch is not null && profile!.Id != "unarmed" && Feat(ch, "savage-attacker") && !attacker.SavageAttackerUsed;
        bool style = hit && ch is not null && !shot && profile!.TwoHands && !profile.Ranged && Feat(ch, "great-weapon-fighting");
        // A stat block's further damage parts, and its extra damage on an attack with advantage, ride along as extras.
        StandardExtra[]? MonsterExtra() => (move!.Damage.Skip(1).Concat(roll.Mode == "advantage" ? move.AdvantageDamage : []))
            .Select(d => new StandardExtra(move.Label, d.Count, d.Die, d.Bonus, MonsterDamageType(c, defender, d))).ToArray() is { Length: > 0 } x ? x : null;
        var strike = new StandardStrike(roll with { Graze = graze }, count, sides, profile?.DamageType ?? MonsterDamageType(c, defender, move!.Damage[0]),
            opportunity, savage, style, graze ? Math.Max(0, ability) : 0, useMastery, ability,
            Mode: shot ? ch is null ? "ranged" : mode : null, Name: ch is null ? move!.Label : shot || how != "" ? profile!.Name : null,
            Arm: profile?.Id ?? move!.Name, Maximum: ch is not null && MagicItems.Maximum(ch, profile!.Id, CreatureType(c, defender)),
            Extra: !hit ? null : ch is null ? MonsterExtra() :
                (FeatureDamage(c, attacker, defender, ch, profile!, roll, strong) ?? []).Concat(magicExtra is { } more ? [more] : []).ToArray() is { Length: > 0 } all ? all : null);
        if (ch is not null)
        {
            Body(attacker).WeaponSwitched = false;
            if (how != "cleave") SetTurn(attacker, t => t with { CleaveFrom = hit && !shot && !t.Cleaved && WeaponMastery(ch, profile!.Id) == "cleave" ? defender.Id : "" });
            if (shot && profile!.Ammunition && !Turn(attacker).FreeShot) ch = SpendAmmunition(ch, profile);
            SetTurn(attacker, t => t with { FreeShot = false });
            if (shot && profile!.Thrown) ch = ThrowWeapon(c, attacker, defender, ch, how == "offhand");
            PartyEngine.SetCharacter(c, attacker.Id, ch);
            CharacterEngine.Sync(c);
            // Loading allows one shot per action, whatever the number of attacks.
            if (profile!.Loading && how == "") Body(attacker).AttacksRemaining = 0;
        }
        QueueHit(c, attacker, defender, strike, ward);
    }
    // Everything an attack roll is made with, read before anything is rolled or spent. Attack rolls from it; the roll card
    // previews its modifier and Advantage/Disadvantage from the same setup.
    private sealed record AttackSetup(WeaponProfile? Profile, MonsterAttack? Move, Character? Ch, int Distance, string Mode, bool Shot,
        StandardExtra? MagicExtra, int Ability, int Modifier, int DamageModifier, bool Strong, string[] Favoring, string[] Hampering);
    private static AttackSetup SetUpAttack(Campaign c, CombatUnit attacker, CombatUnit defender, string? monsterAttack, string how, SheetSpellOption? spell)
    {
        var profile = Npc(attacker) ? null : how == "unarmed" ? Unarmed(c, attacker) : how == "offhand" ? OffhandWeapon(c, attacker) : Weapon(c, attacker);
        var npc = Npc(attacker) ? BoardCombat.EnemyProfile(c, attacker) : null;
        var move = npc is null ? null : StandardMonsters.Attack(npc, monsterAttack ?? StandardMonsters.Best(npc, false)?.Name)!;
        if (move?.Bloodied is { } less && Bloodied(less.Target ? defender : attacker)) move = move with { Damage = [less.Damage, .. move.Damage.Skip(1)] };
        int distance = CombatGeometry.Distance(attacker, defender);
        var ch = Npc(attacker) ? null : PartyEngine.CharacterFor(c, attacker.Id);
        // A weapon is fired or thrown when the target is out of its melee reach.
        string mode = ch is null ? move!.Melee && CombatGeometry.Reach(Board(c), attacker, defender, move.Reach) ? "melee" : "ranged" : AttackMode(c, attacker, defender, profile!);
        bool shot = mode != "melee";
        string stat = ch is null ? "" : AttackAbility(ch, attacker, profile!);
        var magic = ch is null || how == "unarmed" ? null : WeaponMagic(c, attacker, ch, profile!, defender, mode, stat, spell);
        if (magic is { } m) { profile = m.Profile; stat = m.Ability; }
        int ability = ch is null ? 0 : CharacterEngine.Ability(ch, stat);
        // Magic Weapon: the bonus on the weapon it was cast on.
        int magicBonus = ch is null ? 0 : MagicItems.WeaponBonus(ch, profile!.Id) +
            Modded(attacker, m => m.WeaponBonus > 0 && m.Weapon == profile.Id).Select(h => h.Mods!.WeaponBonus).DefaultIfEmpty(0).Max();
        int modifier = move?.Bonus ?? ability + (profile!.Id == "unarmed" || WeaponProficient(ch!, profile.Id) ? ch!.ProficiencyBonus : 0) - ch!.D20Penalty +
            (profile.Ranged && Feat(ch, "archery") ? 2 : 0) + magicBonus;
        // Dueling: a one-handed melee weapon and no other weapon.
        bool dueling = ch is not null && !shot && !profile!.Ranged && profile.Id != "unarmed" && !profile.TwoHands && Feat(ch, "dueling") && HeldWeapons(ch).Length == 1;
        // The Light property's extra attack and Cleave add the ability modifier only when it is negative.
        int added = how == "cleave" || how == "offhand" && !Feat(ch!, "two-weapon-fighting") ? Math.Min(0, ability) : ability;
        bool strong = stat == "strength", rage = strong && Raging(attacker);
        int damageModifier = move?.Damage[0].Bonus ?? added + profile!.Flat + (dueling ? 2 : 0) + (rage ? RageDamage(ch!) : 0) + magicBonus;
        string[] favoring = [.. Favoring(c, attacker, defender, distance), .. strong && Turn(attacker).Reckless ? ["鲁莽攻击"] : Array.Empty<string>(),
            .. move is not null && FeatureAdvantage(c, attacker, defender, mode == "melee") is { } trait ? [trait] : Array.Empty<string>()];
        string[] hampering = [.. Hampering(c, attacker, defender, distance, shot),
            .. ch is not null && profile!.Heavy && ch.Abilities.Single(a => a.Name == (profile.Ranged ? "dexterity" : "strength")).Score < 13 ? ["武器太重"] : Array.Empty<string>(),
            .. shot && distance > (move?.Range ?? profile!.Normal) ? ["超出正常射程"] : Array.Empty<string>(),
            .. move is not null && !Sees(c, attacker, defender) ? ["看不见目标"] : Array.Empty<string>()];
        return new(profile, move, ch, distance, mode, shot, magic?.Extra, ability, modifier, damageModifier, strong, favoring, hampering);
    }
    private void ResolveStrike(Campaign c, StandardCombatStep step)
    {
        var b = Board(c); var attacker = Unit(c, step.ActorId); var defender = Unit(c, step.TargetId); var strike = step.Strike!;
        var attack = strike.Roll;
        int armor = Armor(c, attacker, defender), armorBeforeParry = armor;
        // Wind Wall: a shot across it misses, whatever it rolled.
        bool deflected = strike.Mode is not null && CombatGeometry.Deflected(b, attacker, defender);
        if (deflected) Add(c, "spell_effect", attacker.Id, $"{attacker.Name}射向{defender.Name}的攻击穿过风墙，被吹偏，自动未命中。", target: defender.Id, displayText: "狂风把射出的投射物卷向高空。");
        bool hit = !deflected && (attack.Selected == 20 || attack.Selected != 1 && attack.Total >= armor);
        // Parry: a melee weapon hit that a few more points of AC would turn aside.
        if (hit && attack.Selected != 20 && !Npc(attacker) && strike.Mode is null && strike.SpellId is null && Reacts(defender) &&
            Features(c, defender)?.Parry is > 0 and var parry && attack.Total < armor + parry)
        {
            defender.ReactionAvailable = false; armor += parry; hit = false;
            Add(c, "monster_reaction", defender.Id, $"{defender.Name}格挡：反应，AC+{parry}（{armor}），{attacker.Name}的攻击（{attack.Total}）落空。", target: attacker.Id,
                displayText: $"{defender.Name}举械格开了攻击。");
        }
        // Mirror Image: a d6 for each duplicate left, and one taking the hit on a 3 or higher; a Blinded attacker isn't fooled.
        if (hit && !Body(attacker).Conditions.Contains("Blinded") && Modded(defender, m => m.Images > 0).FirstOrDefault() is { } images)
        {
            int[] d6 = Enumerable.Range(0, images.Mods!.Images).Select(_ => Roll(6)).ToArray();
            bool decoy = d6.Any(x => x >= 3);
            Add(c, "spell_effect", defender.Id, $"{images.Label}：d6 [{string.Join(",", d6)}]" + (decoy ? $"，一个幻影替{defender.Name}挨了这一击，剩{images.Mods.Images - 1}个。" : "，没有幻影挡下。"),
                target: attacker.Id, displayText: decoy ? $"{attacker.Name}击碎了{defender.Name}的一个幻影。" : $"{attacker.Name}穿过幻影击中了{defender.Name}。");
            if (decoy)
            {
                hit = false;
                if (images.Mods.Images == 1) EndHold(c, defender, images, $"{images.Label}的幻影全部消失，法术结束。", "");
                else Body(defender).Holds = Body(defender).Holds.Select(h => h == images ? h with { Mods = h.Mods! with { Images = h.Mods.Images - 1 } } : h).ToArray();
            }
        }
        bool critical = hit && attack.Critical;
        bool savage = hit && strike.Savage;
        int[] Set() => strike.Maximum ? Enumerable.Repeat(strike.Die, strike.Dice).ToArray() : RollSpellDice(strike.Dice, strike.Die, 0, strike.Explode).Rolls;
        int[] Effective(int[] values) => strike.GreatWeaponFighting ? values.Select(v => Math.Max(3, v)).ToArray() : values;
        int[] raw = hit ? Set() : [], alternate = savage ? Set() : [];
        int[] effective = Effective(alternate).Sum() > Effective(raw).Sum() ? Effective(alternate) : Effective(raw);
        // Shield can turn a formerly hitting Greatsword into a Graze miss as well.
        var ch = Npc(attacker) ? null : PartyEngine.CharacterFor(c, attacker.Id);
        bool graze = !hit && ch is not null && strike.Mode is null && strike.Arm is not null && WeaponMastery(ch, strike.Arm) == "graze";
        int damage = hit ? Math.Max(0, effective.Sum() + attack.DamageModifier) : graze ? Math.Max(0, strike.AbilityModifier) : 0;
        var extras = !hit ? [] : (strike.Extra ?? []).Select(e =>
        {
            int[] rolled = Enumerable.Range(0, e.Dice * (critical ? 2 : 1)).Select(_ => Roll(e.Die)).ToArray();
            return new AttackExtra(e.Name, rolled, rolled.Sum() + e.Flat, e.DamageType);
        }).ToArray();
        int total = damage + extras.Sum(e => e.Damage);
        if (savage) attacker.SavageAttackerUsed = true;
        var result = attack with { ArmorClass = armor, Hit = hit, Critical = critical, DamageRolls = raw, AlternateRolls = alternate, EffectiveDice = effective, Damage = total, Graze = graze, Extras = extras.Length == 0 ? null : extras, DamageType = strike.DamageType };
        string head = strike.SpellId is not null ? $"{attacker.Name}施放{strike.Name}攻击{defender.Name}" :
            strike.Mode == "ranged" ? $"{attacker.Name}以{strike.Name}射击{defender.Name}" :
            strike.Mode == "thrown" ? $"{attacker.Name}投掷{strike.Name}攻击{defender.Name}" :
            strike.Name is not null ? $"{attacker.Name}以{strike.Name}攻击{defender.Name}" :
            $"{attacker.Name}{(strike.Opportunity ? "借机攻击" : "攻击")}{defender.Name}";
        string display = strike.SpellId is not null ? attacker.Name + "的" + strike.Name + "袭向" + defender.Name :
            strike.Mode == "ranged" ? attacker.Name + "以" + strike.Name + "射向" + defender.Name :
            strike.Mode == "thrown" ? attacker.Name + "向" + defender.Name + "投出" + strike.Name :
            attacker.Name + (strike.Name is not null ? "以" + strike.Name : "") + (strike.Opportunity ? "借机攻击" : "攻击") + defender.Name;
        display += hit ? critical ? "，重击命中。" : "，命中。" : graze && damage > 0 ? "，未命中，但擦中了目标。" : "，落空。";
        Add(c, strike.Opportunity ? "opportunity_attack" : "attack", attacker.Id,
            $"{head}：d20 [{string.Join(",", attack.Rolls)}] {(attack.Mode == "normal" ? "" : attack.Mode == "advantage" ? "优势" : "劣势")}{(attack.Why is { } edge ? $"（{edge}）" : "")} {attack.Modifier:+0;-0;+0}" +
            (attack.BonusRolls is { } bonus ? $"（含{attack.BonusSource} {string.Join(",", bonus.Select(d => d.ToString("+0;-0")))}）" : "") + $" = {result.Total} vs AC {armor}{(armor == armorBeforeParry ? ArmorNote(c, attacker, defender) : "")}；" +
            (hit ? $"{(critical ? "重击" : "命中")}，伤害骰[{string.Join(",", raw)}]" +
                (savage ? $" / Savage Attacker [{string.Join(",", alternate)}]" : "") + $"，有效骰[{string.Join(",", effective)}] {attack.DamageModifier:+0;-0;+0} = {damage} {strike.DamageType}。" +
                string.Concat(extras.Select(e => $"{e.Name}[{string.Join(",", e.Rolls)}]，{e.Damage} {e.DamageType}。"))
                : graze ? $"未命中，Graze {damage} {strike.DamageType}（无伤害掷骰）。" : "未命中。"), result, target: defender.Id, displayText: display);
        (int, string)[] parts = [(damage, strike.DamageType), .. extras.Select(e => (e.Damage, e.DamageType))];
        // Uncanny Dodge: the monster halves the damage of a hit it sees coming.
        if (hit && Opposed(attacker, defender) && Reacts(defender) && Features(c, defender)?.UncannyDodge == true && Sees(c, defender, attacker) && total > 1)
        {
            defender.ReactionAvailable = false; parts = Halved(parts);
            Add(c, "monster_reaction", defender.Id, $"{defender.Name}直觉闪避：反应，此次伤害减半（{total}→{total / 2}）。", target: attacker.Id,
                displayText: $"{defender.Name}闪身卸去了一半力道。");
        }
        if (strike.Parried > 0) parts = Lessened(parts, strike.Parried);
        bool bloodied = Bloodied(defender);
        int dealt = Damage(c, defender, attacker.Id, parts, critical);
        if (hit && strike.Mode is null) Retort(c, defender, attacker);
        if (Npc(attacker))
        {
            if (dealt > 0 && bloodied) Rampage(c, attacker);
            if (hit) MonsterHit(c, attacker, defender, StandardMonsters.Attack(BoardCombat.EnemyProfile(c, attacker), strike.Arm)!, dealt);
            Damaged(c, attacker, defender, dealt);
        }
        else if (Settled(strike.SpellId) is { } card) CardHit(c, attacker, defender, card, strike, hit, dealt);
        else if (strike.SpellId is not null) { if (hit) Repel(c, attacker, defender, strike.SpellId); }
        else ApplyMastery(c, attacker, defender, strike, hit, dealt);
        if (hit && strike.Maneuver is { } maneuver && Maneuvers.All[maneuver.Split('/')[0]].When == "hit") ManeuverLands(c, attacker, defender, strike);
        // A melee attack that missed one who can answer it.
        if (!hit && Npc(attacker) && strike.Mode is null && !Npc(defender) && Maneuvers.Ready(PartyEngine.CharacterFor(c, defender.Id), "riposte").Length > 0 && Reacts(defender) && CanMelee(c, defender, attacker))
            c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "missed", ActorId = attacker.Id, TargetId = defender.Id });
    }
    // A flat amount off a hit, from its parts in order.
    private static (int, string)[] Lessened((int Amount, string Type)[] parts, int less) => parts.Select(p => { int cut = Math.Min(less, p.Amount); less -= cut; return (p.Amount - cut, p.Type); }).ToArray();
    private static void SyncCharacter(Campaign c, CombatUnit u)
    {
        if (Npc(u)) return;
        var ch = PartyEngine.CharacterFor(c, u.Id);
        PartyEngine.SetCharacter(c, u.Id, ch with { HitPoints = u.HitPoints, TemporaryHitPoints = Body(u).TemporaryHitPoints, Conditions = Body(u).Conditions.ToArray(),
            Dying = u.HitPoints == 0 && !Body(u).Dead ? new(Body(u).DeathSuccesses, Body(u).DeathFailures, Body(u).Stable) : null });
    }
    private static void RemoveCondition(Campaign c, CombatUnit u, string condition)
    {
        Body(u).Conditions = Body(u).Conditions.Where(s => s != condition).ToArray(); SyncCharacter(c, u);
    }
    private static void Die(Campaign c, CombatUnit u)
    {
        u.HitPoints = 0; Body(u).Dead = true; Body(u).Stable = false;
        Body(u).Conditions = Body(u).Conditions.Concat(["Dead", "Unconscious", "Prone"]).Distinct().ToArray();
        SyncCharacter(c, u);
        if (!Npc(u))
        {
            PartyEngine.SetCharacter(c, u.Id, WearableEquipment.EndOnDeath(PartyEngine.CharacterFor(c, u.Id)) with { DiedAtSeconds = c.ElapsedSeconds });
            CharacterEngine.Sync(c);
        }
        Add(c, "death", u.Id, u.Name + "死亡；治疗与休息不会自动复活。", displayText: u.Name + "死亡。");
    }
    private static void Fall(Campaign c, CombatUnit u, bool told = true)
    {
        Body(u).ZeroHitPointUnconscious = true;
        Body(u).Conditions = Body(u).Conditions.Concat(["Unconscious", "Prone"]).Distinct().ToArray();
        u.Dodging = false; Body(u).RageTurnEnds = 0;
        string dropped = "";
        if (!Npc(u))
        {
            var ch = PartyEngine.CharacterFor(c, u.Id);
            var held = EquipmentLoadout.Held(ch);
            if (held.Length > 0) dropped = "，" + string.Join("、", held.Select(h => h.Item.Name)) + "掉在身边";
            Body(u).DroppedItems = Body(u).DroppedItems.Concat(held.Select(h => new StandardDroppedItem(h.Item.Id, u.X, u.Y, ch.PlayState?.Loadout is null ? null : h.Slot))).ToArray();
            var loadout = EquipmentLoadout.Read(ch);
            foreach (var hand in held) loadout = EquipmentLoadout.Set(loadout, hand.Slot, "");
            ch = EquipmentLoadout.Commit(ch, loadout);
            PartyEngine.SetCharacter(c, u.Id, ch);
        }
        SyncCharacter(c, u);
        CharacterEngine.Sync(c);
        if (told) Add(c, "unconscious", u.Id, u.Name + "降至0HP，昏迷并倒地" + dropped + "；尚未掷死亡豁免。", displayText: u.Name + "倒地昏迷。");
    }
    // "immune", "resistant", "vulnerable" or "": an enemy's from its stat block, a player's from build and Rage.
    private static string Defense(Campaign c, CombatUnit u, string type)
    {
        bool Has(IEnumerable<string>? list) => list?.Any(r => r.Equals(type, StringComparison.OrdinalIgnoreCase)) == true;
        // A spell's Resistance (Protection from Energy, Stoneskin).
        bool warded = Modded(u, m => (m.Resist ?? []).Contains(type)).Any();
        // Silence: no Thunder damage in it; Mind Blank: no Psychic.
        if (type == "Thunder" && Silenced(c, u) || Modded(u, m => (m.Shielded ?? []).Contains(type)).Any()) return "immune";
        if (Npc(u)) return BoardCombat.EnemyProfile(c, u).Stats is not { } s ? warded ? "resistant" : "" :
            Has(s.Immunities) ? "immune" : Has(s.Resistances) || warded || Body(u).Conditions.Contains("Petrified") ? "resistant" : Has(s.Vulnerabilities) ? "vulnerable" : "";
        return Has(PartyEngine.CharacterFor(c, u.Id).BuildMechanics?.Resistances) || Raging(u) && type is "Bludgeoning" or "Piercing" or "Slashing" ||
            warded || Body(u).Conditions.Contains("Petrified") ? "resistant" : "";
    }
    // A damage part "of a type chosen" by the monster: the one its target resists least.
    private static string MonsterDamageType(Campaign c, CombatUnit target, RuleDamage d) => d.Choices is { Length: > 0 } choices
        ? choices.OrderBy(t => Defense(c, target, t) switch { "vulnerable" => 0, "" => 1, "resistant" => 2, _ => 3 }).First() : d.Type;
    // from: who dealt it (an ally of a duelist breaks the duel).
    private int Damage(Campaign c, CombatUnit u, string from, int amount, string type, bool critical = false, bool concentrationCheck = true) =>
        Damage(c, u, from, [(amount, type)], critical, concentrationCheck);
    // One hit can carry several damage types; each is resisted on its own and all of it lands at once.
    private int Damage(Campaign c, CombatUnit u, string from, (int Amount, string Type)[] parts, bool critical = false, bool concentrationCheck = true)
    {
        int before = u.HitPoints, dealt = Hurt(c, u, from, parts, critical, concentrationCheck);
        Split(c, u, before, parts.Where(p => p.Amount > 0).Select(p => p.Type).ToArray());
        return dealt;
    }
    private int Hurt(Campaign c, CombatUnit u, string from, (int Amount, string Type)[] parts, bool critical, bool concentrationCheck)
    {
        parts = parts.Where(p => p.Amount > 0).ToArray();
        if (parts.Length == 0 || Body(u).Dead) return 0;
        if (from != u.Id && Modded(u, m => m.Sealed).FirstOrDefault() is { } sphere)
        {
            Add(c, "spell_effect", u.Id, $"{sphere.Label}挡住了对{u.Name}的伤害。", displayText: $"{sphere.Label}把伤害挡在外面。");
            return 0;
        }
        // Ray of Enfeeblement: the dealer's damage is a die less, taken from its largest part.
        if (Board(c).Units.FirstOrDefault(x => x.Id == from) is { } dealer && Modded(dealer, m => m.Weakens > 0).FirstOrDefault() is { } weak)
        {
            int cut = Roll(weak.Mods!.Weakens); int largest = Array.IndexOf(parts, parts.MaxBy(p => p.Amount));
            parts[largest] = (Math.Max(0, parts[largest].Amount - cut), parts[largest].Type);
            Add(c, "spell_effect", dealer.Id, $"{weak.Label}：{dealer.Name}的伤害减少1d{weak.Mods.Weakens} [{cut}]。", target: u.Id, displayText: $"{dealer.Name}的攻击软弱无力。");
            parts = parts.Where(p => p.Amount > 0).ToArray();
            if (parts.Length == 0) return 0;
        }
        var npc = Npc(u) ? BoardCombat.EnemyProfile(c, u) : null;
        if (parts.Where(p => Defense(c, u, p.Type) == "immune").Select(p => p.Type).Distinct().ToArray() is { Length: > 0 } immune)
        {
            Add(c, "immunity", u.Id, u.Name + "对" + string.Join("/", immune) + "伤害免疫。", displayText: u.Name + "免疫了这部分伤害。");
            parts = parts.Where(p => !immune.Contains(p.Type)).ToArray();
            if (parts.Length == 0) return 0;
        }
        int amount = parts.Sum(p => Defense(c, u, p.Type) switch { "vulnerable" => p.Amount * 2, "resistant" => p.Amount / 2, _ => p.Amount });
        string type = string.Join("/", parts.Select(p => p.Type).Distinct());
        // Resistance: once a turn, damage with its type is a die less in total.
        int serial = Board(c).Standard!.TurnSerial;
        if (amount > 0 && Modded(u, m => m.Reduce > 0).FirstOrDefault(h => h.Spent != serial && parts.Any(p => p.Type == h.Mods!.ReduceType)) is { } ward)
        {
            int cut = Roll(ward.Mods!.Reduce); amount = Math.Max(0, amount - cut);
            Body(u).Holds = Body(u).Holds.Select(h => h == ward ? h with { Spent = serial } : h).ToArray();
            Add(c, "spell_effect", u.Id, $"{ward.Label}：{u.Name}受到的{ward.Mods.ReduceType}伤害减少1d{ward.Mods.Reduce} [{cut}]。", target: ward.SourceId,
                displayText: $"{ward.Label}护住了{u.Name}。");
        }
        if (amount <= 0)
        {
            Add(c, "damage", u.Id, u.Name + "减免后承受0点伤害。", displayText: u.Name + "抵消了这次伤害。");
            return 0;
        }
        WakeHolds(c, u, amount >= u.HitPoints + Body(u).TemporaryHitPoints); Interfered(c, u, from);
        // Warding Bond: its caster takes the same amount.
        foreach (var bond in Modded(u, m => m.Bond).ToArray())
            if (Board(c).Units.FirstOrDefault(x => x.Id == bond.SourceId) is { } keeper && keeper.Id != u.Id && !Body(keeper).Dead && !keeper.Withdrawn)
            {
                Add(c, "spell_effect", keeper.Id, $"{bond.Label}：{keeper.Name}承受与{u.Name}相同的{amount}点伤害。", target: u.Id, displayText: $"{keeper.Name}分担了{u.Name}的伤痛。");
                Damage(c, keeper, from, amount, parts[0].Type);
            }
        if (npc?.Stats?.Features.RegenerationStoppedBy is { Length: > 0 } stops && parts.Any(p => stops.Contains(p.Type))) Body(u).RegenerationStopped = true;
        var state = Body(u);
        int absorbed = Math.Min(amount, state.TemporaryHitPoints);
        state.TemporaryHitPoints -= absorbed;
        int remaining = amount - absorbed;
        int old = u.HitPoints;
        // The damage is told first; falling and dying follow it in the record.
        Action? after = null; bool dies = false;
        // Any actual damage at 0HP causes a failure, including damage absorbed by temporary HP.
        if (old == 0)
        {
            state.Stable = false; state.DeathFailures += critical ? 2 : 1;
            if (amount >= u.MaxHitPoints || state.DeathFailures >= 3) { dies = true; after = () => Die(c, u); }
        }
        else
        {
            u.HitPoints = Math.Max(0, old - remaining);
            // Death Ward: the first drop to 0 leaves it at 1.
            if (u.HitPoints == 0 && Modded(u, m => m.DeathWard).FirstOrDefault() is { } deathWard)
            {
                u.HitPoints = 1;
                EndHold(c, u, deathWard, $"{deathWard.Label}：{u.Name}降到1HP而非0，法术结束。", $"{u.Name}在倒下前被{deathWard.Label}护住了。");
            }
            if (u.HitPoints == 0 && npc is not null && StandardMonsters.Features(npc)?.UndeadFortitude == true && !parts.Any(p => p.Type == "Radiant") && !critical)
            {
                int bonus = StandardMonsters.Save(npc, "constitution") ?? 0, dc = 5 + amount, die = Roll(20); bool success = die + bonus >= dc;
                if (success) u.HitPoints = 1;
                Add(c, "undead_fortitude", u.Id, $"Undead Fortitude：CON d20 [{die}] {bonus:+0;-0;+0} = {die + bonus} vs DC{dc}；" + (success ? "降至1HP而非0。" : "失败。"),
                    check: new("constitution", "Undead Fortitude", [die], die, bonus, die + bonus, dc, success, "normal", Source: "XMM", TestKind: "save"),
                    displayText: success ? u.Name + "勉强撑住，没有倒下。" : u.Name + "未能撑住这次重创。");
            }
            if (u.HitPoints == 0 && remaining - old < u.MaxHitPoints) RelentlessEndurance(c, u);
            if (u.HitPoints == 0)
            {
                // A monster at 0HP dies outright; only a character falls and makes death saves.
                bool npcFalls = Npc(u), massive = remaining - old >= u.MaxHitPoints;
                dies = npcFalls || massive;
                after = () =>
                {
                    Fall(c, u, told: !npcFalls);
                    if (npcFalls || massive) Die(c, u);
                    if (npcFalls) DeathThroes(c, u);
                };
            }
        }
        SyncCharacter(c, u); Emerge(c, u, "受了伤");
        Add(c, "damage", u.Id, $"{u.Name}承受{amount}点{type}伤害（临时HP吸收{absorbed}）；HP {u.HitPoints}/{u.MaxHitPoints}{(u.HitPoints > 0 && Bloodied(u) ? "（浴血）" : "")}，临时HP {state.TemporaryHitPoints}。",
            displayText: $"{u.Name}受到{amount}点伤害" + (absorbed > 0 ? $"，临时防护吸收{absorbed}点" : "") +
                (dies || state.Dead ? "，已死亡。" : u.HitPoints == 0 ? "，倒地昏迷。" : Bloodied(u) && old > u.MaxHitPoints / 2 ? "，浴血。" : "。"));
        after?.Invoke();
        // Tasha's Hideous Laughter: each time it takes damage, the save again, with Advantage.
        foreach (var hold in state.Holds.Where(h => h.HurtSave).ToArray()) if (!state.Dead && state.Holds.Contains(hold)) RepeatSave(c, u, hold, true);
        if (concentrationCheck && !Npc(u) && ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, u.Id)) is not null)
        {
            int dc = Math.Min(30, Math.Max(10, amount / 2));
            c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "concentration", ActorId = u.Id, TargetId = u.Id, SaveDc = dc });
            if (!SaveIsAnswered(c, u)) return amount;
            Board(c).Standard!.Wait = new("concentration", u.Id, u.Id, $"受到{amount}点伤害，要过DC{dc} Constitution豁免才能保持专注，也可以放弃专注。");
            Add(c, "concentration_wait", u.Id, Board(c).Standard!.Wait!.Description, displayText: u.Name + "受伤后等待专注豁免。");
        }
        return amount;
    }
    private static int Heal(Campaign c, CombatUnit u, int amount)
    {
        if (Body(u).Dead) return 0;
        // Chill Touch: no Hit Points come back while it holds.
        int actual = Modded(u, m => m.NoHealing).Any() ? 0 : Math.Min(Math.Max(0, amount), u.MaxHitPoints - u.HitPoints);
        int previousSpeed = Speed(c, u);
        u.HitPoints += actual;
        if (actual > 0)
        {
            Body(u).DeathSuccesses = Body(u).DeathFailures = 0; Body(u).Stable = false;
            if (Body(u).ZeroHitPointUnconscious) RemoveCondition(c, u, "Unconscious");
            Body(u).ZeroHitPointUnconscious = false;
            if (Board(c).ActiveActorId == u.Id) u.MovementRemaining += Math.Max(0, Speed(c, u) - previousSpeed) * (1 + Body(u).DashesThisTurn);
        }
        SyncCharacter(c, u); return actual;
    }
    private void DeathSave(Campaign c, CombatUnit u)
    {
        // Beacon of Hope: Advantage on death saves.
        bool lucky = Lucky(c, u) || Favored(u, "death");
        int[] rolls = lucky ? [D20(c, u), D20(c, u)] : [D20(c, u)];
        int roll = rolls.Max(), modifier = (Npc(u) ? 0 : -PartyEngine.CharacterFor(c, u.Id).D20Penalty) + (Npc(u) ? 0 : WearableEquipment.SaveBonus(PartyEngine.CharacterFor(c, u.Id)));
        // Bless and Bane count on a death save like on any saving throw.
        var (marks, source) = RollDice(c, u, true); modifier += marks.Sum();
        var saved = Aided(c, u, new("", "Death Saving Throw", rolls, roll, modifier - marks.Sum(), roll + modifier, 10, roll == 20 || roll != 1 && roll + modifier >= 10,
            lucky ? "advantage" : "normal", BonusRolls: marks.Length == 0 ? null : marks, BonusSource: source, TestKind: "save"), naturals: true);
        roll = saved.Selected; modifier = saved.Total - saved.Selected;
        bool revives = roll == 20;
        if (!revives)
        {
            if (roll == 1) Body(u).DeathFailures += 2;
            else if (roll + modifier >= 10) Body(u).DeathSuccesses++;
            else Body(u).DeathFailures++;
        }
        bool dies = !revives && Body(u).DeathFailures >= 3, stable = !revives && !dies && Body(u).DeathSuccesses >= 3;
        // The save is told first; the healing, death or stability it causes follows it in the log.
        Add(c, "death_save", u.Id, $"{u.Name}死亡豁免 d20 [{roll}] {modifier:+0;-0;+0}；" +
            (dies ? "已经死亡。" : revives ? "自然20恢复1HP，仍倒地。" : stable ? "已稳定，仍0HP昏迷；累计重置。" : $"成功{Body(u).DeathSuccesses}、失败{Body(u).DeathFailures}。"),
            check: saved,
            displayText: u.Name + "进行死亡豁免，" + (dies ? "未能撑住，已经死亡。" : revives ? "恢复1点生命，苏醒但仍倒地。" :
                stable ? "伤势稳定，仍未苏醒。" : $"累计成功{Body(u).DeathSuccesses}次、失败{Body(u).DeathFailures}次。"));
        if (revives) Heal(c, u, 1);
        else if (dies) Die(c, u);
        else if (stable) MakeStable(c, u);
        // The count goes with the character: a truce or an escape leaves the fight but not the dying.
        else SyncCharacter(c, u);
        if (u.HitPoints == 0) Queue(c, new() { Kind = "advance", ActorId = u.Id });
    }
    private static void MakeStable(Campaign c, CombatUnit u)
    {
        Body(u).Stable = true; Body(u).DeathSuccesses = Body(u).DeathFailures = 0; SyncCharacter(c, u);
    }
    private void Stabilize(Campaign c, CombatUnit actor, CombatUnit target)
    {
        var ch = PartyEngine.CharacterFor(c, actor.Id);
        if (HealersKit.Left(ch) > 0)
        {
            PartyEngine.SetCharacter(c, actor.Id, HealersKit.Use(ch)); MakeStable(c, target);
            string told = $"{actor.Name}用医疗包给{target.Name}包扎，伤势稳定，仍未苏醒。";
            Add(c, "stabilize", actor.Id, told, target: target.Id, displayText: told);
            return;
        }
        var check = new RulesEngine(dice).SheetTest(ch, new("medicine", "Medicine", "wisdom", "Medicine", 0, false), "normal", Lucky(c, actor));
        check = Aided(c, actor, CheckDice(c, actor, check with { Dc = 10, HasDc = true, Success = check.Total >= 10 }));
        if (check.Success) MakeStable(c, target);
        Add(c, "stabilize", actor.Id, $"{actor.Name}急救{target.Name}：{RollText(check)} vs DC10；" +
            (check.Success ? "目标已稳定，仍0HP昏迷。" : "未能稳定，未恢复HP。"), check: check, target: target.Id,
            displayText: actor.Name + "急救" + target.Name + (check.Success ? "，使其伤势稳定，仍未苏醒。" : "，未能稳定伤势。"));
    }
}
