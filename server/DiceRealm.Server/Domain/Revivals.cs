namespace DiceRealm.Server.Domain;

// The place the adventure names for bringing the dead back (ContentRevival). It works as Raise Dead does: within ten days
// of the death, an hour's rite, 1 Hit Point and the ordeal's penalty. The dead pay from their own purse first, then the one
// who asks; what is missing is owed. While something is owed the next one must be paid for in full; the debt is settled in
// coin or by whatever the adventure lets the party do for it (an effect that removes the Owed fact).
public static class Revivals
{
    public const string Raise = "revival.raise", Repay = "revival.repay", Owed = "revival-owed";
    public static readonly string[] Kinds = [Raise, Repay];
    private static SpellCard Rite => SpellCards.All["raise-dead"];
    private sealed record Terms(string ActorId, string Name, long Price, long Own, long Mine)
    {
        public long Debt => Price - Own - Mine;
        public string Text => Debt == 0 ? Purse.Money(Price) : (Own + Mine > 0 ? "付 " + Purse.Money(Own + Mine) + "，" : "") + "欠 " + Purse.Money(Debt);
    }

    private static ContentRevival? Written(Campaign c) => ContentRuntime.Ready(c) ? c.Adventure!.Revival : null;
    public static long Debt(Campaign c) => c.Facts.Contains(Owed) ? c.RevivalDebt : 0;
    private static long Price(ContentRevival at, Character ch) => 100L * at.Prices[Math.Clamp(ch.Level, 1, at.Prices.Length) - 1];
    private static bool Revivable(Campaign c, Character ch) => StandardCombatEngine.Revivable(ch, c.ElapsedSeconds, Rite);    private static Terms For(Campaign c, ContentRevival at, string actor)
    {
        var dead = PartyEngine.CharacterFor(c, actor); long price = Price(at, dead), own = Math.Min(price, Purse.Held(dead));
        return new(actor, dead.Name, price, own, Math.Min(price - own, Purse.Held(c.ActingCharacter)));
    }

    public static ActionChoice[] Choices(Campaign c)
    {
        if (Written(c) is not { } at || c.SceneId != at.SceneId) return [];
        long debt = Debt(c), held = Purse.Held(c.ActingCharacter);
        return [.. PartyEngine.Characters(c).Where(p => Revivable(c, p.Character) && Remains.Here(c, p.Id)).Select(p => For(c, at, p.Id)).Where(t => debt == 0 || t.Debt == 0)
                .Select(t => new ActionChoice(Raise, t.ActorId, $"复活{t.Name}（{t.Text}）")),
            .. debt > 0 && held > 0 ? new ActionChoice[] { new(Repay, at.NpcId, "归还复活欠款（" + Portion(held, debt) + "）") } : []];
    }
    private static string Portion(long held, long debt) => held >= debt ? Purse.Money(debt) : "先还 " + Purse.Money(held) + "，共欠 " + Purse.Money(debt);
    // Its target, cost and note, as the page and the player's confirmation show them.
    public static (string Target, string Cost, string Note) Details(Campaign c, string kind, string target)
    {
        var at = Written(c)!; string who = ContentRuntime.PublicName(c, c.Adventure!.Npcs.First(n => n.Id == at.NpcId));
        return kind == Repay ? (who, Portion(Purse.Held(c.ActingCharacter), Debt(c)), "") :
            For(c, at, target) is var t ? (t.Name, t.Text + "；1 小时", "复活后 1 点生命，D20 检定 -4，每次长休减 1。" + (t.Own > 0 ? $"先用{t.Name}自己的 {Purse.Money(t.Own)}。" : "")) : default;
    }

    public static Resolution Resolve(Campaign c, string kind, string target)
    {
        if (!Choices(c).Any(a => a.Kind == kind && a.Target == target))
            throw new GameException("action_unavailable", "现在不能在这里复活或还款。", 409);
        var at = Written(c)!; string payer = c.ActingCharacter.Name;
        if (kind == Repay)
        {
            long debt = Debt(c), paid = Math.Min(debt, Purse.Held(c.ActingCharacter));
            c.ActingCharacter = Purse.Spend(c.ActingCharacter, paid); Owe(c, debt - paid);
            return new("resolved", Repay, $"{payer}还了 {Purse.Money(paid)}，" + (debt == paid ? "复活欠款已经还清。" : $"还欠 {Purse.Money(debt - paid)}。"), null, ["inventory:" + c.ActingActorId]);
        }
        var t = For(c, at, target);
        c.ActingCharacter = Purse.Spend(c.ActingCharacter, t.Mine);
        var back = StandardCombatEngine.Revived(Purse.Spend(PartyEngine.CharacterFor(c, target), t.Own), Rite);
        PartyEngine.SetCharacter(c, target, back); c.GameEnded = GameLifecycle.GameOver(c);
        Owe(c, Debt(c) + t.Debt); CharacterEngine.Advance(c, Rite.CastSeconds);
        string[] costs = [.. new[] { t.Own > 0 ? $"{t.Name}自己付出 {Purse.Money(t.Own)}" : "", t.Mine > 0 ? $"{payer}付出 {Purse.Money(t.Mine)}" : "",
            t.Debt > 0 ? $"还欠 {Purse.Money(t.Debt)}" : "" }.Where(x => x != "")];
        return new("resolved", Raise, $"{at.Text} {t.Name}复活，HP {back.HitPoints}/{back.MaxHitPoints}，D20 检定 -{back.Ordeal}（每次长休减 1）。{string.Join("，", costs)}。",
            null, ["inventory:" + c.ActingActorId, "inventory:" + target]);
    }
    private static void Owe(Campaign c, long amount)
    {
        c.RevivalDebt = amount; c.Facts.Remove(Owed);
        if (amount > 0) c.Facts.Add(Owed);
    }

    // How this fallen character can still be brought back; empty when the adventure has no such place or it is too late.
    public static string Way(Campaign c, Character dead)
    {
        if (Written(c) is not { } at || !Revivable(c, dead)) return "";
        long days = Math.Max(1, (Rite.Revive - (c.ElapsedSeconds - dead.DiedAtSeconds) + 86399) / 86400);
        return $"{days} 天内到{c.Adventure!.Scenes.First(s => s.Id == at.SceneId).Title}，{Purse.Money(Price(at, dead))}" + (Debt(c) > 0 ? "（要付清，不能再欠）" : "");
    }
}
