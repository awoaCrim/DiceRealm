namespace DiceRealm.Server.Domain;

// A character's coins, counted in copper. Paying keeps the biggest coins the rest allows and makes change for what is left over.
public static class Purse
{
    private static readonly (string Id, string Name, string Label, long Cp)[] Coins =
        [("gold-piece", "Gold Piece", "金币", 100), ("silver-piece", "Silver Piece", "银币", 10), ("copper-piece", "Copper Piece", "铜币", 1)];

    public static bool IsCoin(string id) => Coins.Any(coin => coin.Id == id);
    public static long Worth(string id) => Coins.First(coin => coin.Id == id).Cp;
    private static long Count(Character ch, string id) => ch.Inventory.Where(i => i.Id == id).Sum(i => (long)i.Quantity);
    public static long Held(Character ch) => Coins.Sum(coin => Count(ch, coin.Id) * coin.Cp);
    public static Character Spend(Character ch, long cost)
    {
        if (cost == 0) return ch;
        long left = Held(ch) - cost;
        ArgumentOutOfRangeException.ThrowIfNegative(left);
        var kept = new Dictionary<string, long>();
        foreach (var coin in Coins) { long n = Math.Min(Count(ch, coin.Id), left / coin.Cp); kept[coin.Id] = n; left -= n * coin.Cp; }
        foreach (var coin in Coins) { kept[coin.Id] += left / coin.Cp; left %= coin.Cp; }
        return ch with { Inventory = [.. ch.Inventory.Where(i => !IsCoin(i.Id)), .. Coins.Where(coin => kept[coin.Id] > 0)
            .Select(coin => new Item(coin.Id, coin.Name, (int)Math.Min(int.MaxValue, kept[coin.Id]), false))] };
    }
    public static Character Receive(Character ch, long cp)
    {
        var inventory = ch.Inventory.ToList();
        foreach (var coin in Coins)
        {
            int n = (int)Math.Min(int.MaxValue, cp / coin.Cp); cp %= coin.Cp; if (n == 0) continue;
            int at = inventory.FindIndex(i => i.Id == coin.Id);
            if (at < 0) inventory.Add(new(coin.Id, coin.Name, n, false)); else inventory[at] = inventory[at] with { Quantity = inventory[at].Quantity + n };
        }
        return ch with { Inventory = [.. inventory] };
    }
    public static string Money(long cp) => cp == 0 ? "0 铜币" :
        string.Join(" ", Coins.Where(coin => cp / coin.Cp % (coin.Cp == 100 ? long.MaxValue : 10) > 0)
            .Select(coin => (coin.Cp == 100 ? cp / 100 : cp / coin.Cp % 10) + " " + coin.Label));
}
