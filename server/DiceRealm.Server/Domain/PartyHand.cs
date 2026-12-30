using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// What the players do among themselves with what they carry, settled at once by the server and told in one quiet line: the
// host is not asked, and its rounds go on. Operation: give (ItemId, Quantity or Cp, To), take (a teammate's shared item,
// From), share (whether one's own ItemId is for everybody, On), split (every coin of the party, evenly), help (To: stand by a
// teammate for their next ability check, On), stow (ItemId, Quantity, To: a store that is here), fetch (ItemId: what lies in the
// store From), carry (whether the store To goes along with the party, On).
public sealed record PartyHandRequest(string RequestId, string Operation, string? ItemId = null, int Quantity = 1, long Cp = 0, string? To = null, string? From = null, bool On = true);
// Something a teammate put into the reader's hands, for the word that tells them and the way to give it back.
public sealed record PartyHanded(int Sequence, string From, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? ItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Quantity = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Cp = 0);
public sealed record PartyHelp(string Helper, string Target);

public static class PartyHand
{
    // Who stands ready to help whom: whoever has fallen helps nobody until they are up again.
    public static PartyHelp[] Helping(Campaign c) => [.. (c.Helps ?? []).Where(h => PartyEngine.Characters(c).Any(p => p.Id == h.Helper) &&
        PartyEngine.CharacterFor(c, h.Helper) is { HitPoints: > 0 } who && !who.Conditions.Contains("Unconscious"))];
    public const string Kind = "party.hand";
    // Its record is told apart from everybody's actions: it never holds up, voids or replaces one.
    public static bool Is(GameEvent e) => e.Kind == Kind;

