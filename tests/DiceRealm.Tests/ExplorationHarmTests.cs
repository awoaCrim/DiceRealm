using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;
using static DiceRealm.Tests.HarnessExecutionProtocolTests;

namespace DiceRealm.Tests;

// v60: a failed roll outside a fight harms its character as the DM wrote it down before the roll.
internal static class ExplorationHarmTests
{
    private const string Trap = "门框上的毒针机关会在推门时弹出，DC12敏捷豁免，命中者受2d4穿刺伤害并中毒。";
    private static AdventureDocument Document => TestContent.Document with
    {
        Scenes = TestContent.Document.Scenes.Select(s => s.Id == "harbor" ? s with { Summary = Trap } : s).ToArray()
    };
    private static object Save(object onFailure, string ability = "dexterity", string type = "save", string skill = "", bool wholeParty = false, string[]? teammates = null) =>
        new { ability, skill, mode = "normal", sourceId = "harbor", quote = Trap, dc = 12, checkType = type, reason = "", onFailure, wholeParty, teammates };

    private sealed record Room(Host H, CreatedCampaign Owner, string Id, string Token, GameService Game, CampaignStore Store, SequenceDice Dice) : IAsyncDisposable
    {
        public async Task<HarnessToolOutcome> Call(object args, string tool = "check_request", string? intent = null)
        {
            var auth = await Game.AuthorizeHarness(Id, Token, default);
            return await Game.HarnessTool(Id, Token, auth.ActorId, intent ?? Guid.NewGuid().ToString(), "我推开门", auth.Version,
                Guid.NewGuid().ToString(), "exploration-harm", new(tool, HarnessTests.Told(tool, args), "harm"), [], default,
                auth.Profile, contextAlreadyRead: true);
        }
        public async Task<ActionResponse> Roll(HarnessToolOutcome waiting) => await Roll(waiting.Wait!.Id, waiting.Version);
        public async Task<ActionResponse> Roll(string roll, int version) =>
            await Post<ActionResponse>(H, Id, "rolls/respond", new RollResponseRequest(Guid.NewGuid().ToString(), version, roll, "roll"));
        public Task Change(Func<Campaign, Task> change) => Store.Access(Id, Token, true, async c => { await change(c); return true; }, default);
        public async Task<Character> Character() => (await H.Get(Id))!.Character.Required();
        public ValueTask DisposeAsync() => H.DisposeAsync();
    }
    private static Task<Room> Open(params int[] rolls) => OpenWith(new Model((_, _) => throw new Exception("No model")), rolls);
    private static async Task<Room> OpenWith(Model dm, params int[] rolls)
    {
        var dice = new SequenceDice(rolls);
        var h = await Host.Start(dice: dice, configure: Configure(dm));
        var owner = await Create(h, Document);
        return new(h, owner, owner.Snapshot.Id, owner.AccessToken, h.App.Services.GetRequiredService<GameService>(), h.App.Services.GetRequiredService<CampaignStore>(), dice);
    }

