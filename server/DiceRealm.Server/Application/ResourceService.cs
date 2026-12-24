using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record ResourceStatus(ProviderUsage[] Usage,
    string Policy = "用量记录发出前登记的供应商请求次数，不是金额。失败与手动重试计数；缓存命中和离线模式不计数。地图、头像与场景插图共用此账本；失败不会自动补发。",
    ProviderTokenUsage? Tokens = null);

public sealed partial class GameService
{
    public Task<ResourceStatus> Resources(string id, string token, CancellationToken ct) =>
        store.Access(id, token, false, c => Task.FromResult(BuildResources(c)), ct);
    private ResourceStatus BuildResources(Campaign c) => new(
        [budget.Read("text", c.Id, !c.OfflineTrial && (interpreter is OpenAiText || narrator is OpenAiText || interpreter is ConfiguredText { AnyEnabled: true })), budget.Read("image", c.Id, !c.OfflineTrial && imageGenerator.Enabled)], Tokens: budget.ReadTokens(c.Id));
}
