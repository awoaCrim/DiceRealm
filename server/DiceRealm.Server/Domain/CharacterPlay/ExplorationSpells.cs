using System.Security.Cryptography;
using System.Text;

namespace DiceRealm.Server.Domain;

// Spells cast outside a fight, settled from their cards like the ones cast in it: healing, Temporary Hit Points and the
// lasting effects a caster puts on itself and its companions (Bless, Mage Armor, Guidance...). What a spell leaves on a
// character is a timed effect carrying the same hold a fight uses; a fight takes those holds onto its units and gives the
// ones still running back when it ends. Spells aimed at foes, or that need a save or an attack, start no fight here: the
// DM rules on them.
public static class ExplorationSpells
{
    public sealed record Plan(string Key, SheetSpellOption Source, SpellCard Card, int Slot, string[] Targets, string Choice);

    // A card a caster can settle outside a fight: no attack, save or foe, and something to heal, shield or lend.
    private static bool Settles(SpellCard card) => card.Complete && card.Time is "action" or "bonus" or "long" && card.Attack == "" && card.Save == "" &&
        card.Who != "foe" && (card.Target is "self" or "creature" or "creatures" || card.Target == "area" && StandardCombatEngine.Heals(card)) && card.Darts == 0 && !card.Ready && !card.Moves &&
        card.Sustain.Length == 0 && card.Weapon is not { Strike: true } && card.Commands.Length == 0 && card.Teleport == 0 &&
        (card.Revive > 0 || card.TempHpPool > 0 || StandardCombatEngine.Heals(card) || card.Cures.Length > 0 || card.TempHp is not null || card.Stabilize || card.Effect is { Conditions.Length: 0, TurnDamage.Length: 0, Mods: not null });
    // What of these a character has: conditions, exhaustion, a lowered maximum, a curse spell's effect.
    private static string[] Curable(Character ch, string[] cures) => cures.Where(x => x switch
    {
        "exhaustion" => ch.Exhaustion > 0,
        "drain" => ch.DrainedHitPoints > 0,
        "curse" => (ch.Effects ?? []).Any(e => e.Hold is { } h && SpellCards.All.TryGetValue(h.Action, out var k) && k.Curse),
        "Unconscious" => ch.Conditions.Contains(x) && ch.HitPoints > 0,
        _ => ch.Conditions.Contains(x)
    }).ToArray();
    // A healing spell goes to the hurt, a restoration to one with something it ends.
    private static bool Needs(Campaign c, string id, SpellCard card) => card.Respite && (PartyEngine.CharacterFor(c, id).Effects ?? []).Any(e => e.Id == card.Id) ? false : card.Revive > 0 || !StandardCombatEngine.Heals(card) && card.Cures.Length == 0 || card.Effect is not null ||
        StandardCombatEngine.Heals(card) && Wounded(c, id) || Curable(PartyEngine.CharacterFor(c, id), card.Cures).Length > 0;

