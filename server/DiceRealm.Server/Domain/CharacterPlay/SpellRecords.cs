using System.Text.Json;

namespace DiceRealm.Server.Domain;

// A spell the engine does not settle: one without a complete card (a 2nd-level spell from the caster's own slot, a scroll),
// or any spell cast outside a fight on someone or something that is not of the party (a captive healed, a door frozen):
// the DM records the cast. The server checks the source is the caster's own and available, rolls the
// spellcasting check a scroll above the reader's level asks for, spends the slot, charges or scroll, and starts
// Concentration. What the spell then does is the DM's ruling, with check_request for saves.
public static class SpellRecords
{
    public static Resolution Cast(Campaign c, PendingIntent intent, string optionId, string reason, IDice dice, string? target = null)
    {
        reason = reason?.Trim() ?? "";
        if (reason.Length is < 1 or > 300 || reason.Any(char.IsControl)) throw Invalid("写明施法的对象和方式。");
        var ch = PlayResources.Ensure(c.ActingCharacter);
        var option = CharacterPlayEngine.SpellSources(ch).SingleOrDefault(o => o.Id == optionId)
            ?? throw Invalid("没有这个施法来源；从 context_read scope=character 的 spellRoutes 里选。");
        target = target?.Trim() ?? "";
        if (target.Length > 80 || target.Any(char.IsControl)) throw Invalid("写明施在谁或什么上。");
        if (SpellCards.All.TryGetValue(option.SpellId, out var card) && card.Complete)
        {
            if (CombatEngine.InCombat(c) || target == "" || PartyEngine.Snapshot(c).Members.Any(m => m.Id == target || m.Character?.Name == target))
                throw Invalid($"{option.Name}施给队员或在战斗里施放时，由玩家的施法选项结算，不用记录；施在队伍以外的人或物身上，用 target 写明是谁。");
        }
        var spell = AdvancementCatalog.Get().Spells.Single(s => s.Id == option.SpellId);
        var scroll = MagicItems.Scroll(option.Resource);
        if (!option.Available) throw Invalid(option.Reason);
        if (option.Resource != "" && option.Remaining <= 0) throw Invalid("这个来源已经用尽。");
        string level = spell.Level == 0 ? "戏法" : (MagicItems.ChargeLevel(option.Resource) is > 0 and var l ? l : SlotLevel(option.Resource, spell.Level)) + "环";
        // The cast takes its time before it takes hold; in a fight the rounds count it.
        if (!CombatEngine.InCombat(c)) { CharacterEngine.Advance(c, CastSeconds(spell.Casting)); ch = PlayResources.Ensure(c.ActingCharacter); }
        string head = $"{ch.Name}{(target == "" ? "" : "对" + target)}施放{option.Name}（{level}";
        var (read, check, _) = MagicItems.ReadCheck(ch, option, dice.Roll);
        if (option.Resource != "") ch = MagicItems.Spend(ch, option.Resource);
        if (!read)
        {
            PartyEngine.SetCharacter(c, c.ActingActorId, ch);
            return new("resolved", "spell.record", $"{ch.Name}{check}。", null, ["character:" + ch.Id]);
        }
        if (check != "") head = $"{ch.Name}{check}。" + head;
        var shown = MagicItems.Reveal(ch);
        string reveal = ReferenceEquals(shown, ch) ? "" : "；隐形结束";
        ch = shown;
        long? lasts = Concentration(spell.Duration);
        if (lasts is { } seconds) ch = ch with { Concentration = new(spell.Id, option.Source, c.ElapsedSeconds + seconds) };
        PartyEngine.SetCharacter(c, c.ActingActorId, ch);
        CharacterEngine.Sync(c);
        string cost = option.Resource == "" ? "" : MagicItems.Charge(option.Resource) is { } charge ? $"，消耗 {charge.Cost} 发充能" :
            scroll is not null ? "，卷轴已用掉" : $"，消耗 {option.Resource} ×1";
        // An item casts with numbers of its own; the caster's own are on their sheet.
        bool item = scroll is not null || MagicItems.Charge(option.Resource) is not null;
        return new("resolved", "spell.record", head + cost + (item ? $"；豁免 DC {option.SaveDc}，法术攻击 +{option.AttackBonus}" : "") +
            (lasts is not null ? "；开始专注" : "") + reveal + "）" + (target == "" ? "：" + reason.TrimEnd('。') : "") + "。", null, ["character:" + ch.Id]);
    }
    private static int SlotLevel(string resource, int fallback) => Enumerable.Range(1, 9).FirstOrDefault(n =>
        resource == AdvancementProjection.SlotName(n) || resource == AdvancementProjection.SlotName(n, true), fallback);
    // The catalog's casting time: "1 action", "1 minute", "10 minutes", "8 hours".
    private static long CastSeconds(string casting) => casting.Split(' ') is [var n, var unit, ..] && int.TryParse(n, out int amount) ? unit.TrimEnd('s') switch
        { "minute" => 60L * amount, "hour" => 3600L * amount, _ => NaturalActions.ExplorationSeconds } : NaturalActions.ExplorationSeconds;
    // Concentration and how long it can last, from the catalog's duration.
    private static long? Concentration(JsonElement duration)
    {
        if (duration.ValueKind != JsonValueKind.Array) return null;
        foreach (var d in duration.EnumerateArray())
        {
            if (!d.TryGetProperty("concentration", out var c) || c.ValueKind != JsonValueKind.True || !d.TryGetProperty("duration", out var span)) continue;
            int amount = span.TryGetProperty("amount", out var a) ? a.GetInt32() : 1;
            return (span.TryGetProperty("type", out var t) ? t.GetString() : "") switch
            { "round" => 6L * amount, "minute" => 60L * amount, "hour" => 3600L * amount, "day" => 86400L * amount, _ => null };
        }
        return null;
    }
    private static GameException Invalid(string message) => new("invalid_spell_record", message + "未记录施法，未消耗资源。");
}
