using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// What a player's words in a fight settle by themselves, whatever the host made of them.
public static partial class CombatWords
{
    // Told in so many words to end the turn, and the turn is still theirs: the words are not carried out yet.
    public static bool TurnToEnd(Campaign c, string actor, string words, Resolution? done = null) =>
        done?.CombatLog?.Any(e => e.Kind == "combat.end_turn" && e.ActorId == actor) != true && c.Combat is { Status: "active" } b && b.ActiveActorId == actor && EndsTurn().IsMatch(words);

    [GeneratedRegex("(?<![别不][^，。；！？,.;!?]{0,4})(?:结束(?:我的|自己的|这个|这|本|当前)?回合|回合结束)")]
    private static partial Regex EndsTurn();
}
