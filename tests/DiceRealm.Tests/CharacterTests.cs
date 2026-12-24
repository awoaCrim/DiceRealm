using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class CharacterTests
{
    private static Campaign Wizard()
    {
        // Content-activated so the causeway patrol and scene routes are available to the engine.
        var campaign = TestContent.Campaign("harbor", "Wizard");
        campaign.Character = CharacterEngine.Create("Mira", CharacterEngine.Wizard);
        return campaign;
    }
    private static bool Choice(Campaign c, string kind, string target = "") => Adventure.Choices(c).Any(a => a.Kind == kind && a.Target == target);
    private sealed class MinimumDice : IDice { public int Count; public int Roll(int sides) { Count++; return 1; } }
    private sealed class ForbiddenText : IIntentInterpreter, INarrator
    {
        public int Calls;
        public Task<Intent?> Interpret(string text, ActionChoice[] allowed, CancellationToken ct, string campaignId = "", PromptBundle? prompts = null) { Calls++; throw new Exception("Unexpected interpreter"); }
        public Task<Narrative> Narrate(NarrativeContext context, CancellationToken ct, string campaignId = "", PromptBundle? prompts = null) { Calls++; throw new Exception("Unexpected narrator"); }
    }
    public static Task TemplateAndEquipment()
    {
        var c = Wizard(); var pc = c.Character.Required();
        Check.Equal(9, pc.MaxHitPoints); Check.Equal(11, pc.ArmorClass); Check.Equal(55, pc.Inventory.Single(i => i.Id == "gold-piece").Quantity);
        Check.True(pc.Abilities.Select(a => a.Score).SequenceEqual(new[] { 9, 13, 16, 15, 12, 10 }));
        Check.Equal(4, pc.Spellcasting!.AttackBonus); Check.Equal(12, pc.Spellcasting.SaveDc);
        Check.Equal(3, pc.Spellcasting.Spells.Count(s => s.Level == 0)); Check.Equal(6, pc.Spellcasting.Spells.Count(s => s.Level > 0));
        Check.Equal(4, pc.Spellcasting.Spells.Count(s => s.Level > 0 && s.Prepared));
        Check.Throws<GameException>(() => CharacterEngine.Create("Bad", "wizard999"));
        var chars = new CharacterEngine(new MinimumDice()); chars.Resolve(c, "equipment.equip", "dagger");
        Check.Equal("dagger", CharacterEngine.Weapon(c.Character.Required())!.Id);
        // Preparing another weapon preserves carried equipment; the active weapon above changes independently.
        Check.True(c.Character.Inventory.Single(i => i.Id == "quarterstaff").Equipped);
        Check.Throws<GameException>(() => chars.Resolve(c, "equipment.equip", "greatsword"));
        return Task.CompletedTask;
    }
    public static Task RecoveryAndClock()
    {
        var c = Wizard(); var dice = new SequenceDice(6); var chars = new CharacterEngine(dice);
        CharacterEngine.Change(c, "Spell Slots (1st)", -1);
        c.Character = c.Character.Required() with { HitPoints = 1 };
        chars.Resolve(c, "rest.short", "hit_die_arcane");
        Check.Equal(9, c.Character.HitPoints); Check.Equal(2, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        Check.Equal(0, CharacterEngine.Value(c.Character, "Arcane Recovery")); Check.Equal(0, CharacterEngine.Value(c.Character, "Hit Dice (d6)"));
        Check.Equal(60, c.ElapsedMinutes); Check.Equal(1, dice.Count);
        CharacterEngine.Change(c, "Spell Slots (1st)", -2);
        Check.True(!Choice(c, "rest.short", "arcane"));
        chars.Resolve(c, "rest.long", "");
        Check.Equal(11, c.Character.ArmorClass); Check.Equal(0, c.Character.Effects!.Length);
        Check.Equal(1, CharacterEngine.Value(c.Character, "Hit Dice (d6)")); Check.Equal(1, CharacterEngine.Value(c.Character, "Arcane Recovery"));
        Check.Equal(1, CharacterEngine.Value(c.Character, "Heroic Inspiration")); Check.Equal(2, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        Check.Equal(540, c.ElapsedMinutes); Check.Equal(90000L, c.Character.NextLongRestAtSeconds);
        Check.Throws<GameException>(() => chars.Resolve(c, "rest.long", ""));
        c.Character = c.Character with { HitPoints = 2 }; chars.Resolve(c, "rest.wait", "");
        Check.Equal(2, c.Character.HitPoints); Check.Equal(1500, c.ElapsedMinutes); Check.True(PartyRest.View(c).Options.Single(o => o.Kind == "long").Available);
        chars.Resolve(c, "rest.long", ""); Check.Equal(9, c.Character.HitPoints); Check.Equal(1980, c.ElapsedMinutes);
        var armored = Wizard(); armored.Character = armored.Character.Required() with { Inventory = [..armored.Character.Required().Inventory, new("chain-mail", "Chain Mail", 1, true)] };
        CharacterEngine.Sync(armored); Check.True(!CharacterEngine.CanCast(armored, "fire-bolt"));
        return Task.CompletedTask;
    }
    public static async Task HttpDurability()
    {
        var dice = new MinimumDice(); var text = new ForbiddenText();
        var host = await Host.Start(dice: dice, interpreter: text, narrator: text);
        var create = await host.Seed(Fixture.Campaign, new CreateCampaignRequest("Caster", "Mira", CharacterEngine.Fighter, TestContent.Document, TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Mira", CharacterEngine.Wizard)));
        Check.Equal(HttpStatusCode.Created, create.StatusCode); var created = (await create.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        host.Http.DefaultRequestHeaders.Authorization = new("Bearer", created.AccessToken); var s = created.Snapshot;
        var bad = await host.Seed(Fixture.Campaign, new CreateCampaignRequest("Bad", "Mira", "unknown", TestContent.Document, TestContent.Prompts, StartImmediately: true)); Check.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var forged = new StringContent(JsonSerializer.Serialize(new { requestId = Guid.NewGuid(), expectedVersion = 1, kind = "character.cast", target = "mage-armor:self", spellSlots = 99 }), Encoding.UTF8, "application/json");
        Check.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsync($"/api/v1/campaigns/{s.Id}/actions", forged)).StatusCode);
        string commands = $"/api/v1/campaigns/{s.Id}/character/commands";
        var armor = (await host.Http.GetFromJsonAsync<CharacterSheetView>($"/api/v1/campaigns/{s.Id}/character/sheet"))!.Effects!.Single(e => e.Label.StartsWith("Mage Armor / Mira", StringComparison.Ordinal));
        var request = new CharacterPlayRequest(Guid.NewGuid().ToString(), s.Version, "execute", armor.Key);
        var responses = await Task.WhenAll(host.Http.PostAsJsonAsync(commands, request), host.Http.PostAsJsonAsync(commands, request));
        Check.True(responses.All(r => r.StatusCode == HttpStatusCode.OK));
        var a = (await responses[0].Content.ReadFromJsonAsync<ActionResponse>())!; var b = (await responses[1].Content.ReadFromJsonAsync<ActionResponse>())!;
        Check.True(a.Replayed != b.Replayed); s = a.Snapshot;
        Check.Equal(2, s.Version); Check.Equal(14, s.Character.Required().ArmorClass); Check.Equal(1, CharacterEngine.Value(s.Character.Required(), "Spell Slots (1st)"));
        Check.Equal(0, text.Calls); Check.Equal(0, dice.Count);
        Check.Equal(HttpStatusCode.Conflict, (await host.Http.PostAsJsonAsync(commands, new CharacterPlayRequest(Guid.NewGuid().ToString(), s.Version, "execute", "spell/unknown"))).StatusCode);
        var path = host.Root; await host.DisposeAsync();
        await using var restarted = await Host.Start(path, dice, interpreter: text, narrator: text);
        restarted.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.AccessToken);
        var replay = (await (await restarted.Http.PostAsJsonAsync(commands, request)).Content.ReadFromJsonAsync<ActionResponse>())!;
        Check.True(replay.Replayed); Check.Equal(1, CharacterEngine.Value(replay.Snapshot.Character.Required(), "Spell Slots (1st)"));
        Check.Equal(s.Character.Effects!.Single().ExpiresAtSeconds, replay.Snapshot.Character.Effects!.Single().ExpiresAtSeconds);
        s = (await restarted.Rest(replay.Snapshot, "short")).Snapshot;
        s = (await restarted.Act(s, "rest.arcane", "arcane")).Snapshot;
        Check.Equal(2, CharacterEngine.Value(s.Character.Required(), "Spell Slots (1st)")); Check.Equal(60, s.ElapsedMinutes);
        Check.Equal(0, text.Calls); Check.Equal(0, dice.Count);
    }
}
