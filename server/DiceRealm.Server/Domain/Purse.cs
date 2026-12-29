namespace DiceRealm.Server.Domain;

// A character's coins, counted in copper: the five of the 2024 rules. What is found is carried as it was found; paying keeps the
// biggest coins the rest allows, and change, like every sum told, is in gold, silver and copper.
public static class Purse
{
    public sealed record Coin(string Id, string Name, string Label, long Cp);
    public static readonly Coin[] Coins =
    [
        new("platinum-piece", "Platinum Piece", "铂金币", 1000), new("gold-piece", "Gold Piece", "金币", 100),
        new("electrum-piece", "Electrum Piece", "银金币", 50), new("silver-piece", "Silver Piece", "银币", 10), new("copper-piece", "Copper Piece", "铜币", 1)
    ];
    private static readonly Coin[] Change = [.. Coins.Where(coin => coin.Cp is 100 or 10 or 1)];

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
        foreach (var coin in Change) { kept[coin.Id] += left / coin.Cp; left %= coin.Cp; }
        return ch with { Inventory = [.. ch.Inventory.Where(i => !IsCoin(i.Id)), .. Coins.Where(coin => kept[coin.Id] > 0)
            .Select(coin => new Item(coin.Id, coin.Name, (int)Math.Min(int.MaxValue, kept[coin.Id]), false))] };
    }
    public static Character Receive(Character ch, long cp)
    {
        var inventory = ch.Inventory.ToList();
        foreach (var coin in Change)
        {
            int n = (int)Math.Min(int.MaxValue, cp / coin.Cp); cp %= coin.Cp; if (n == 0) continue;
            int at = inventory.FindIndex(i => i.Id == coin.Id);
            if (at < 0) inventory.Add(new(coin.Id, coin.Name, n, false)); else inventory[at] = inventory[at] with { Quantity = inventory[at].Quantity + n };
        }
        return ch with { Inventory = [.. inventory] };
    }
    public static string Money(long cp) => cp == 0 ? "0 铜币" :
        string.Join(" ", Change.Where(coin => cp / coin.Cp % (coin.Cp == 100 ? long.MaxValue : 10) > 0)
            .Select(coin => (coin.Cp == 100 ? cp / 100 : cp / coin.Cp % 10) + " " + coin.Label));
}
