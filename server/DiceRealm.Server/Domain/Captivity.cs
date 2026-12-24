using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// The foes of a written encounter who left their own place, and where they stand now.
public sealed record EncounterMove(string EncounterId, string SceneId)
{
    public static void Set(Campaign c, string encounterId, string sceneId)
    {
        c.EncounterMoves?.RemoveAll(m => m.EncounterId == encounterId);
        // Back at their own place they are simply there again.
        if (c.Adventure!.Scenes.Any(s => s.Id == sceneId && s.Encounter?.Id == encounterId)) return;
        (c.EncounterMoves ??= []).Add(new(encounterId, sceneId));
    }
}

// Where the dead lie. A body goes with the party that is free to carry it; captives leave it where they were marched off,
// and it is taken up again when the party next leaves that place on its own.
public static class Remains
{
    public static bool Here(Campaign c, string actor) => c.RemainsAt?.GetValueOrDefault(actor) is not { } at || at == c.SceneId;
    public static string? Place(Campaign c, string actor) => Here(c, actor) ? null : Adventure.ForScene(c, c.RemainsAt![actor]).Title;
    public static void LeaveBehind(Campaign c)
    {
        foreach (var (id, _) in PartyEngine.Characters(c).Where(p => GameLifecycle.Dead(p.Character))) (c.RemainsAt ??= []).TryAdd(id, c.SceneId);
    }
    public static void PickUp(Campaign c)
    {
        foreach (string id in (c.RemainsAt ?? []).Where(r => r.Value == c.SceneId || !GameLifecycle.Dead(c, r.Key)).Select(r => r.Key).ToArray()) c.RemainsAt!.Remove(id);
        if (c.RemainsAt is { Count: 0 }) c.RemainsAt = null;
    }
}

public sealed record SeizedGear(string ActorId, Item[] Items, string Holder);
// Items names only some of them (as the host is told them); none named means all.
public sealed record PartyGearRequest(string[] ActorIds, bool Taken, string Holder,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Items = null);

// Weapons and shields taken off a member and given back. While they are gone they are nowhere on the sheet: not in hand,
// not in the pack, not in the next fight.
public static class PartyGear
{
    private static bool Arms(Item i) => i.Quantity > 0 && PlayCatalog.Equipment(i.Id) is { } e && (e.WeaponCategory.Length > 0 || e.Kind == "S");
    public static bool Armed(Character ch) => ch.Inventory.Any(Arms);
    private static string Names(IEnumerable<Item> items) => string.Join("、", items.Select(i => i.Name + (i.Quantity > 1 ? " ×" + i.Quantity : "")));

    public static Resolution Set(Campaign c, PartyGearRequest request, Func<string, string>? shown = null)
    {
        string Shown(Item i) => shown?.Invoke(i.Name) ?? i.Name;
        bool Named(Item i) => request.Items is not { Length: > 0 } names || names.Any(n => n == i.Id || n == i.Name || n == Shown(i));
        string holder = request.Holder?.Trim() ?? "";
        if (CombatEngine.InCombat(c)) throw Invalid("战斗里的缴械由战斗结算。");
        if (holder.Length is < 1 or > 60 || holder.Any(char.IsControl)) throw Invalid("holder 用几个字写兵器在谁手里（60 字内）。");
        if (request.ActorIds is not { Length: >= 1 and <= 6 } ids || ids.Distinct().Count() != ids.Length ||
            ids.Any(id => !PartyEngine.Characters(c).Any(p => p.Id == id) || GameLifecycle.Dead(c, id))) throw Invalid("actorIds 填队伍里活着的角色，不重复。");
        var there = ids.SelectMany(id => request.Taken ? PartyEngine.CharacterFor(c, id).Inventory.Where(Arms) : c.SeizedGear?.FirstOrDefault(s => s.ActorId == id)?.Items ?? []).ToArray();
        if (there.Length == 0) throw Invalid(request.Taken ? "他们身上没有兵器和盾牌。" : "他们没有被缴走的东西。");
        if (request.Items?.FirstOrDefault(n => !there.Any(i => n == i.Id || n == i.Name || n == Shown(i))) is { } unknown)
            throw Invalid($"没有「{unknown}」；items 照这些名字填：{string.Join("、", there.Select(Shown).Distinct())}。");
        var lines = ids.Select(id => request.Taken ? Take(c, id, holder, Named) : Return(c, id, Named)).Where(line => line.Length > 0).ToArray();
        CharacterEngine.Sync(c);
        return new("resolved", "party.gear", string.Join("；", lines) + "。", null, ids.Select(id => "inventory:" + id).ToArray());
    }

    public static string Take(Campaign c, string actor, string holder, Func<Item, bool>? named = null)
    {
        var ch = PartyEngine.CharacterFor(c, actor);
        bool Goes(Item i) => Arms(i) && named?.Invoke(i) != false;
        var arms = ch.Inventory.Where(Goes).ToArray();
        if (arms.Length == 0) return "";
        ch = EquipmentLoadout.Commit(ch, new("", "", "", "", "melee", "one"));
        PartyEngine.SetCharacter(c, actor, ch with { Inventory = ch.Inventory.Where(i => !Goes(i)).ToArray() });
        var before = c.SeizedGear?.FirstOrDefault(s => s.ActorId == actor);
        c.SeizedGear = [.. (c.SeizedGear ?? []).Where(s => s.ActorId != actor), new(actor, [.. before?.Items ?? [], .. arms.Select(i => i with { Equipped = false })], holder)];
        return ch.Name + "的" + Names(arms) + "被缴走了，在" + holder + "手里";
    }

    private static string Return(Campaign c, string actor, Func<Item, bool> named)
    {
        if (c.SeizedGear?.FirstOrDefault(s => s.ActorId == actor) is not { } seized || seized.Items.Where(named).ToArray() is not { Length: > 0 } back) return "";
        var ch = PartyEngine.CharacterFor(c, actor); var inventory = ch.Inventory.ToList();
        foreach (var item in back)
        {
            int at = inventory.FindIndex(i => i.Id == item.Id);
            if (at < 0) inventory.Add(item); else inventory[at] = inventory[at] with { Quantity = inventory[at].Quantity + item.Quantity };
        }
        PartyEngine.SetCharacter(c, actor, EquipmentLoadout.TakeUp(ch with { Inventory = inventory.ToArray() }, back.Select(i => i.Id)));
        c.SeizedGear.Remove(seized);
        if (back.Length < seized.Items.Length) c.SeizedGear.Add(seized with { Items = seized.Items.Except(back).ToArray() });
        if (c.SeizedGear.Count == 0) c.SeizedGear = null;
        return ch.Name + "拿回了" + Names(back);
    }

    // What the host has to know while anything is gone.
    public static string Told(Campaign c) => c.SeizedGear is not { Count: > 0 } seized ? "" :
        "被缴走的兵器：" + string.Join("；", seized.Select(s => PartyEngine.CharacterFor(c, s.ActorId).Name + "的" + Names(s.Items) + "，在" + s.Holder + "手里")) +
        "。他们现在手里没有这些，叙事照此写；此刻摆在哪、离多远没有别的记录，由你按场面定，不用查找。夺回或被还回来时用 party_gear taken=false，只拿回其中几件就在 items 里写名字。";
    private static GameException Invalid(string message) => new("invalid_party_gear", message + "没有改动任何物品。");
}
