using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class JourneyTests
{
    // Beacon → causeway → harbor in one action: the engine walks both legs, spends both legs' time and
    // stops by itself at the causeway while its patrol encounter is ready.
    public static Task WalksKnownRoutesAndStopsAtReadyEncounters()
    {
        Campaign Fresh()
        {
            var c = TestContent.Campaign("beacon");
            c.VisitedScenes.AddRange(["harbor", "causeway"]);
            return c;
        }
        var c = Fresh();
        var choices = Adventure.Choices(c).Where(a => a.Kind == "travel").Select(a => a.Target).ToArray();
        Check.True(choices.SequenceEqual(["causeway", "harbor"]));
        Check.True(ActionInformation.Build(c, Adventure.Choices(c)).Single(a => a.Kind == "travel" && a.Target == "harbor")
            .Details!.Note.Contains("经" + Adventure.ForScene(c, "causeway").Title));

        // A move or rest still waiting for teammates lapses once the party sets off; other waits stay.
        PendingIntent Waiting(string id, bool party) => new() { Id = id, ActorId = "player", Text = id, Consent = party ? [new("p2", "")] : null };
        c.PendingIntents.AddRange([Waiting("trip", true), Waiting("own", false)]);
        // So does a teammate's unrolled share of a hazard in the place left behind; one's own action's roll stays.
        PendingRoll Check1(string id, string intent) => new() { Id = id, ActorId = "p2", Label = id, Description = id, IntentId = intent,
            SceneCheck = new("beacon", "dexterity", "Acrobatics", 10, "normal", "beacon", "崖边") };
        c.PendingRolls.AddRange([Check1("share", ""), Check1("own-roll", "own")]);
        var stopped = Journeys.Walk(c, "harbor");
        Check.Equal("cancelled", c.PendingRolls.Single(r => r.Id == "share").Status);
        Check.Equal("pending", c.PendingRolls.Single(r => r.Id == "own-roll").Status);
        Check.Equal("cancelled", c.PendingIntents.Single(i => i.Id == "trip").Status);
        Check.Equal("pending", c.PendingIntents.Single(i => i.Id == "own").Status);
        Check.Equal("causeway", c.SceneId);
        Check.True(stopped.Summary.Contains("停下") && stopped.Changes.SequenceEqual(["scene:causeway"]));
        // Stood before once and walked away from, it lets the next journey by.
        var guardian = ContentRuntime.AvailableEncounter(c)!.Id;
        Check.True(c.FacedEncounters.SequenceEqual([guardian]));
        var again = Fresh(); again.FacedEncounters.Add(guardian);
        Journeys.Walk(again, "harbor"); Check.Equal("harbor", again.SceneId);

        c = Fresh(); c.Facts.Add("guardian-attempted");
        long before = c.ElapsedSeconds; int legs = Journeys.Seconds(Journeys.Route(c, "harbor")!);
        var arrived = Journeys.Walk(c, "harbor");
        Check.Equal("harbor", c.SceneId);
        Check.Equal(before + legs, c.ElapsedSeconds);
        Check.True(arrived.Changes.SequenceEqual(["scene:causeway", "scene:harbor"]));
        // A return finds the place as it is, not its first-arrival scene.
        var harbor = Adventure.ForScene(c, "harbor");
        Check.Equal("途经" + Adventure.ForScene(c, "causeway").Title + "。" + harbor.Summary, arrived.Summary);

        // A stable unconscious member is carried along; one still dying keeps the party where it is.
        var down = Fresh(); var hurt = down.Character.Required();
        down.Character = hurt with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, true) };
        Check.True(PartyEngine.CanTravel(down) && !PartyEngine.Ready(down));
        down.Character = down.Character with { Dying = new(1, 1, false) };
        Check.True(!PartyEngine.CanTravel(down));

        // Never through a place the party has not been: from the harbor, only the next step is offered.
        c = TestContent.Campaign("harbor"); c.Facts.Add("safe-route");
        Check.True(Adventure.Choices(c).Where(a => a.Kind == "travel").Select(a => a.Target).SequenceEqual(["causeway"]));
        return Task.CompletedTask;
    }

    // Arrivals stand just inside the spot their route enters by, side by side; without a spot, at the centre.
    public static Task ArrivalsStandInsideTheirRoutesSpot()
    {
        var west = MapExits.Anchor(0);
        var pair = new[] { MapExits.Arrival(west, 0, 2), MapExits.Arrival(west, 1, 2) };
        Check.True(pair.All(p => p.X > west.X && Math.Abs(p.X - pair[0].X) < 1e-9) && Math.Abs(pair[0].Y - pair[1].Y - -0.05) < 1e-9);
        var south = MapExits.Anchor(3);
        Check.True(MapExits.Arrival(south, 0, 1).Y < south.Y);
        Check.Equal(new BoardPoint(0.5, 0.5), MapExits.Arrival(null, 0, 1));
        // A way the adventure puts in the north leaves at the top, a second one beside it; ways without a side take what is left.
        var spots = MapExits.Assign([null, "north", "west", "north", "northwest"]);
        Check.Equal(5, spots.Distinct().Count());
        Check.Equal("右边缘中部,上边缘中部,左边缘中部,上边缘偏左,左边缘偏上", string.Join(",", spots.Select(MapExits.Words)));
        return Task.CompletedTask;
    }

    // A party resting waits for a member lying stable to come round first (1d4 hours, the longest of them), then
    // rests with them: they wake, get up and take the rest's benefits like anyone. One still dying keeps it from resting.
    public static Task RestWaitsForTheStableToComeRound()
    {
        var c = TestContent.Campaign("beacon");
        var friend = CharacterEngine.Create("Bram", CharacterEngine.Fighter);
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, true) } });
        Check.True(PartyRest.View(c).Options.Single(o => o.Kind == "long").Available);
        long before = c.ElapsedSeconds;
        var rested = PartyRest.Rest(c, "long", new RulesEngine(new SequenceDice(3)));
        var bram = c.PartyMembers.Single(m => m.Id == "friend0").Character!;
        Check.Equal(before + 3 * 3600 + 8 * 3600, c.ElapsedSeconds);
        Check.Equal(bram.MaxHitPoints, bram.HitPoints); Check.True(bram.Dying is null && !bram.Conditions.Contains("Unconscious") && !bram.Conditions.Contains("Prone"));
        Check.True(rested.Summary.Contains("Bram约 3 小时后苏醒"));

        // A short rest is its hour: who sleeps longer lies on, and waiting with no hour named is waiting for them.
        var brief = TestContent.Campaign("beacon");
        brief.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, true, brief.ElapsedSeconds + 3 * 3600) } });
        Check.Equal(3.0, DiceRealm.Server.Application.HarnessPartyMember.Capture(brief).Single().WakesInHours); before = brief.ElapsedSeconds;
        var hour = PartyRest.Rest(brief, "short", new RulesEngine(new SequenceDice(3)));
        Check.Equal(before + 3600, brief.ElapsedSeconds); Check.True(hour.Summary.Contains("Bram还昏迷着，再过约 2 小时才会醒"));
        Check.True(brief.PartyMembers[0].Character!.Conditions.Contains("Prone")); Check.Equal("等Bram醒来", PartyRest.Label(brief, "wait"));
        var woken = PartyRest.Rest(brief, "wait", new RulesEngine(new SequenceDice(3)));
        Check.Equal(before + 3 * 3600, brief.ElapsedSeconds); Check.Equal(1, brief.PartyMembers[0].Character!.HitPoints); Check.True(woken.Summary.StartsWith("Bram醒了过来"));

        var dying = TestContent.Campaign("beacon");
        dying.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(1, 0, false) } });
        Check.True(!PartyRest.View(dying).Options.Single(o => o.Kind == "long").Available);
        Check.Throws<GameException>(() => PartyRest.Rest(dying, "long", new RulesEngine(new SequenceDice(3))));
        return Task.CompletedTask;
    }
}
