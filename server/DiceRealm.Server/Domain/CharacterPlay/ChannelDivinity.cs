namespace DiceRealm.Server.Domain;

// Channel Divinity (XPHB): the Cleric's Divine Spark and Turn Undead from level 2, the Life Domain's Preserve Life
// and the Paladin's Divine Sense from level 3.
// A save one of them calls for uses that class's spell save DC.
public static class ChannelDivinity
{
    public const string Cleric = "Channel Divinity [cleric]", Paladin = "Channel Divinity [paladin]";
    public const string Spark = "divine-spark", Turn = "turn-undead", Sense = "divine-sense", Preserve = "preserve-life";
    public static readonly string[] Sensed = ["celestial", "fiend", "undead"];

    public static bool CanSpark(Character ch) => NaturalActions.ClassLevel(ch, "cleric") >= 2 && CharacterEngine.Value(ch, Cleric) > 0;
    public static bool CanPreserve(Character ch) => ch.Advancement?.Classes.Any(s => s.SubclassId == "cleric:life" && s.Level >= 3) == true && CharacterEngine.Value(ch, Cleric) > 0;
    // Preserve Life: 5 Hit Points per Cleric level for Bloodied creatures, none above half its maximum. The one chosen comes
    // first; what is left goes to the others, the worst hurt first, so none of it is lost.
    public static int PreservePool(Character ch) => 5 * NaturalActions.ClassLevel(ch, "cleric");
    public static bool Preservable(int hitPoints, int maximum) => hitPoints < maximum / 2;
    public static (string Id, int Amount)[] Preserved(int pool, string first, IEnumerable<(string Id, int HitPoints, int Maximum)> hurt)
    {
        var shares = new List<(string, int)>();
        foreach (var (id, hp, max) in hurt.Where(u => Preservable(u.HitPoints, u.Maximum)).OrderBy(u => u.Id == first ? 0 : 1).ThenBy(u => (double)u.HitPoints / u.Maximum))
            if (Math.Min(pool, max / 2 - hp) is > 0 and var share) { shares.Add((id, share)); pool -= share; }
        return [.. shares];
    }
    public static bool CanSense(Character ch) => NaturalActions.ClassLevel(ch, "paladin") >= 3 && CharacterEngine.Value(ch, Paladin) > 0;
    // Divine Spark: 1d8 + Wisdom, one more d8 at Cleric levels 7, 13 and 18.
    public static int SparkDice(Character ch) => NaturalActions.ClassLevel(ch, "cleric") switch { >= 18 => 4, >= 13 => 3, >= 7 => 2, _ => 1 };
    public static int SaveDc(Character ch, string classId) =>
        CharacterPlayEngine.SpellSources(ch).First(s => s.Source == "class:" + classId).SaveDc;
    public static bool Sensing(Campaign c, Character ch) => (ch.Effects ?? []).Any(e => e.Id == Sense && e.ExpiresAtSeconds > c.ElapsedSeconds);

    private static RuleEffect Effect(string ability, int dc, bool half, string[] conditions, int minutes, bool wake) =>
        new(null, [], 0, new(ability, dc), [], half, conditions, 0, 0, false, "", minutes, wake, [], "", 0, false, false, null, true);
    // Divine Spark's harm: a Constitution save, half the damage on a success.
    public static RuleEffect SparkEffect(int dc) => Effect("constitution", dc, true, [], 0, false);
    // Turn Undead: Frightened and Incapacitated for a minute; any damage ends it.
    public static RuleEffect TurnEffect(int dc) => Effect("wisdom", dc, false, ["Frightened", "Incapacitated"], 1, true);
}
