using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class CombatNarrationTests
{
    private static Campaign Narrated(string tactic = "engage", int hp = 100, int damageBonus = 1)
    {
        var c = StandardCombatTests.Campaign(tactic, hp, damageBonus: damageBonus);
        c.Character = c.Character.Required() with { MaxHitPoints = hp };
        c.CombatAgentSessions = [new()
        {
            Id = Guid.NewGuid().ToString(), SceneId = c.SceneId,
            EncounterId = c.Adventure!.Scenes.Single(s => s.Id == "causeway").Encounter!.Id,
            ParentActorId = c.ActingActorId, ParentRunId = Guid.NewGuid().ToString(), ParentIntentId = Guid.NewGuid().ToString(),
            ParentCredentialHash = new string('a', 64), Profile = new(HarnessTests.Preset, new string('b', 64), []),
            ToolContractVersion = HarnessTools.CurrentVersion, Handoff = new("守住位置", "对方进攻", []), StartedVersion = c.Version, Members = [c.ActingActorId]
        }];
        return c;
    }

    private static Campaign Reopen(Campaign c)
    {
        StandardCombatEngine.ValidateState(c);
        var reopened = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
        StandardCombatEngine.ValidateState(reopened);
        return reopened;
    }

    public static Task EnemyTurnsRunToThePlayerAndRestart()
    {
        var c = Narrated();
        c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with
        {
            Encounter = s.Encounter! with { Enemies = Enumerable.Range(0, 3).Select(i =>
                new ContentEnemy("foe" + i, "敌人" + i, 2 + i / 3, 1 + i % 3, 50, 12, 20, AttackBonus: 3, DamageBonus: 1, Tactic: "engage")).ToArray() }
        }).ToArray() };
        ContentValidator.Validate(c.Adventure);
        var dice = new SequenceDice(20, 1, 1, 1, 15, 2, 15, 2, 15, 2);
        var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", "");
        Check.Equal(4, dice.Count); Check.True(StandardCombatEngine.NarrationPending(c));
        Check.True(StandardCombatEngine.Choices(c).Any(a => a.Kind == "combat.end_turn"), "Play does not wait for the telling");
        StandardCombatEngine.AcknowledgeNarration(c);
        // Ending the turn runs every enemy turn up to the player's next decision; it is told together.
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(10, dice.Count); Check.Equal("player", c.Combat!.ActiveActorId);
        Check.Equal(91, c.Character.Required().HitPoints);
        Check.True(StandardCombatEngine.NarrationPending(c));
        Check.True(StandardCombatEngine.NarrationDue(c));
        c = Reopen(c);
        // A telling covers what it was shown; what the player does meanwhile stays to be told, and never goes back.
        int shown = StandardCombatEngine.NarratableThrough(c);
        Check.Equal("turn", c.Combat!.Log.Single(e => e.Sequence == shown).Kind);
        engine.Resolve(c, "combat.dash", "");
        StandardCombatEngine.AcknowledgeNarration(c, shown);
        Check.Equal(shown, c.StandardCombatFlow!.NarratedThrough!.Value); Check.True(StandardCombatEngine.NarrationPending(c));
        Check.True(!StandardCombatEngine.NarrationDue(c), "The turn being played is told once it has passed");
        StandardCombatEngine.AcknowledgeNarration(c, 1); Check.Equal(shown, c.StandardCombatFlow.NarratedThrough!.Value);
        StandardCombatEngine.AcknowledgeNarration(c);
        Check.True(StandardCombatEngine.Choices(c).Any(a => a.Kind == "combat.end_turn"));
        Reopen(c);
        return Task.CompletedTask;
    }

    public static Task IdleTurnsKeepAuditAndDeathWait()
    {
        var c = Narrated(hp: 1, damageBonus: 8); c.Character = c.Character.Required() with { MaxHitPoints = 12 };
        c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with
        { Encounter = s.Encounter! with { Enemies = Enumerable.Range(0, 3).Select(i =>
            new ContentEnemy("foe" + i, "敌人" + i, 2, 1 + i, 50, 12, 20, AttackBonus: 3, DamageBonus: 8, Tactic: "engage")).ToArray() } }).ToArray() };
        // Once the player is down the foes swing at them (advantage: two d20s each); natural 1s miss.
        var dice = new SequenceDice(20, 1, 1, 1, 15, 4, 1, 1, 1, 1, 10, 1, 1, 1, 1, 1, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); StandardCombatEngine.AcknowledgeNarration(c);
        engine.Resolve(c, "combat.end_turn", "");
        // A member falling stops nobody: the foes play on to the death save, and it is all told together.
        Check.Equal(0, c.Character.Required().HitPoints);
        Check.Equal("death", c.Combat!.Standard!.Wait!.Kind); Check.Equal(2, c.Combat.Round); Check.Equal(10, dice.Count);
        Check.True(StandardCombatEngine.NarrationDue(c)); Check.Equal(c.Combat.LogSequence, StandardCombatEngine.NarratableThrough(c));
        c = Reopen(c); StandardCombatEngine.AcknowledgeNarration(c);
        int through = c.Combat!.LogSequence; long elapsed = c.ElapsedSeconds;
        engine.Resolve(c, "combat.death_save", ""); Check.Equal(17, dice.Count);
        Check.Equal(1, StandardCombatTests.P(c).Standard!.DeathSuccesses);
        // The save and the enemy turns after it (each a missed finishing swing) run on to the next death wait.
        Check.Equal(3, c.Combat!.Round); Check.Equal(elapsed + 6, c.ElapsedSeconds);
        Check.Equal("death", c.Combat.Standard!.Wait!.Kind); Check.Equal("player", c.Combat.ActiveActorId);
        var after = c.Combat.Log.Where(e => e.Sequence > through).ToArray();
        Check.Equal("death_save", after[0].Kind); Check.Equal("death_wait", after[^1].Kind); Check.Equal(4, after.Count(e => e.Kind == "turn"));
        Check.True(after.Count(e => e.Attack is not null) == 3 && after.Where(e => e.Attack is not null).All(e => !e.Attack!.Hit));
        Check.Equal(1, c.Combat.Log.Count(e => e.Kind == "combat.end_turn"));
        Check.True(StandardCombatEngine.NarrationPending(c));
        Reopen(c);
        return Task.CompletedTask;
    }

    public static Task ShieldConcentrationAndPrivateAudience()
    {
        var c = StandardSpellTests.Fixture(); var dice = new SequenceDice(20, 1, 11); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); StandardCombatEngine.EnableNarration(c);
        engine.Resolve(c, "combat.move", "0,2");
        Check.Equal("reaction", c.Combat!.Standard!.Wait!.Kind); Check.Equal(3, dice.Count);
        Check.True(StandardCombatEngine.NarrationPending(c));
        c = Reopen(c); StandardCombatEngine.AcknowledgeNarration(c);
        var shield = StandardSpellTests.Spell(c, "Shield", "combat.react"); engine.Resolve(c, shield.Kind, shield.Target);
        Check.Equal(3, dice.Count); Check.Equal(0, StandardCombatTests.P(c).X); Reopen(c);

        c = StandardSpellTests.Fixture(); c.Character = StandardCombatTests.Inspired(c.Character!); dice = new(20, 1, 11, 2, 10); engine = new(dice);
        engine.Resolve(c, "combat.start", ""); StandardCombatEngine.EnableNarration(c);
        var spell = StandardSpellTests.Spell(c, "Expeditious Retreat"); engine.Resolve(c, spell.Kind, spell.Target);
        StandardCombatEngine.AcknowledgeNarration(c); engine.Resolve(c, "combat.move", "0,2");
        Check.Equal("concentration", c.Combat!.Standard!.Wait!.Kind); Check.Equal(4, dice.Count);
        c = Reopen(c); StandardCombatEngine.AcknowledgeNarration(c);
        engine.Resolve(c, "combat.concentration_save", "");
        Check.Equal(5, dice.Count); Check.Equal(0, StandardCombatTests.P(c).X); Reopen(c);

        c.Combat!.Log = [new(1, 1, "move", "player", "PUBLIC"),
            new(2, 1, "move", "player", "OWN_ONLY", Audience: ["player"]),
            new(3, 1, "move", "other", "OTHER_SECRET", Audience: ["other"])];
        c.Combat.LogSequence = 3; c.StandardCombatFlow!.NarratedThrough = 0;
        var projection = (HarnessCombatNarration)typeof(GameService).GetMethod("CombatNarration",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [c, false])!;
        Check.Equal(2, projection.Records.Length);
        Check.Equal("public", projection.Records[0].Audience); Check.Equal("actor", projection.Records[1].Audience);
        Check.True(!HarnessJson.Serialize(projection).Contains("OTHER_SECRET"));
        return Task.CompletedTask;
    }

    public static Task ReactionsDeathAndLegacy()
    {
        var c = Narrated("withdraw"); var dice = new SequenceDice(20, 1, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); StandardCombatEngine.AcknowledgeNarration(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal("opportunity", c.Combat!.Standard!.Wait!.Kind); Check.Equal(2, dice.Count);
        Check.True(!StandardCombatEngine.NarrationDue(c), "A turn held up by a reaction has not passed");
        c = Reopen(c); StandardCombatEngine.AcknowledgeNarration(c);
        Check.True(StandardCombatEngine.Choices(c).Any(a => a.Kind == "combat.react"));
        engine.Resolve(c, "combat.react", "attack");
        Check.Equal(3, dice.Count);
        Check.Equal("victory", c.Combat!.Status); Check.True(StandardCombatEngine.NarrationPending(c));
        Reopen(c); StandardCombatEngine.AcknowledgeNarration(c);

        var fallen = Narrated(hp: 1); fallen.Character = fallen.Character.Required() with { MaxHitPoints = 12 };
        var deathDice = new SequenceDice(20, 1, 15, 4, 20); var death = new CombatEngine(deathDice);
        death.Resolve(fallen, "combat.start", ""); StandardCombatEngine.AcknowledgeNarration(fallen);
        death.Resolve(fallen, "combat.end_turn", "");
        Check.Equal(0, fallen.Character.Required().HitPoints); Check.Equal(4, deathDice.Count);
        Check.True(StandardCombatEngine.PartyFallen(fallen) && !StandardCombatEngine.PartyFallen(c));
        // With the party down a foe may stop, before or after it is told.
        var spared = Reopen(fallen);
        Check.Equal("combat.truce", death.Truce(spared, "要活口").Kind); Check.True(spared.Character.Required().Dying is { Stable: true }); Reopen(spared);
        fallen = Reopen(fallen);
        Check.Equal("death", fallen.Combat!.Standard!.Wait!.Kind); Check.Equal(4, deathDice.Count);
        StandardCombatEngine.AcknowledgeNarration(fallen); death.Resolve(fallen, "combat.death_save", "");
        Check.Equal(1, fallen.Character.Required().HitPoints); Check.Equal(5, deathDice.Count); Reopen(fallen);

        var old = StandardCombatTests.Campaign(); var legacy = new CombatEngine(new SequenceDice(20, 1, 15, 4));
        legacy.Resolve(old, "combat.start", ""); legacy.Resolve(old, "combat.end_turn", "");
        Check.True(old.StandardCombatFlow!.NarratedThrough is null);
        Check.Equal("player", old.Combat!.ActiveActorId);
        Check.True(!JsonSerializer.Serialize(old, JsonFiles.Options).Contains("narratedThrough"));
        StandardCombatEngine.EnableNarration(old); Check.True(!StandardCombatEngine.NarrationPending(old));
        legacy.Resolve(old, "combat.end_turn", ""); Check.True(StandardCombatEngine.NarrationPending(old));
        return Task.CompletedTask;
    }
}