    public static Resolution Settle(Campaign c, PartyHandRequest request)
    {
        string me = c.ActingActorId, name = c.ActingCharacter.Name;
        switch (request.Operation)
        {
            case "give" when request.ItemId is { Length: > 0 }:
            {
                var to = Teammate(c, request.To); Within(c, me, to.Id);
                return Pass(c, me, to.Id, request.ItemId, request.Quantity, $"{name}把", $"交给了{to.Character.Name}");
            }
            case "give":
            {
                var to = Teammate(c, request.To); Within(c, me, to.Id);
                if (request.Cp < 1 || request.Cp > Purse.Held(c.ActingCharacter)) throw Refuse("钱不够。");
                PartyEngine.SetCharacter(c, me, Purse.Spend(c.ActingCharacter, request.Cp));
                PartyEngine.SetCharacter(c, to.Id, Purse.Receive(PartyEngine.CharacterFor(c, to.Id), request.Cp));
                return Done($"{name}把 {Purse.Money(request.Cp)}交给了{to.Character.Name}。", me, to.Id);
            }
            case "take":
            {
                var from = Teammate(c, request.From, alive: false); Within(c, me, from.Id);
                if (from.Character.Inventory.FirstOrDefault(i => i.Id == request.ItemId) is not { Shared: true }) throw Refuse("这件东西现在不是大家共用的。");
                return Pass(c, from.Id, me, request.ItemId!, request.Quantity, $"{name}从{from.Character.Name}那里拿走了", "");
            }
            case "share":
            {
                var item = c.ActingCharacter.Inventory.FirstOrDefault(i => i.Id == request.ItemId) ?? throw Refuse("你身上没有这件东西。");
                if (Purse.IsCoin(item.Id) || request.On && item.Equipped) throw Refuse(item.Equipped ? "正用着的东西不能共用，先放下。" : "钱用「平分」来分。");
                PartyEngine.SetCharacter(c, me, c.ActingCharacter with { Inventory = [.. c.ActingCharacter.Inventory.Select(i => i == item ? i with { Shared = request.On } : i)] });
                return Done(request.On ? $"{name}的「{item.Name}」大家都能拿。" : $"{name}收回了「{item.Name}」。", me);
            }
            case "split":
            {
                if (CombatEngine.InCombat(c)) throw Refuse("打完再分。");
                var living = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(p.Character)).ToArray();
                long all = living.Sum(p => Purse.Held(p.Character)), share = living.Length < 2 ? 0 : all / living.Length;
                if (share == 0) throw Refuse("没有钱可以分。");
                // What does not divide stays with whoever counts it out.
                foreach (var p in living) PartyEngine.SetCharacter(c, p.Id, Purse.Receive(Purse.Spend(p.Character, Purse.Held(p.Character)), p.Id == me ? all - share * (living.Length - 1) : share));
                return Done($"{name}把大家的钱平分了，每人 {Purse.Money(share)}。", [.. living.Select(p => p.Id)]);
            }
            case "help":
            {
                if (CombatEngine.InCombat(c)) throw Refuse("战斗里用「协助」动作。");
                var to = Teammate(c, request.To);
                var helps = (c.Helps ?? []).Where(h => h.Helper != me).ToList();
                if (request.On) helps.Add(new(me, to.Id));
                c.Helps = helps.Count == 0 ? null : helps;
                return Done(request.On ? $"{name}准备帮{to.Character.Name}一把。" : $"{name}不再协助{to.Character.Name}。", me);
            }
            case "stow":
            {
                var store = Store(c, request.To); if (request.Quantity < 1) throw Refuse("数量至少是 1。");
                if (Purse.IsCoin(request.ItemId ?? "")) throw Refuse("钱随身带着。");
                PartyEngine.SetCharacter(c, me, PartyAwards.Without(c.ActingCharacter, new(request.ItemId ?? "", request.Quantity), null, out var item, Refuse));
                if (item.Magic is not null || item.RulesId is not null || MagicItems.IsInstance(item.Id)) throw Refuse(item.Name + "是单独的一件，自己收着或交给队友。");
                StorySupplies.PutIn(c, store, new(item.Id.StartsWith("story-item:", StringComparison.Ordinal) ? "" : item.Id, item.Name, request.Quantity, Look: item.Look ?? ""));
                return Done($"{name}把「{item.Name}」×{request.Quantity} 放进了{store.Name}。", me);
            }
            case "fetch":
            {
                var store = Store(c, request.From);
                var supply = StorySupplies.Current(c).FirstOrDefault(s => s.Id == request.ItemId && s.Source.Id == store.Id) ?? throw Refuse("东西已经不在那里了。");
                if (request.Quantity < 1 || request.Quantity > supply.Remaining) throw Refuse($"只剩 {supply.Remaining} {supply.Unit}。");
                PartyAwards.Grant(c, new PendingIntent { Id = request.RequestId, ActorId = me, Text = "", RootSequence = c.Version }, new("从" + store.Name + "拿", 0, [new(me, supply.ItemId, supply.Name, request.Quantity, supply.Id, supply.Look)]));
                return Done($"{name}从{store.Name}拿了「{(supply.ItemId.Length > 0 ? PlayCatalog.ItemName(supply.ItemId) : supply.Name)}」×{request.Quantity}。", me);
            }
            case "carry":
            {
                var store = Store(c, request.To);
                if (store.WithParty == request.On) throw Refuse(request.On ? store.Name + "已经跟着队伍了。" : store.Name + "已经留在这里了。");
                if (request.On && !StoryStores.Moves(store)) throw Refuse(store.Name + "带不走。");
                StoryStores.Move(c, store, request.On);
                return Done(request.On ? $"队伍带上了{store.Name}。" : $"{store.Name}留在了这里。", me);
            }
            default: throw new GameException("invalid_input", "没有这种操作。", 400);
        }
    }

    // Everything handed to this seat that is still among the recent records.
    public static PartyHanded[] For(Campaign c, string actor) => [.. c.Events.TakeLast(24).Where(e => Is(e) && e.Origin?.Target == actor && e.ActorId != actor)
        .Select(e => Read(e, actor)).OfType<PartyHanded>()];
    // What the record says came to this seat, so that it can go back.
    private static PartyHanded? Read(GameEvent e, string actor)
    {
        long cp = 0;
        foreach (var change in e.Origin!.Changes.Where(x => x.Operation == "inventory" && x.ActorId == actor))
        {
            int more = (int.TryParse(change.After, out int after) ? after : 0) - (int.TryParse(change.Before, out int before) ? before : 0);
            if (Purse.IsCoin(change.Key)) cp += more * Purse.Worth(change.Key);
            else if (more > 0) return new(e.Sequence, e.ActorId, change.Label.Split(" · ", 2)[^1], change.Key, more);
        }
        return cp > 0 ? new(e.Sequence, e.ActorId, "", Cp: cp) : null;
    }

    private static Resolution Pass(Campaign c, string from, string to, string itemId, int quantity, string before, string after)
    {
        var giver = PartyEngine.CharacterFor(c, from);
        if (quantity < 1) throw Refuse("数量至少是 1。");
        if (Purse.IsCoin(itemId)) throw Refuse("钱按数目给，不按枚。");
        if (giver.Inventory.FirstOrDefault(i => i.Id == itemId) is not { } held) throw Refuse("东西已经不在那里了。");
        if (held.Quantity < quantity) throw Refuse($"只有 {held.Quantity} 份。");
        var left = PartyAwards.Without(giver, new(itemId, quantity), null, out var item, Refuse);
        PartyEngine.SetCharacter(c, from, left);
        PartyAwards.Receive(c, to, item with { Quantity = quantity, Equipped = false, Shared = false });
        return Done($"{before}「{item.Name}」×{quantity}{(after == "" ? "" : " " + after)}。", from, to);
    }

    private static StorePlace Store(Campaign c, string? id)
    {
        if (CombatEngine.InCombat(c)) throw Refuse("打完再去拿放东西。");
        return StoryStores.Here(c, id) ?? throw Refuse("它不在这里。");
    }
    private static (string Id, Character Character) Teammate(Campaign c, string? id, bool alive = true)
    {
        var found = PartyEngine.Characters(c).FirstOrDefault(p => p.Id == id);
        if (found.Character is null || id == c.ActingActorId) throw Refuse("只能和队友交接。");
        if (alive && GameLifecycle.Dead(found.Character)) throw Refuse($"{found.Character.Name}已经死了。");
        return (found.Id, found.Character);
    }
    // Out of a fight the party is together. In one, things change hands on one's own turn and within reach.
    private static void Within(Campaign c, string a, string b)
    {
        if (!CombatEngine.InCombat(c) || c.Combat is not { } fight) return;
        if (fight.ActiveActorId != c.ActingActorId) throw Refuse("战斗中轮到你时才能交接。");
        var units = fight.Units.Where(u => u.Id == a || u.Id == b).ToArray();
        if (units.Length != 2 || !CombatGeometry.Reach(fight, units[0], units[1])) throw Refuse("要挨着才递得到，先走过去。");
    }
    private static Resolution Done(string summary, params string[] who) => new("resolved", Kind, summary, null, [.. who.Distinct().Select(id => "inventory:" + id)]);
    private static GameException Refuse(string message) => new("party_hand_refused", message, 409);
}