    public static Plan[] Plans(Campaign c)
    {
        var ch = PlayResources.Ensure(c.ActingCharacter); string caster = c.ActingActorId;
        if (ch.HitPoints <= 0 || ch.Conditions.Any(x => x is "Unconscious" or "Incapacitated" or "Paralyzed" or "Petrified" or "Stunned")) return [];
        // The party travels together: anyone in it can be touched.
        var party = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => p.Id).ToArray();
        var result = new List<Plan>();
        foreach (var s in CharacterPlayEngine.SpellSources(ch).Where(s => s.Available && s.Ability != "" && (s.Resource == "" || s.Remaining > 0) &&
                     !s.Id.EndsWith("/feature", StringComparison.Ordinal) && !s.Ritual))
        {
            if (!SpellCards.All.TryGetValue(s.SpellId, out var card) || !Settles(card)) continue;
            if (!SpellMaterials.Ready(c, ch, s, card)) continue;
            // Shillelagh needs its club or quarterstaff in hand.
            if (card.Weapon is { } weapon && (PlayCatalog.ActiveWeapon(ch) is not { } held || weapon.Ids.Length > 0 && !weapon.Ids.Contains(held.Id))) continue;
            int slot = SlotLevel(s.Resource);
            string[][] groups = card.Revive > 0
                ? PartyEngine.Characters(c).Where(x => x.Id != caster && Remains.Here(c, x.Id) && StandardCombatEngine.Revivable(x.Character, c.ElapsedSeconds, card)).Select(x => new[] { x.Id }).ToArray()
                : card.Target switch
            {
                "self" => [[caster]],
                // Healing goes to the wounded, Mage Armor to the unarmored; a spell at a creature "you can see" needs sight.
                "creature" => party.Where(id => Needs(c, id, card) && StandardCombatEngine.Takes(PartyEngine.CharacterFor(c, id), caster, id, card) && (!card.Stabilize || ExplorationDying.Dying(PartyEngine.CharacterFor(c, id))) && (card.Effect?.Mods?.ArmorBase is not > 0 || !CharacterEngine.Armored(PartyEngine.CharacterFor(c, id))) &&
                    (!card.Seen || !ch.Conditions.Contains("Blinded"))).Select(id => new[] { id }).ToArray(),
                // Healing several creatures goes to the wounded (Mass Healing Word).
                _ => Groups(party.Where(id => Needs(c, id, card)).ToArray(), card.Count + card.PerSlot * Math.Max(0, slot - card.Level))
            };
            string[] choices = card.Skills.Length > 0 ? card.Skills : card.DamageChoices.Length > 0 ? card.DamageChoices : card.Abilities.Length > 0 ? card.Abilities : [""];
            foreach (var group in groups)
                // Lesser Restoration ends the one condition picked from those the target has.
                foreach (var choice in card.CureOne ? Curable(PartyEngine.CharacterFor(c, group[0]), card.Cures) : choices)
                    result.Add(new("spell/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.Id + "|" + string.Join(",", group) + "|" + choice))),
                        s, card, slot, group, choice));
        }
        return result.ToArray();
    }
    public static string Label(Campaign c, Plan p) => p.Source.Name + " / " + string.Join("、", p.Targets.Select(id => Name(c, id))) +
        (p.Choice == "" ? "" : " · " + p.Choice) + "（" + p.Source.Source + "）";
    // A spell whose caster picks a skill, a damage type or an ability: the same casting, told without the pick.
    public static CandidateForm? Form(Campaign c, Plan p) => p.Choice == "" || p.Card.CureOne ? null : new(Label(c, p with { Choice = "" }), p.Choice, Note(c, p with { Choice = "" }));
    private static string Name(Campaign c, string id) => PartyEngine.CharacterFor(c, id).Name;
    private static bool Wounded(Campaign c, string id) { var ch = PartyEngine.CharacterFor(c, id); return ch.HitPoints < ch.MaxHitPoints; }
    public static string Targets(Campaign c, Plan p) => string.Join("、", p.Targets.Select(id => Name(c, id)));
    public static SheetCast Way(Campaign c, Plan p) => new(p.Source.SpellId, p.Source.Name, Targets(c, p), p.Choice,
        p.Card.Level == 0 ? "戏法" : p.Source.Resource == "" ? "" : MagicItems.Spent(p.Source), Does(c, p), p.Card.Concentration ? Math.Max(1, p.Card.Duration / 10) : 0);
    public static string Note(Campaign c, Plan p) => Does(c, p) + (p.Card.Concentration ? $"专注最多{Math.Max(1, p.Card.Duration / 10)}分钟，替换原专注。" : "");
    private static string Does(Campaign c, Plan p)
    {
        var card = p.Card;
        string cures = card.Cures.Length == 0 ? "" : "解除" + (card.CureOne ? StandardCombatEngine.CureName(p.Choice) : string.Join("、", card.Cures.Select(StandardCombatEngine.CureName)));
        string what = card.Revive > 0 ? (card.ReviveFull ? "复活并恢复全部生命" : "复活并恢复1点生命") + (card.Ordeal ? "，D20检定-4（每次长休减1）" : "") : card.HealFull ? "恢复全部生命" : card.HealPool > 0 ? $"共{card.HealPool}点生命分给目标，伤势最重者优先" : card.Heal is not null ? $"恢复{StandardCombatEngine.HealText(c.ActingCharacter, p.Card, p.Source, p.Slot)}生命" :
            card.TempHp is { } temp ? $"获得{temp.Count + (card.TempHpUpcast?.Count ?? 0) * Above(p)}{(temp.Die > 0 ? "d" + temp.Die : "")}" +
                $"{(temp.Bonus + (card.TempHpUpcast?.Bonus ?? 0) * Above(p) is var flat and not 0 ? (temp.Die > 0 ? $"+{flat}" : flat.ToString()) : "")}临时生命"  : card.Stabilize ? "稳定伤势，仍0HP昏迷" : "";
        string lasting = Effect(c, p, p.Targets[0]) is { } e ? StandardCombatEngine.Describe(card, e, Above(p)) : "";
        return string.Join("；", new[] { what, cures, lasting }.Where(x => x != "")) + "。";
    }
    private static int Above(Plan p) => Math.Max(0, p.Slot - p.Card.Level);
    // The card's effect with the caster's pick (Resistance's damage type, Guidance's skill) filled in.
    private static RuleEffect? Effect(Campaign c, Plan p, string id) => p.Card.Effect is not { } e ? null :
        StandardCombatEngine.Fill(p.Card, e, p.Choice, PartyEngine.CharacterFor(c, id), p.Slot);

    public static string Cast(Campaign c, string key, RulesEngine rules)
    {
        var p = Plans(c).Single(x => x.Key == key); var card = p.Card; var s = p.Source; string caster = c.ActingActorId;
        int Roll(int sides) => rules.RollDice(1, sides)[0];
        var ch = c.ActingCharacter;
        var (read, check, _) = MagicItems.ReadCheck(ch, s, Roll);
        if (!read)
        {
            c.ActingCharacter = MagicItems.Spend(ch, s.Resource);
            CharacterEngine.Advance(c, NaturalActions.ExplorationSeconds);
            return $"{ch.Name}{check}。";
        }
        ch = SpellMaterials.Spend(c, ch, s, card);
        if (s.Resource != "") ch = MagicItems.Spend(ch, s.Resource);
        var shown = MagicItems.Reveal(ch);
        var told = new List<string>();
        if (check != "") told.Add(check);
        if (!ReferenceEquals(shown, ch)) told.Add("隐形结束");
        ch = shown;
        if (card.Concentration) ch = ch with { Concentration = new(s.SpellId, s.Source, c.ElapsedSeconds + 6L * card.Duration) };
        c.ActingCharacter = ch;
        // Raise Dead and the like take an hour to cast; Revivify an action.
        if (card.Revive > 0)
        {
            var back = StandardCombatEngine.Revived(PartyEngine.CharacterFor(c, p.Targets[0]), card);
            PartyEngine.SetCharacter(c, p.Targets[0], back); c.GameEnded = GameLifecycle.GameOver(c);
            CharacterEngine.Advance(c, Math.Max(card.CastSeconds, NaturalActions.ExplorationSeconds));
            return $"{ch.Name}施放{s.Name}（{s.Source}）" + (s.Resource == "" ? "" : "，消耗" + MagicItems.Spent(s)) + $"：{back.Name}复活，HP {back.HitPoints}/{back.MaxHitPoints}" +
                (card.Ordeal ? "，D20检定-4（每次长休减1）" : "") + "。";
        }
        if (card.TempHpPool > 0)
        {
            int each = card.TempHpPool / p.Targets.Length;
            foreach (var id in p.Targets) { var t = PartyEngine.CharacterFor(c, id); PartyEngine.SetCharacter(c, id, t with { TemporaryHitPoints = Math.Max(t.TemporaryHitPoints, each) }); }
            told.Add(string.Join("、", p.Targets.Select(id => Name(c, id))) + $"各获得{each}临时HP");
        }
        if (StandardCombatEngine.Heals(card) || card.Cures.Length > 0)
        {
            var (count, bonus, maximize, life) = card.Heal is null ? (0, 0, false, false) : StandardCombatEngine.HealPlan(ch, card, s, p.Slot);
            int die = card.Heal?.Die ?? 0;
            int[] rolls = maximize ? [] : Enumerable.Range(0, count).Select(_ => Roll(die)).ToArray();
            string how = card.Heal is null ? "" : "（" + (count > 0 ? $"{count}d{die} " + (maximize ? "Supreme Healing最大值" : "[" + string.Join(",", rolls) + "]") + $" {bonus:+0;-0;+0}" : bonus.ToString()) + "）";
            bool others = false; int pool = card.HealPool;
            foreach (var id in card.HealPool > 0 ? p.Targets.OrderBy(id => PartyEngine.CharacterFor(c, id) is var t ? t.HitPoints - t.MaxHitPoints : 0).ToArray() : p.Targets)
            {
                var t = PartyEngine.CharacterFor(c, id);
                bool most = maximize || (t.Effects ?? []).Any(x => x.Hold?.Mods?.MaxHealing == true);
                int amount = card.HealFull ? t.MaxHitPoints : card.HealPool > 0 ? Math.Min(pool, t.MaxHitPoints - t.HitPoints) : (most ? count * die : rolls.Sum()) + bonus;
                int actual = StandardCombatEngine.Heals(card) ? Heal(c, id, amount) : 0; pool -= actual;
                others |= actual > 0 && id != caster;
                var cured = Cure(c, id, card.CureOne ? [p.Choice] : card.Cures);
                told.Add(Name(c, id) + string.Join("，", new[] { StandardCombatEngine.Heals(card) ? $"恢复{actual}HP{how}" : "",
                    cured.Length > 0 ? "解除" + string.Join("、", cured) : "" }.Where(x => x != "")));
            }
            if (others && life && ch.Advancement!.Classes.Any(x => x.ClassId == "cleric" && x.Level >= 6))
                told.Add($"Blessed Healer：{ch.Name}恢复{Heal(c, caster, 2 + p.Slot)}HP");
        }
        // Prayer of Healing: a Short Rest's benefits too, and its mark until a Long Rest.
        if (card.Respite)
            foreach (var id in p.Targets)
            {
                var t = PlayResources.ShortRest(PartyEngine.CharacterFor(c, id)) with { ShortRestDiceAvailable = true };
                PartyEngine.SetCharacter(c, id, t with { Effects = [.. (t.Effects ?? []).Where(x => x.Id != card.Id), new(card.Id, card.Label, long.MaxValue)] });
            }
        // Spare the Dying.
        if (card.Stabilize)
        {
            PartyEngine.SetCharacter(c, p.Targets[0], ExplorationDying.Stabilize(PartyEngine.CharacterFor(c, p.Targets[0]), c.ElapsedSeconds, rules));
            told.Add($"{Name(c, p.Targets[0])}伤势稳定，仍0HP昏迷");
        }
        if (card.TempHp is { } temp)
        {
            var up = card.TempHpUpcast; int above = Above(p);
            int[] rolls = Enumerable.Range(0, temp.Count + (up?.Count ?? 0) * above).Select(_ => Roll(temp.Die)).ToArray();
            int amount = rolls.Sum() + temp.Bonus + (up?.Bonus ?? 0) * above;
            var target = PartyEngine.CharacterFor(c, caster);
            PartyEngine.SetCharacter(c, caster, target with { TemporaryHitPoints = Math.Max(target.TemporaryHitPoints, amount) });
            told.Add($"{ch.Name}获得{amount}临时HP（现为{Math.Max(target.TemporaryHitPoints, amount)}）");
        }
        if (Effect(c, p, p.Targets[0]) is { } e)
        {
            long until = card.Concentration ? c.ElapsedSeconds + 6L * card.Duration : c.ElapsedSeconds + 6L * Math.Max(1, card.Duration);
            foreach (var id in p.Targets)
            {
                // Each target's own weapon (Magic Weapon).
                var mods = Effect(c, p, id)!.Mods;
                mods = mods is { Retort.Length: > 0 } m ? m with { Retort = StandardCombatEngine.Lasting(card, m.Retort, Above(p)) } : mods;
                var hold = new StandardHold(caster, card.Id, card.Label, [], "spell", 0, Ability: mods?.Deters ?? "", Dc: mods?.Deters is { Length: > 0 } ? s.SaveDc : 0, Mods: mods);
                var target = PartyEngine.CharacterFor(c, id);
                PartyEngine.SetCharacter(c, id, target with { Effects = [.. (target.Effects ?? []).Where(x => x.Id != card.Id), new(card.Id, card.Label, until, hold)] });
            }
            told.Add(string.Join("、", p.Targets.Select(id => Name(c, id))) + "：" + StandardCombatEngine.Describe(card, e, Above(p)));
        }
        // Casting takes its action's six seconds, or its minutes; Sync drops whatever an old concentration held.
        CharacterEngine.Advance(c, Math.Max(card.CastSeconds, NaturalActions.ExplorationSeconds));
        return $"{ch.Name}施放{s.Name}（{s.Source}）" + (s.Resource == "" ? "" : "，消耗" + MagicItems.Spent(s)) + "：" + string.Join("；", told) + "。";
    }
    private static string[] Cure(Campaign c, string id, string[] cures)
    {
        var ch = PartyEngine.CharacterFor(c, id); var cured = Curable(ch, cures);
        foreach (var x in cured)
            ch = x switch
            {
                "exhaustion" => ch with { Exhaustion = ch.Exhaustion - 1 },
                "drain" => ch with { MaxHitPoints = ch.MaxHitPoints + ch.DrainedHitPoints, DrainedHitPoints = 0 },
                "curse" => ch with { Effects = ch.Effects!.Where(e => !(e.Hold is { } h && SpellCards.All.TryGetValue(h.Action, out var k) && k.Curse)).ToArray() },
                _ => ch with { Conditions = ch.Conditions.Where(y => y != x).ToArray() }
            };
        PartyEngine.SetCharacter(c, id, ch);
        return cured.Select(StandardCombatEngine.CureName).ToArray();
    }
    private static int Heal(Campaign c, string id, int amount)
    {
        var ch = PartyEngine.CharacterFor(c, id); int actual = Math.Min(Math.Max(0, amount), ch.MaxHitPoints - ch.HitPoints);
        PartyEngine.SetCharacter(c, id, ch with { HitPoints = ch.HitPoints + actual,
            Conditions = actual > 0 && ch.HitPoints == 0 ? ExplorationDying.Awake(ch.Conditions) : ch.Conditions });
        return actual;
    }

    // A check or save outside a fight: Guidance's die on checks with its skill, Bless's on saves. A "next roll" effect is spent.
    public static DiceCheck Lend(Campaign c, string id, DiceCheck check, RulesEngine rules)
    {
        if (check.Mode == "automatic-failure") return check;
        var ch = PartyEngine.CharacterFor(c, id); bool save = check.TestKind == "save";
        var lent = (ch.Effects ?? []).Where(e => e.Hold?.Mods is { } m && Lasts(c, ch, e) && (save ? m.SaveDie != 0 : m.Guide > 0 && m.GuideSkill == check.Skill)).ToArray();
        // Warding Bond: a flat bonus on saves.
        var bonded = save ? (ch.Effects ?? []).Where(e => e.Hold?.Mods is { SaveBonus: not 0 } m && (m.SaveBonusAbility == "" || m.SaveBonusAbility == check.Ability) && Lasts(c, ch, e)).ToArray() : [];
        if (lent.Length == 0 && bonded.Length == 0) return check;
        int[] dice = lent.Select(e => e.Hold!.Mods!).Select(m => save ? m.SaveDie : m.Guide).Select(die => Math.Sign(die) * rules.RollDice(1, Math.Abs(die))[0]).ToArray();
        int flat = bonded.Sum(e => e.Hold!.Mods!.SaveBonus);
        PartyEngine.SetCharacter(c, id, ch with { Effects = ch.Effects!.Where(e => !(lent.Contains(e) && e.Hold!.Mods!.Once)).ToArray() });
        int total = check.Total + dice.Sum() + flat;
        return check with { Total = total, Modifier = check.Modifier + flat, Success = check.HasDc ? total >= check.Dc : check.Success, BonusRolls = [.. check.BonusRolls ?? [], .. dice],
            BonusSource = string.Join("、", new[] { check.BonusSource ?? "" }.Concat(lent.Concat(bonded).Select(e => e.Name)).Where(x => x != "")) };
    }

    // ── what a character carries between fights ──
    // An effect lasts until its time runs out, its caster stops concentrating on it, its Temporary Hit Points are gone
    // (Armor of Agathys), its character dons armor (Mage Armor) or, for Shillelagh, its weapon leaves the hand.
    public static bool Lasts(Campaign c, Character ch, TimedEffect e)
    {
        if (e.ExpiresAtSeconds <= c.ElapsedSeconds) return false;
        if (e.Hold is not { } hold || !SpellCards.All.TryGetValue(hold.Action, out var card)) return true;
        if (card.Concentration && (PartyEngine.Characters(c, true).FirstOrDefault(p => p.Id == hold.SourceId).Character is not { } source ||
                                   ConcentrationEffects.Current(c, source)?.SpellId != card.Id)) return false;
        if (hold.Mods?.NeedsTempHp == true && ch.TemporaryHitPoints == 0 || hold.Mods?.ArmorBase > 0 && CharacterEngine.Armored(ch)) return false;
        return card.Weapon is not { } weapon || PlayCatalog.ActiveWeapon(ch) is { } held && (weapon.Ids.Length == 0 || weapon.Ids.Contains(held.Id));
    }
    // A fight's start: the holds its party members bring, timed in rounds from now (a concentration spell's ends with it instead).
    public static StandardHold[] Bring(Campaign c, Character ch) => (ch.Effects ?? []).Where(e => e.Hold is not null && Lasts(c, ch, e))
        .Select(e => e.Hold! with { RoundsLeft = SpellCards.Get(e.Hold!.Action).Concentration ? 0 : (int)Math.Max(1, (e.ExpiresAtSeconds - c.ElapsedSeconds + 5) / 6) })
        .ToArray();
    // A fight's end: a buff from the party that still runs goes back on the character, timed in seconds again; the rest of the
    // character's spell effects ended in the fight.
    public static void Keep(Campaign c, string id, StandardHold[] holds)
    {
        var ch = PartyEngine.CharacterFor(c, id); var party = PartyEngine.Characters(c, true).ToDictionary(p => p.Id, p => p.Character);
        var kept = new List<TimedEffect>();
        foreach (var hold in holds)
        {
            if (!SpellCards.All.TryGetValue(hold.Action, out var card) || !party.TryGetValue(hold.SourceId, out var source) || hold.Conditions.Length > 0 ||
                hold.Mods is null || hold.TurnDamage is { Length: > 0 } || hold.Ends != "spell") continue;
            long until = card.Concentration ? ConcentrationEffects.Current(c, source) is { } held && held.SpellId == card.Id ? held.ExpiresAtSeconds : 0 :
                hold.RoundsLeft > 0 ? c.ElapsedSeconds + 6L * hold.RoundsLeft : 0;
            if (until > c.ElapsedSeconds) kept.Add(new(card.Id, card.Label, until, hold with { Since = 0, RoundsLeft = 0, Spent = 0 }));
        }
        PartyEngine.SetCharacter(c, id, ch with { Effects = [.. (ch.Effects ?? []).Where(e => e.Hold is null), .. kept] });
    }

    private static int SlotLevel(string resource)
    {
        if (MagicItems.ChargeLevel(resource) is > 0 and var charged) return charged;
        for (int n = 1; n <= 9; n++)
            if (resource == AdvancementProjection.SlotName(n) || resource == AdvancementProjection.SlotName(n, true)) return n;
        return 0;
    }
    private static string[][] Groups(string[] ids, int size)
    {
        if (ids.Length <= size) return ids.Length == 0 ? [] : [ids];
        IEnumerable<string[]> Pick(int start, int left) => left == 0 ? [[]] :
            Enumerable.Range(start, ids.Length - start - left + 1).SelectMany(i => Pick(i + 1, left - 1).Select(rest => (string[])[ids[i], .. rest]));
        return Pick(0, size).ToArray();
    }
}
