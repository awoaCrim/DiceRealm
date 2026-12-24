using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What the story does to a member outside a fight: bound hands are a condition, and a bound party goes nowhere on its own.
internal static class PartyConditionTests
{
    public static Task BoundMembersStay()
    {
        var c = TestContent.Campaign("causeway"); c.Character = PlayResources.Ensure(c.Character.Required());
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        string host = PartyEngine.HostId; bool Goes() => Adventure.Choices(c).Any(a => a.Kind == "travel");
        Check.True(Goes() && !PartyConditions.Captive(c));
        var tied = PartyConditions.Set(c, new([host], "Restrained", true, "双手被反绑"));
        Check.Equal(c.Character.Name + "陷入束缚：双手被反绑。", tied.Summary);
        // One bound member holds everyone there; the party is no captive while another is free.
        Check.True(!Goes() && PartyEngine.TravelBlock(c).Contains("被束缚着") && !PartyConditions.Captive(c));
        PartyConditions.Set(c, new([host, "guest"], "Restrained", true, "双手被反绑"));
        Check.True(PartyConditions.Captive(c)); Check.Equal(1, c.Character.Required().Conditions.Count(x => x == "Restrained"));
        // Coming round does not untie anyone.
        c.Character = c.Character.Required() with { HitPoints = 0, Conditions = ["Restrained", "Unconscious", "Prone"], Dying = new(0, 0, true, c.ElapsedSeconds + 3600) };
        Check.True(PartyConditions.Captive(c)); CharacterEngine.Advance(c, 3600);
        Check.Equal("Restrained", string.Join(",", c.Character!.Conditions)); Check.Equal(1, c.Character.HitPoints);
        // A trap's timed condition ends with it when the host says they got loose.
        c.Character = c.Character with { Effects = [new(ExplorationHarm.TimedCondition + "Restrained", "Restrained", c.ElapsedSeconds + 600)] };
        PartyConditions.Set(c, new([host, "guest"], "Restrained", false, "割断了绳子"));
        Check.True(Goes() && c.Character!.Effects!.Length == 0 && c.Character.Conditions.Length == 0);
        foreach (var bad in new PartyConditionRequest[] { new([host], "Restrained", false, "松绑"), new([host], "Unconscious", true, "打昏"), new(["nobody"], "Blinded", true, "蒙眼"),
            new([], "Blinded", true, "蒙眼"), new([host], "Blinded", true, " ") }) Check.Throws<GameException>(() => PartyConditions.Set(c, bad));
        return Task.CompletedTask;
    }
}
