namespace DiceRealm.Server.Domain;

// A Healer's Kit (XPHB): ten uses, each of which stabilizes someone at 0 Hit Points without a Wisdom (Medicine) check. The
// kit in use counts down in Item.Charges (full while that is null); a spent kit is gone.
public static class HealersKit
{
    public const int Uses = 10;
    public static bool Is(Item item) => item.Id == "healer-s-kit" || item.RulesId == "equipment:xphb:healer-s-kit";
    private static Item? Carried(Character ch) => ch.Inventory.FirstOrDefault(i => i.Quantity > 0 && Is(i));
    public static int Left(Item kit) => kit.Charges ?? Uses;
    public static int Left(Character ch) => Carried(ch) is { } kit ? Left(kit) : 0;
    public static Character Use(Character ch)
    {
        var kit = Carried(ch) ?? throw new GameException("action_unavailable", "身上没有医疗包。", 409);
        int left = Left(kit) - 1;
        return ch with { Inventory = [.. ch.Inventory.Select(i => ReferenceEquals(i, kit) ? left > 0 ? i with { Charges = left } : i with { Quantity = i.Quantity - 1, Charges = null } : i).Where(i => i.Quantity > 0)] };
    }
}
