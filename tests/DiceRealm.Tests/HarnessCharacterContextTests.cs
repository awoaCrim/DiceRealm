using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessCharacterContextTests
{

    private static HarnessExecutionFrame Frame(Campaign c) => HarnessExecutionProtocol.Capture(c.Version,
        AdventureDirecting.Build(c, IntentContexts.Build(c, "unrelated input", [], [])), null,
        HarnessCharacterContext.Capture(c));
    private static byte[] Bytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new MemoryStream(); stream.CopyTo(output); return output.ToArray();
    }
    private static async Task Refused(Func<Task> action, string code)
    {
        try { await action(); throw new Exception("Expected refusal " + code); }
        catch (GameException e) { Check.Equal(code, e.Code); }
    }
    private static async Task<CreatedCampaign> CreateWithIdentity(Host h, string backstory, AdventureDocument? adventure = null)
    {
        var build = FullCreationTests.Named("Arden") with { Identity = new() { Name = "Arden", Backstory = backstory, Appearance = "自有身份外观" } };
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("self fixture", "Arden", adventure ?? TestContent.Document,
            Preset, Build: build));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken); return owner;
    }

    public static Task FullFactsAndIndependentSpellRoutes()
    {
        var c = TestContent.Campaign("harbor");
        var build = FullCreationTests.Complete("wizard", "dwarf", "sage") with
        { Identity = new() { Name = "SELF_IDENTITY", Pronouns = "they", Appearance = "自己的外观", Personality = "自己的个性", Backstory = new('星', 4000), Alignment = "neutral" } };
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(build));
        var grant = c.Character.BuildMechanics!.SpellGrants.Single(g => g.FreeUses == 1);
        Check.True(build.PreparedSpells.Contains(grant.Id), "The same spell is obtained by class and feat independently");
        c.Character = c.Character with { HitPoints = 1, TemporaryHitPoints = 7, Exhaustion = 1,
            Resources = c.Character.Resources.Select(r => r.Name == PlayResources.FreeSpell(grant) ? r with { Current = 0 } : r).ToArray() };
        var before = HarnessJson.Serialize(c);
        var frame = Frame(c); var self = frame.Self!;
        Check.Equal(before, HarnessJson.Serialize(c));
        Check.Equal(6, self.Abilities.Length); Check.Equal(6, self.SavingThrows.Length); Check.Equal(18, self.Skills.Length);
        foreach (var ability in c.Character.Abilities)
        {
            Check.Equal(RulesEngine.AbilityModifier(ability.Score), self.Abilities.Single(a => a.Name == ability.Name).Modifier);
            Check.Equal(RulesEngine.TestModifier(c.Character, ability.Name, "", true), self.SavingThrows.Single(a => a.Ability == ability.Name).Modifier);
        }
        foreach (var skill in self.Skills) Check.Equal(RulesEngine.TestModifier(c.Character, skill.Ability, skill.Name, false), skill.Modifier);
        Check.Equal(c.Character.ArmorClass, self.ArmorClass); Check.Equal(c.Character.ProficiencyBonus, self.ProficiencyBonus);
        Check.Equal(1, self.HitPoints); Check.Equal(7, self.TemporaryHitPoints); Check.Equal(BuildRuntime.Speed(c.Character), self.Speed);
        Check.Equal(c.Character.BuildMechanics.InitiativeBonus - 2, self.InitiativeBonus);
        Check.Equal(RulesEngine.PassivePerception(c.Character), self.PassivePerception); // exhaustion applies
        Check.Equal(4000, self.Identity!.Backstory.Length); Check.Equal("自己的个性", self.Identity.Personality);
        // Whole names read in the players' Chinese; composite notes and ids stay as written.
        Check.Equal(HarnessJson.Serialize(c.Character.Features.Select(RuleNames.Feature)), HarnessJson.Serialize(self.Features));
        Check.True(self.Features.Contains("黑暗视觉") && self.Features.Contains("Size: M; speed: 30 ft"));
        // A kit still closed says what it holds, so nobody has to look it up.
        Check.Equal(HarnessJson.Serialize(c.Character.Inventory.Select(i => i with { Name = RuleNames.Name(i.Name) })),
            HarnessJson.Serialize(self.Inventory.Select(i => i with { Name = i.Name.Split("（内有")[0] })));
        Check.True(self.Inventory.Any(i => i.Id.EndsWith("-pack", StringComparison.Ordinal) && i.Name.Contains("（内有")));
        Check.Equal(HarnessJson.Serialize(build.PreparedSpells), HarnessJson.Serialize(self.SpellSelections.Single().Prepared));
        Check.Equal(HarnessJson.Serialize(build.Spellbook), HarnessJson.Serialize(self.SpellSelections.Single().Spellbook));
        Check.Equal(c.Character.Spellcasting!.Spells.Length, self.Spells.Length);
        var routes = self.SpellRoutes.Where(s => s.SpellId == grant.Id).ToArray();
        Check.True(routes.Any(s => s.Source == "class:wizard" && s.Resource == "Spell Slots (1st)"));
        Check.True(routes.Any(s => s.Source == grant.Source && s.Resource == "Spell Slots (1st)"));
        Check.True(routes.Any(s => s.Source == grant.Source && s.Resource == PlayResources.FreeSpell(grant) && s.Remaining == 0 && !s.Available));
        Check.Equal(CharacterPlayEngine.SpellSources(c.Character).Length, self.SpellRoutes.Length);
        var resource = self.Resources.Single(r => r.Name == PlayResources.FreeSpell(grant));
        Check.Equal(0, resource.Current); Check.Equal(1, resource.Maximum); Check.Equal("long", resource.Recovery);
        var fields = HarnessJson.Element(self).EnumerateObject().Select(p => p.Name).ToArray();
        Check.True(!fields.Any(n => n is "build" or "creation" or "advancement" or "source" or "templateId"));
        // Multiclass levels/preparations and higher-slot routes use the domain projection.
        c.Character = AdvancementTests.Level(AdvancementSpellChangeTests.Qualified(c.Character), "fighter");
        c.Character = AdvancementTests.Level(c.Character, "wizard");
        self = Frame(c).Self!;
        Check.Equal(3, self.Level); Check.Equal(1, self.Classes.Single(s => s.Id == "fighter").Level);
        Check.Equal(2, self.Classes.Single(s => s.Id == "wizard").Level); Check.Equal(2, self.SpellSelections.Length);
        Check.Equal(CharacterPlayEngine.SpellSources(c.Character).Length, self.SpellRoutes.Length);
        return Task.CompletedTask;
    }

    public static async Task CompleteCollectionsAndExistingSizeBoundary()
    {
        await using var h = await Host.Start(configure: Configure(new Model((_, _) => throw new Exception("No model call"))));
        var owner = await CreateWithIdentity(h, "COLLECTIONS");
        string id = owner.Snapshot.Id;
        await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, true, c =>
        {
            c.Character = c.Character! with
            {
                Features = Enumerable.Range(0, 80).Select(i => "feature-" + i).ToArray(),
                Resources = Enumerable.Range(0, 64).Select(i => new Resource("counter-" + i, i, i + 1, "manual")).ToArray(),
                Inventory = Enumerable.Range(0, 400).Select(i => new Item("prop-" + i, "prop " + i, i + 1, false)).ToArray(),
                PlayState = c.Character.PlayState! with { ActiveWeaponId = "" }
            };
            return Task.FromResult(true);
        });
        var game = h.App.Services.GetRequiredService<GameService>();
        var frame = await game.ReadHarnessExecution(id, owner.AccessToken, PartyEngine.HostId, Id(), "无关输入", (await h.Get(id))!.Version, default);
        Check.Equal(80, frame.Self!.Features.Length); Check.Equal(64, frame.Self.Resources.Length); Check.Equal(400, frame.Self.Inventory.Length);
        var request = new HarnessModelRequest(Preset.SystemPrompt, [new("user", HarnessJson.Serialize(new { input = "无关输入", ruleset = "dnd2024", memory = new { } }))], HarnessTools.All, 4096);
        var projected = HarnessExecutionProtocol.Project(request, frame);
        Check.Equal(1, request.Messages.Length); Check.Equal(2, projected.Messages.Length);
        Check.Equal(400, HarnessExecutionProtocolTests.Frame(projected).GetProperty("self").GetProperty("inventory").GetArrayLength());
        var oversized = frame with { Self = frame.Self with { Features = [new string('文', 1_500_000)] } };
        try { HarnessExecutionProtocol.Project(request, oversized); throw new Exception("Expected context limit"); }
        catch (GameException e) { Check.Equal("harness_context_limit", e.Code); }
    }

    public static async Task AuthorizedReadsPrivacyAndVersionShapes()
    {
        var model = new Model((_, _) => throw new Exception("Read-only test must not call a model")); var dice = new SequenceDice();
        await using var h = await Host.Start(dice: dice, configure: Configure(model));
        var owner = await CreateWithIdentity(h, "OWNER_IDENTITY_PRIVATE", TestContent.Document with { SourceText = "AUTHORED_SOURCE_PRIVATE",
            InitialKnowledge = [new("private-self", "clue", "主持秘密", "HOST_STORY_PRIVATE", "harbor", "host")] });
        var guestBuild = FullCreationTests.Named("Lyra") with { Identity = new() { Name = "Lyra", Backstory = "GUEST_IDENTITY_PRIVATE" } };
        var guest = await h.Guest(owner, guestBuild);
        var game = h.App.Services.GetRequiredService<GameService>(); string id = owner.Snapshot.Id;
        // Two ready weapons are carried, but only one is active. The new selection
        // candidates are absent from every frozen execution-frame version.
        var equipped = await game.PlayCharacter(id, owner.AccessToken, new CharacterPlayRequest(Id(), guest.Snapshot.Version, "equip", "flail"), default);
        var version = equipped.Snapshot.Version;
        string path = Path.Combine(h.Root, "campaigns", id + ".sqlite"); var before = Bytes(path);
        var hostFrame = await game.ReadHarnessExecution(id, owner.AccessToken, PartyEngine.HostId, Id(), "无关输入", version, default);
        var guestFrame = await game.ReadHarnessExecution(id, guest.AccessToken, guest.Snapshot.Party!.SelfActorId, Id(), "无关输入", version, default);
        Check.Equal(owner.Snapshot.Character!.Id, hostFrame.Self!.Id); Check.Equal(guest.Snapshot.Character!.Id, guestFrame.Self!.Id);
        Check.Equal("flail", hostFrame.Self.ActiveWeaponId);
        Check.True(hostFrame.Self.Inventory.Single(i => i.Id == "greatsword").Equipped);
        Check.Equal("OWNER_IDENTITY_PRIVATE", hostFrame.Self.Identity!.Backstory); Check.Equal("GUEST_IDENTITY_PRIVATE", guestFrame.Self.Identity!.Backstory);
        string hostRaw = HarnessJson.Serialize(hostFrame), guestRaw = HarnessJson.Serialize(guestFrame);
        Check.True(!hostRaw.Contains("GUEST_IDENTITY_PRIVATE")); Check.True(!guestRaw.Contains("OWNER_IDENTITY_PRIVATE"));
        foreach (var text in new[] { hostRaw, guestRaw }) Check.True(!text.Contains("AUTHORED_SOURCE_PRIVATE") && !text.Contains(owner.AccessToken) && !text.Contains(guest.AccessToken));
        await Refused(() => game.ReadHarnessExecution(id, guest.AccessToken, PartyEngine.HostId, Id(), "", version, default), "unauthorized");
        await Refused(() => game.ReadHarnessExecution(id, owner.AccessToken, PartyEngine.HostId, Id(), "", version - 1, default), "stale_version");
        Check.True(before.SequenceEqual(Bytes(path))); Check.Equal(0, dice.Count); Check.Equal(0, model.Calls);
    }

    public static async Task RealPiFirstWriteAndActionRefresh()
    {
        var dice = new SequenceDice(4); string? initialId = null;
        var model = new Model((call, request) =>
        {
            var self = HarnessExecutionProtocolTests.Frame(request).GetProperty("self");
            Check.Equal(Preset.SystemPrompt, request.System);
            if (call == 1)
            {
                Check.True(!self.TryGetProperty("abilities", out _));
            }
            else
            {
                Check.Equal(6, self.GetProperty("abilities").GetArrayLength());             }
            // Only what the character is trained in: the rest is the ability's own modifier.
            Check.True(self.GetProperty("skills").GetArrayLength() is > 0 and < 18);
            Check.Equal(PartyEngine.HostId, self.GetProperty("actorId").GetString());
            initialId ??= self.GetProperty("id").GetString(); Check.Equal(initialId, self.GetProperty("id").GetString());
            Check.Equal(4, self.GetProperty("temporaryHitPoints").GetInt32());
            int wind = self.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("name").GetString() == RuleNames.Resource("Second Wind")).GetProperty("current").GetInt32();
            if (call == 1)
            {
                Check.Equal(1, self.GetProperty("hitPoints").GetInt32()); Check.Equal(2, wind);
                Check.True(!self.GetProperty("inventory").EnumerateArray().Any(i => i.GetProperty("name").GetString() == "本轮验证信物"));
                return Tool("world_record", new NarrativeHarnessArgs("取得本轮验证信物。", [], Items: [new("", "本轮验证信物", 3, new("current_scene", "harbor", "港口主人备有三个本轮验证信物，允许玩家取用。"))], Complete: false));
            }
            Check.Equal(3, self.GetProperty("inventory").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "本轮验证信物").GetProperty("quantity").GetInt32());
            if (call == 2)
            {
                Check.Equal(1, self.GetProperty("hitPoints").GetInt32()); Check.Equal(2, wind);
                return Tool("actions_propose", new { candidateId = HarnessExecutionProtocolTests.Choice(request, "Second Wind") });
            }
            Check.Equal(6, self.GetProperty("hitPoints").GetInt32()); Check.Equal(1, wind);
            return call == 3 ? Tool("ask_player", new { question = "还需要补充什么？" }) : Text("角色事实已刷新。");
        });
        var configure = Configure(model, extra: b =>
        { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h, HarnessItemSearchTests.WithEvidence("港口主人备有三个本轮验证信物，允许玩家取用。")); string id = owner.Snapshot.Id;
            var state = (await Post<ActionResponse>(h, id, "characters/adjust", new AdjustCharacterRequest(Id(), owner.Snapshot.Version, PartyEngine.HostId,
                "self projection fixture", "isolated test", [new("hp", "", 1), new("temporary-hp", "", 4)]))).Snapshot;
            var input = new HarnessInputRequest(Id(), state.Version, "拿取信物后回气 Second Wind，治疗我自己");
            var run = await Post<HarnessRunView>(h, id, "harness/runs", input); run = await Settled(h, id, run.Id, 3000);
            Check.Equal("waiting", run.Status); Check.Equal("player", run.Wait!.Kind); Check.Equal(3, model.Calls); Check.Equal(1, dice.Count);
            Check.Equal(6, (await h.Get(id))!.Character!.HitPoints);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), run.Version, "不需要了"));
            run = await Settled(h, id, run.Id, 3000); Check.Equal("completed", run.Status); Check.Equal(4, model.Calls);
            var stored = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            Check.True(stored.Steps.All(s => s.ToolName is not ("context_read" or "actions_list")));
            // Every model call was shown the character as they were then.
            var shown = model.Requests.Select(r => JsonNode.Parse(r.Messages.Last().Content)!["self"]!).ToArray();
            int Wind(JsonNode self) => (int)self["resources"]!.AsArray().Single(r => (string?)r!["name"] == RuleNames.Resource("Second Wind"))!["current"]!;
            Check.Equal(4, shown.Length); Check.Equal(1, (int)shown[0]["hitPoints"]!); Check.Equal(6, (int)shown[2]["hitPoints"]!);
            Check.Equal(2, Wind(shown[0])); Check.Equal(1, Wind(shown[3]));
            string saved = HarnessJson.Serialize(stored);
            Check.True((await Post<HarnessRunView>(h, id, "harness/runs", input)).Replayed);
            Check.Equal(saved, HarnessJson.Serialize(h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!));
            Check.Equal(4, model.Calls); Check.Equal(1, dice.Count);
        }
        finally { await h.DisposeAsync(); }
    }

    public static async Task MalformedSelfPreservesRunAndRejectsVersionMixing()
    {
        var model = new Model((_, _) => Text("self fixture completed"));
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        var run = await Start(h, owner.Snapshot); run = await Settled(h, owner.Snapshot.Id, run.Id); Check.Equal("completed", run.Status);
        var store = h.App.Services.GetRequiredService<HarnessRunStore>();
        string path = Directory.GetFiles(Path.Combine(h.Root, "harness"), run.Id + ".json", SearchOption.AllDirectories).Single();
        string original = File.ReadAllText(path);
        foreach (var damage in new Action<JsonNode>[]
        {
            root => root["steps"]![0]!["executionFrame"]!.AsObject().Remove("self"),
            root => root["steps"]![0]!["executionFrame"]!["self"] = null,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["actorId"] = "other-seat",
            root => root["steps"]![0]!["executionFrame"]!["self"]!["id"] = "bad-id",
            root => root["steps"]![0]!["executionFrame"]!["self"]!["abilities"] = null,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["abilities"]![0]!["modifier"] = 999,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["skills"] = new JsonArray(),
            root => root["steps"]![0]!["executionFrame"]!["self"]!["resources"]![0]!["current"] = 999,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["proficiencies"]!["tools"] = null,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["activeWeaponId"] = "not-carried",
            root => root["steps"]![0]!["executionFrame"]!["self"]!["build"] = new JsonObject(),
            root => root["steps"]![0]!["executionFrame"]!["self"]!.AsObject().Remove("wearables"),
            root => root["steps"]![0]!["executionFrame"]!["self"]!["wearables"]!["attunementLimit"] = 0,
            root => root["steps"]![0]!["executionFrame"]!["self"]!["equipmentStatus"]!["armor"] = "",
            root => root["steps"]![0]!["executionFrame"]!["contract"] = 19,
            root => root["toolContractVersion"] = HarnessTools.CurrentVersion + 1
        })
        {
            var data = JsonNode.Parse(original)!; damage(data); File.WriteAllText(path, data.ToJsonString()); var corrupt = Bytes(path);
            Check.Throws<GameException>(() => store.Read(owner.Snapshot.Id, PartyEngine.HostId, run.Id));
            Check.True(corrupt.SequenceEqual(Bytes(path))); Check.Equal(1, model.Calls);
        }
        File.WriteAllText(path, original); Check.True(store.Read(owner.Snapshot.Id, PartyEngine.HostId, run.Id)!.Steps[0].ExecutionFrame!.Self is not null);
    }
}