    public static async Task TrapDamagesAndPoisonsUntilItWearsOff()
    {
        // d20 3 fails; the needle's 2d4 rolls 3 and 2.
        await using var room = await Open(3, 3, 2);
        var before = await room.Character();
        var waiting = await room.Call(Save(new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" }, conditions = new[] { "Poisoned" }, minutes = 10 }));
        var pending = (await room.H.Get(room.Id))!.PendingRoll!;
        Check.True(pending.Description.Contains("失败：2d4 Piercing伤害") && pending.Description.Contains("Poisoned 10 分钟"), pending.Description);
        var result = await room.Roll(waiting);
        Check.True(!result.Resolution.Check!.Success && result.Resolution.Summary.Contains("= 5 Piercing伤害"), result.Resolution.Summary);
        Check.True(result.Resolution.Outcome!.Contains("= 5 Piercing伤害") && !result.Resolution.Outcome.Contains("后续叙事"), result.Resolution.Outcome); // what the table reads under the roll
        var hurt = result.Snapshot.Character.Required();
        Check.Equal(Math.Max(0, before.HitPoints - 5), hurt.HitPoints); Check.True(hurt.Conditions.Contains("Poisoned"));
        // Ten minutes on, the poison is gone; the wound stays.
        await room.Change(c => { CharacterEngine.Advance(c, 600); return Task.CompletedTask; });
        var later = await room.Character();
        Check.True(!later.Conditions.Contains("Poisoned") && later.HitPoints == hurt.HitPoints);
    }
    // The roll card offers what the character can spend; chosen with the roll, a Luck Point gives Advantage and Heroic
    // Inspiration rerolls the lower d20 of a failure.
    public static async Task AidsChosenWithTheRoll()
    {
        await using var room = await Open(3, 5, 18);
        await room.Change(c =>
        {
            c.Character = c.Character! with { Resources = [.. c.Character.Resources.Where(r => r.Name is not ("Luck Points" or "Heroic Inspiration")),
                new("Luck Points", 1, 1), new("Heroic Inspiration", 1, 1)] };
            return Task.CompletedTask;
        });
        var before = await room.Character();
        var waiting = await room.Call(Save(new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" } }));
        var pending = (await room.H.Get(room.Id))!.PendingRoll!;
        Check.Equal("luck,heroic", string.Join(",", pending.Aids!.Select(a => a.Id)));
        var result = await Post<ActionResponse>(room.H, room.Id, "rolls/respond",
            new RollResponseRequest(Guid.NewGuid().ToString(), waiting.Version, waiting.Wait!.Id, "roll", [RollAids.Luck, RollAids.Heroic]));
        var check = result.Resolution.Check!;
        Check.True(check.Mode == "advantage" && check.Success && check.Selected == 18, check.ToString());
        Check.Equal("3,5", string.Join(",", check.Rerolled!)); Check.Equal("18,5", string.Join(",", check.Rolls));
        var after = result.Snapshot.Character.Required();
        Check.Equal(before.HitPoints, after.HitPoints);
        Check.Equal(0, after.Resources.Single(r => r.Name == "Luck Points").Current);
        Check.Equal(0, after.Resources.Single(r => r.Name == "Heroic Inspiration").Current);
    }
    public static async Task OnlyStatedOrTabledDamage()
    {
        await using var room = await Open();
        // Dice the quote does not state, and a condition with no time, are refused before anything is saved.
        foreach (var bad in new object[]
        {
            new { damage = new { source = "quoted", type = "Piercing", dice = "4d10" } },
            new { conditions = new[] { "Poisoned" } },
            new { damage = new { source = "falling", type = "Bludgeoning", feet = 15 } },
        })
        {
            int version = (await room.H.Get(room.Id))!.Version;
            try { await room.Call(Save(bad)); throw new Exception("Invalid harm accepted"); }
            catch (GameException e) { Check.Equal("invalid_check_harm", e.Code); }
            Check.Equal(version, (await room.H.Get(room.Id))!.Version);
        }
        // A type that is none is answered with every one there is; the table's own word for one is that one.
        try { await room.Call(Save(new { damage = new { source = "setback", type = "尖刺" } })); throw new Exception("Unknown damage accepted"); }
        catch (GameException e) { Check.True(e.Message.Contains("「尖刺」") && DiceRealm.Server.Domain.Rules.DamageTypes.All(e.Message.Contains) && e.Message.Contains("Slashing（挥砍）"), e.Message); }
        // A setback hazard at level 1 is 1d10 (XDMG damage by severity).
        var waiting = await room.Call(Save(new { damage = new { source = "setback", type = "火焰" }, halfOnSuccess = true }));
        Check.True((await room.H.Get(room.Id))!.PendingRoll!.Description.Contains("1d10 Fire伤害（成功减半）"));
    }
    public static async Task FallDropsAndMassiveDamageKills()
    {
        // A failed climb: 30 feet is 3d6 and the climber lands Prone.
        await using var room = await Open(2, 6, 6, 6);
        await room.Change(c => { c.ActingCharacter = c.ActingCharacter with { HitPoints = 20, MaxHitPoints = 20 }; return Task.CompletedTask; });
        var waiting = await room.Call(Save(new { damage = new { source = "falling", type = "Bludgeoning", feet = 30 } }, "strength", "ability", "Athletics"));
        var fell = (await room.Roll(waiting)).Snapshot.Character.Required();
        Check.True(fell.HitPoints == 2 && fell.Conditions.Contains("Prone") && !fell.Conditions.Contains("Unconscious"));
        // At 2 HP of 20, 24 damage leaves 22 past 0, at least the maximum: death outright.
        await using var deadly = await Open(1, 6, 6, 6, 6);
        await deadly.Change(c => { c.ActingCharacter = c.ActingCharacter with { HitPoints = 2, MaxHitPoints = 20 }; return Task.CompletedTask; });
        waiting = await deadly.Call(Save(new { damage = new { source = "falling", type = "Bludgeoning", feet = 40 } }, "strength", "ability", "Athletics"));
        var result = await deadly.Roll(waiting);
        Check.True(result.Snapshot.Character.Required().Conditions.Contains("Dead"), result.Resolution.Summary);
    }
    public static async Task FallToZeroAsksForDeathSaves()
    {
        // 2 HP of 20, a 10-foot fall rolls 5: down at 0, dying. Once the DM has told the fall, the death save is asked for.
        await using var room = await Open(1, 5, 12, 11);
        await room.Change(c => { c.ActingCharacter = c.ActingCharacter with { HitPoints = 2, MaxHitPoints = 20 }; return Task.CompletedTask; });
        string intent = Guid.NewGuid().ToString();
        var waiting = await room.Call(Save(new { damage = new { source = "falling", type = "Bludgeoning", feet = 10 } }, "strength", "ability", "Athletics"), intent: intent);
        var down = await room.Roll(waiting);
        Check.True(down.Snapshot.Character.Required() is { HitPoints: 0, Dying: { Stable: false } } fallen && fallen.Conditions.Contains("Unconscious"), down.Resolution.Summary);
        Check.True(down.Snapshot.PendingRoll is null);
        // Unconscious, Arden cannot start a free action; the death save still comes through its own roll.
        var refused = await room.H.Http.PostAsJsonAsync($"/api/v1/campaigns/{room.Id}/harness/runs",
            new HarnessInputRequest(Guid.NewGuid().ToString(), down.Snapshot.Version, "我爬起来。"));
        Check.True((int)refused.StatusCode == 409 && (await refused.Content.ReadAsStringAsync()).Contains("character_unconscious"));
        await room.Call(new NarrativeHarnessArgs("你脚下一滑，重重摔在石阶下，失去了知觉。", []), "world_record", intent);
        var asked = (await room.H.Get(room.Id))!;
        Check.True(asked.PendingRoll is { Preview: { Skill: "Death Saving Throw", Dc: 10 } }, asked.PendingRoll?.Label ?? "no roll");
        // Each save asks for the next until the character is stable.
        var first = await room.Roll(asked.PendingRoll!.Id, asked.Version);
        Check.Equal(new DeathSaves(1, 0, false), first.Snapshot.Character.Required().Dying);
        var next = first.Snapshot.PendingRoll!;
        var second = await room.Roll(next.Id, first.Snapshot.Version);
        Check.Equal(new DeathSaves(2, 0, false), second.Snapshot.Character.Required().Dying);
        Check.True(second.Snapshot.PendingRoll is not null);
    }
    public static async Task TrapCatchesTheWholeParty()
    {
        // Arden's save fails (3) and the needle's 2d4 rolls 2, 2; later Lyra saves (15) and takes half of 4, 4.
        await using var room = await Open(3, 2, 2, 15, 4, 4);
        var guest = await HarnessBoundaryTests.Guest(room.H, room.Owner);
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
        var lyraBefore = guest.Snapshot.Character.Required();
        var waiting = await room.Call(Save(new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" }, halfOnSuccess = true }, wholeParty: true));
        string told = System.Text.Json.JsonDocument.Parse(waiting.Reply.Content).RootElement.GetProperty("resolution").GetProperty("summary").GetString()!;
        Check.True(told.Contains("队友Lyra各自投掷"), told);
        var mine = await room.Roll(waiting);
        Check.True(mine.Resolution.Summary.Contains("= 4 Piercing伤害"), mine.Resolution.Summary);
        // Lyra's roll waits on her seat and stays valid after the campaign moved on.
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
        var seen = (await room.H.Get(room.Id))!;
        Check.True(seen.PendingRoll is { Available: true, Preview.Dc: 12 } && seen.PendingRoll.Version == seen.Version, seen.PendingRoll?.Reason ?? "no roll");
        var hers = await room.Roll(seen.PendingRoll!.Id, seen.Version);
        Check.True(hers.Resolution.Summary.StartsWith("Lyra：") && hers.Resolution.Summary.Contains("减半 = 4 Piercing伤害"), hers.Resolution.Summary);
        Check.Equal(lyraBefore.HitPoints - 4, hers.Snapshot.Character.Required().HitPoints);
        Check.True(hers.Snapshot.PendingRoll is null);
    }
    public static async Task TrapCatchesNamedTeammates()
    {
        // Lyra, named, rolls her own save first (18); Arden then fails (3) and takes 2, 2. Bram stayed back and rolls nothing.
        var dm = new Model((_, _) => Tool("world_record", new NarrativeHarnessArgs("四周只有潮声。", [])));
        await using var room = await OpenWith(dm, 18, 3, 2, 2);
        var lyra = await HarnessBoundaryTests.Guest(room.H, room.Owner);
        var bram = await room.H.Guest(room.Token, room.Id, FullCreationTests.Named("Bram"));
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
        string lyraId = lyra.Snapshot.Party!.SelfActorId, bramId = bram.Snapshot.Party!.SelfActorId;
        // The DM's frame lists both teammates.
        // A run's frame lists both teammates, and its check_request accepts exactly their actorIds.
        var run = await Post<HarnessRunView>(room.H, room.Id, "harness/runs", new HarnessInputRequest(Id(), (await room.H.Get(room.Id))!.Version, "我看看四周。"));
        await Settled(room.H, room.Id, run.Id);
        var party = Frame(dm.Requests[0]).GetProperty("party").EnumerateArray().ToArray();
        Check.True(party.Select(p => p.GetProperty("actorId").GetString()).Order().SequenceEqual(new[] { lyraId, bramId }.Order()) &&
            party.Any(p => p.GetProperty("name").GetString() == "Bram") && party.All(p => p.GetProperty("darkvision").ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False), "who sees in the dark is written down");
        var offered = dm.Requests[0].Tools.Single(t => t.Name == "check_request").InputSchema.GetProperty("properties").GetProperty("teammates")
            .GetProperty("items").GetProperty("enum").EnumerateArray().Select(x => x.GetString()).ToArray();
        Check.True(offered.Order().SequenceEqual(new[] { lyraId, bramId }.Order()), string.Join(",", offered));
        var harm = new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" } };
        foreach (var bad in new[] { new[] { "someone" }, new[] { room.Owner.Snapshot.Party!.SelfActorId } })
            try { await room.Call(Save(harm, teammates: bad)); throw new Exception("Unknown teammate accepted"); }
            catch (GameException e) { Check.True(e.Code == "invalid_ruling_check" && e.Message.Contains("Bram") && e.Message.Contains(lyraId), e.Message); }
        try { await room.Call(Save(harm, wholeParty: true, teammates: [lyraId])); throw new Exception("Both accepted"); }
        catch (GameException e) { Check.Equal("invalid_ruling_check", e.Code); }
        var waiting = await room.Call(Save(harm, teammates: [lyraId]));
        string told = System.Text.Json.JsonDocument.Parse(waiting.Reply.Content).RootElement.GetProperty("resolution").GetProperty("summary").GetString()!;
        Check.True(told.Contains("队友Lyra各自投掷") && !told.Contains("Bram"), told);
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", bram.AccessToken);
        Check.True((await room.H.Get(room.Id))!.PendingRoll is null);
        // Lyra rolls first; Arden's own roll stays current and is still rolled.
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", lyra.AccessToken);
        var share = (await room.H.Get(room.Id))!.PendingRoll!;
        Check.True(share.Standing);
        // The table sees who of the check made together has rolled, until the last of them has.
        async Task<string> Rolls() => string.Join(" ", ((await room.H.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{room.Id}/adventure"))!.Seats ?? []).Where(s => s.State == "roll")
            .OrderBy(s => s.Done).Select(s => (s.ActorId == lyraId ? "Lyra" : "Arden") + (s.Save ? " save" : "") + (s.Done ? " done" : "")));
        Check.Equal("Arden save", (await Rolls()).Replace("Lyra save", "").Trim());
        await room.Roll(share.Id, share.Version);
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
        Check.Equal("Arden save Lyra save done", await Rolls());
        var own = (await room.H.Get(room.Id))!;
        Check.True(own.PendingRoll is { Available: true } r && r.Version == own.Version, own.PendingRoll?.Reason ?? "no roll");
        await room.Roll(own.PendingRoll!.Id, own.Version);
        Check.Equal("", await Rolls());
        var arden = await room.Character();
        Check.Equal(arden.MaxHitPoints - 4, arden.HitPoints);
    }
    // The share of a teammate who has left the table is rolled for them; one at the table keeps their own dice.
    public static async Task AnEmptySeatRollsAtOnce()
    {
        var clock = new WorkbenchCombatTests.Clock(); var before = SeatPresence.Clock; SeatPresence.Clock = clock;
        try
        {
            await using var room = await Open(18);
            var lyra = await HarnessBoundaryTests.Guest(room.H, room.Owner);
            var bram = await room.H.Guest(room.Token, room.Id, FullCreationTests.Named("Bram"));
            clock.Now += SeatPresence.Window + TimeSpan.FromSeconds(1);
            SeatPresence.Saw(room.Id, bram.Snapshot.Party!.SelfActorId);
            room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
            var waiting = await room.Call(Save(new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" } }, wholeParty: true));
            await room.Change(c =>
            {
                Check.Equal(waiting.Version, c.Version);
                var rolls = c.PendingRolls.ToDictionary(r => r.ActorId);
                Check.Equal("resolved", rolls[lyra.Snapshot.Party!.SelfActorId].Status); Check.Equal(18, rolls[lyra.Snapshot.Party.SelfActorId].Result!.Check!.Selected);
                Check.Equal("pending", rolls[bram.Snapshot.Party.SelfActorId].Status);
                Check.True(rolls[room.Owner.Snapshot.Party!.SelfActorId] is { Status: "pending" } own && own.Version == c.Version);
                return Task.CompletedTask;
            });
        }
        finally { SeatPresence.Clock = before; }
    }
    // A teammate acting while this seat waits on the DM's question or its own roll voids neither.
    public static async Task TeammateActsWhileWaiting()
    {
        var dm = new Model((n, _) => n switch
        {
            1 => Tool("ask_player", new { question = "你从哪一侧靠近门？" }),
            3 => Tool("check_request", new { ability = "wisdom", skill = "Perception", mode = "normal", sourceId = "harbor", quote = Trap, dc = 12, checkType = "ability", reason = "" }),
            _ => Tool("world_record", new NarrativeHarnessArgs("雨还在下。", []))
        });
        await using var room = await OpenWith(dm, 15);
        var lyra = await HarnessBoundaryTests.Guest(room.H, room.Owner);
        async Task<HarnessRunView> Act(string token, string text)
        {
            room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
            var run = await Post<HarnessRunView>(room.H, room.Id, "harness/runs", new HarnessInputRequest(Id(), (await room.H.Get(room.Id))!.Version, text));
            return await Settled(room.H, room.Id, run.Id);
        }
        async Task<HarnessRunView> Resume(HarnessRunView run, string text = "")
        {
            room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
            await Post<HarnessRunView>(room.H, room.Id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), (await room.H.Get(room.Id))!.Version, text));
            return await Settled(room.H, room.Id, run.Id);
        }
        var arden = await Act(room.Token, "我走向那扇门。");
        Check.Equal("player", arden.Wait?.Kind);
        Check.Equal("completed", (await Act(lyra.AccessToken, "我看看码头。")).Status);
        arden = await Resume(arden, "从左边。");
        Check.Equal("roll", arden.Wait?.Kind);
        Check.Equal("completed", (await Act(lyra.AccessToken, "我听听风声。")).Status);
        room.H.Http.DefaultRequestHeaders.Authorization = new("Bearer", room.Token);
        var s = (await room.H.Get(room.Id))!;
        Check.True(s.PendingRoll is { Available: true } roll && roll.Version == s.Version, s.PendingRoll?.Reason ?? "no roll");
        await room.Roll(s.PendingRoll!.Id, s.Version);
        var done = await Resume(arden); Check.True(done.Status == "completed", done.Status + " " + done.Error);
        Check.Equal(5, dm.Calls);
    }
    public static async Task DamageTestsConcentration()
    {
        // The save fails (2), the 2d4 deals 8, the concentration save (d20 1) fails.
        await using var room = await Open(2, 4, 4, 1);
        await room.Change(c =>
        {
            c.ActingCharacter = c.ActingCharacter with { HitPoints = 30, MaxHitPoints = 30, Concentration = new("bless", "class:cleric", c.ElapsedSeconds + 60) };
            return Task.CompletedTask;
        });
        var result = await room.Roll(await room.Call(Save(new { damage = new { source = "quoted", type = "Piercing", dice = "2d4" } })));
        Check.True(result.Resolution.Summary.Contains("专注豁免") && result.Snapshot.Character.Required().Concentration is null, result.Resolution.Summary);
    }
}
