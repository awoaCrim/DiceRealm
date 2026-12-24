using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Api;

public static class AiSettingsEndpoints
{
    public static void MapAiSettings(this RouteGroupBuilder api)
    {
        api.MapPost("/operator/ai-settings/test", async (HttpContext context, AiConfigurationStore settings, AiConnectionTester tester) =>
        {
            Authorize(context);
            var request = await ContentEndpoints.Read<AiProbeRequest>(context, 2048);
            return await tester.Test(request);
        });
        api.MapGet("/operator/ai-settings/tests/{requestId}", (string requestId, HttpContext context, AiConfigurationStore settings) =>
        {
            Authorize(context);
            return settings.ReadProbe(requestId);
        });
        api.MapGet("/operator/ai-settings", (HttpContext context, AiConfigurationStore settings) =>
        {
            Authorize(context);
            return settings.Read();
        });
        api.MapPost("/operator/ai-settings", async (HttpContext context, AiConfigurationStore settings) =>
        {
            Authorize(context);
            var request = await ContentEndpoints.Read<AiSettingsEdit>(context, 32768);
            return settings.Save(request);
        });
    }
    // The admin's signed-in session, from wherever they are, like every other admin route.
    private static void Authorize(HttpContext context) =>
        context.RequestServices.GetRequiredService<AccountStore>().RequireAdmin(AccountEndpoints.Token(context));
}
