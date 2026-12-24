namespace DiceRealm.Server.Domain;

// Cantrip growth, and the invocations bound to one cantrip each: Agonizing Blast adds to its damage, Repelling Blast
// pushes on its hits.
public sealed partial class StandardCombatEngine
{
    private static bool Invocation(Character ch, string id, string spell) => ch.Advancement?.Classes.Any(s => s.OptionalFeatures.Contains(id + "/" + spell)) == true;
    private static int CantripScale(Character ch) => ch.Level >= 17 ? 4 : ch.Level >= 11 ? 3 : ch.Level >= 5 ? 2 : 1;
    private void Repel(Campaign c, CombatUnit caster, CombatUnit target, string spell)
    {
        if (!Body(target).Dead && Invocation(PartyEngine.CharacterFor(c, caster.Id), "repelling-blast", spell)) Push(c, caster, target, 2, "cantrip_effect", "Repelling Blast");
    }
}
