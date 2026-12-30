using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record HarnessToolsOpenArgs(string[] Names);

// A long tool list makes a small model miss the right one, so a request carries the tools of every round and the ones
// this moment calls for. The rest wait on the shelf: tools_open names them in a line each and puts them on the table
// for the rest of the run. The shelf is about what is shown, never about what is allowed (frame.AvailableTools).
public static class HarnessToolShelf
{
    public const string Open = "tools_open", Look = "map_look";

    private static readonly (string Name, string Use)[] Shelf =
    [
        ("checks_result", "这里做过的检定和结果"),
        ("rules_search", "查规则、法术、怪物条目"),
        ("rules_read", "读一条规则全文"),
        ("dm_reference", "DC、物件、陷阱、危险的速查"),
        ("ctx_search", "搜以前的剧情"),
        ("ctx_expand", "读一段旧剧情的原文"),
        ("story_shared_read", "玩家公开发表的话"),
        ("world_search", "搜人物、任务、地点和线索的记录"),
        ("combat_history_read", "打过的战斗的经过"),
        ("encounter_read", "已存遭遇的名单、位置和隐匿"),
        ("encounter_plan", "按队伍等级挑怪物"),
        ("treasure_generate", "剧本没写时拟一份战利品"),
        ("item_enhance", "地点或力量给武器、护甲临时附魔"),
        ("spell_record", "记录施给队外的人或物、或没有规则卡的法术"),
        ("party_condition", "队员被捆住、蒙眼、下药，或脱身"),
        ("party_gear", "队员的兵器被缴走或拿回来"),
        ("party_taken", "敌人押着被俘的全队转移"),
        ("party_store", "货车、驮骡、营地、箱子：带走、留下、新得来，或把一整批货点清"),
        ("map_request", "生成一张地图"),
        ("map_select", "换当前地图"),
        ("token_read", "一个棋子的详情"),
        ("token_update", "改棋子的名字、描述或图标"),
        ("token_remove", "把棋子移出地图"),
        ("encounter_settle", "遭遇没开打就化解"),
        ("actions_list", "候选里没放进来的换装和施法选项；眼前的候选已经在 execution_state 里")
    ];

    public static bool Knows(string name) => Shelf.Any(s => s.Name == name);

    // The rules name shelved tools, so a host may call one without taking it out first: that is a call like any other.
    public static bool Offers(HarnessToolDescriptor[] tools, string name) => tools.Any(t => t.Name == name || t.Name == Open &&
        t.InputSchema.GetProperty("properties").GetProperty("names").GetProperty("items").TryGetProperty("enum", out var names) && names.EnumerateArray().Any(n => n.GetString() == name));

    public static HarnessToolDescriptor[] Show(HarnessToolDescriptor[] tools, HarnessExecutionFrame frame, HarnessChatMessage[] messages)
    {
        var shelved = Shelf.Where(s => tools.Any(t => t.Name == s.Name)).ToArray();
        // Whatever this run already took out or called by name stays on the table.
        var opened = messages.Where(m => m.Role == "tool").SelectMany(m => m is { Name: Open, IsError: not true } ? Opened(m.Content) : [m.Name ?? ""]).ToHashSet(StringComparer.Ordinal);
        bool Out(string name) => !Knows(name) || opened.Contains(name) || Called(name, frame);
        // What is on the table already is not offered again: a model that reads it there takes it out a second time.
        var left = shelved.Where(s => !Out(s.Name)).ToArray();
        // The shelf comes last: a model with nothing to look up reaches for whatever stands first.
        return tools.OrderBy(t => t.Name == Open).Where(t => t.Name == Open ? left.Length > 0 : Out(t.Name))
            .Select(t => t.Name == Open ? Label(t, left) : t).ToArray();
    }

    // The round's own guidance names it, or what is going on is what it is for.
    private static bool Called(string tool, HarnessExecutionFrame frame) => tool switch
    {
        "combat_history_read" or "party_condition" => frame.Agent?.AfterCombat is not null || Guided(tool, frame),
        "party_store" => frame.Stores is not null || Guided(tool, frame),
        "spell_record" => frame.Self?.SpellRoutes is { Length: > 0 },
        _ => Guided(tool, frame)
    };
    // Tool names are fixed identifiers, written into the guidance by the server itself.
    private static bool Guided(string tool, HarnessExecutionFrame frame) => frame.WorkingContext?.Guidance?.Contains(tool, StringComparison.Ordinal) == true;

    private static HarnessToolDescriptor Label(HarnessToolDescriptor open, (string Name, string Use)[] shelved)
    {
        var schema = JsonNode.Parse(open.InputSchema.GetRawText())!.AsObject();
        schema["properties"]!["names"]!["items"]!["enum"] = new JsonArray(shelved.Select(s => (JsonNode?)JsonValue.Create(s.Name)).ToArray());
        return open with { Description = open.Description + string.Join("；", shelved.Select(s => s.Name + " " + s.Use)) + "。", InputSchema = HarnessJson.Element(schema) };
    }

    private static string[] Opened(string content)
    {
        using var json = JsonDocument.Parse(content);
        return json.RootElement.TryGetProperty("opened", out var names) ? names.EnumerateArray().Select(n => n.GetString()!).ToArray() : [];
    }

    // The painted map goes along only once this run works with it: the board in the frame already says where everyone stands.
    public static bool ShowsMap(HarnessExecutionFrame frame, HarnessChatMessage[] messages) => frame.Agent?.Role != "combat" &&
        messages.Skip(Array.FindLastIndex(messages, m => m.Role == "user" && m.Content.StartsWith("{\"combatReturn\"", StringComparison.Ordinal)) + 1).Any(m => m is { Role: "tool", IsError: not true, Name: Look or "map_select" or "map_request" or "token_spawn" or "encounter_prepare" });
}
