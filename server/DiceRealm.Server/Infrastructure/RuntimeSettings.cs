namespace DiceRealm.Server.Infrastructure;

// Every number the running service reads while it works: how long to wait, how often to try again, how many calls.
// The environment gives the first value, the admin's AI settings page the one in force; readers ask at the time of use.
// Addresses, directories and executables belong to the deployment and are not here.
public sealed record RuntimeSetting(string Key, int Default, int Minimum, int Maximum, bool Flag = false);
public sealed record RuntimeSettingView(string Key, int Value, int Minimum, int Maximum, bool Flag);

public static class RuntimeSettings
{
    public static readonly RuntimeSetting[] All =
    [
        new("Harness:TimeoutSeconds", 750, 1, 1800), new("Harness:MaxModelCalls", 16, 1, 16), new("Harness:MaxToolCalls", 32, 1, 32),
        new("HarnessAi:AttemptTimeoutSeconds", 180, 1, 600), new("HarnessAi:FirstAnswerSeconds", 100, 1, 600), new("HarnessAi:SilenceSeconds", 45, 1, 600),
        new("HarnessAi:RetryCount", 3, 0, 10), new("HarnessAi:RetryInitialDelayMilliseconds", 1000, 1, 60000),
        new("HarnessAi:IncludeThoughts", 1, 0, 1, true),
        new("TextAi:TimeoutSeconds", 8, 1, 45), new("TextAi:RetellingTimeoutSeconds", 180, 1, 750),
        new("PreparationAi:TimeoutSeconds", 120, 5, 300), new("ImageAi:TimeoutSeconds", 180, 15, 300),
        // -1 is no limit, 0 stops the calls.
        new("ProviderLimits:TextDaily", -1, -1, 1000000), new("ProviderLimits:TextCampaignDaily", -1, -1, 1000000), new("ProviderLimits:TextTotal", -1, -1, 1000000),
        new("ProviderLimits:ImageDaily", -1, -1, 1000000), new("ProviderLimits:ImageCampaignDaily", -1, -1, 1000000), new("ProviderLimits:ImageTotal", -1, -1, 1000000)
    ];
    private static readonly Dictionary<string, RuntimeSetting> Known = All.ToDictionary(s => s.Key);

    public static bool Accepts(string key, int value) => Known.TryGetValue(key, out var setting) && value >= setting.Minimum && value <= setting.Maximum;
    // A value out of range stops the caller: a limit nobody meant must not be guessed at.
    public static int Read(IConfiguration configuration, string key)
    {
        var setting = Known[key];
        int value = setting.Flag ? configuration.GetValue(key, setting.Default == 1) ? 1 : 0 : configuration.GetValue(key, setting.Default);
        return Accepts(key, value) ? value : throw new InvalidOperationException($"{key} must be in {setting.Minimum}..{setting.Maximum}.");
    }
    public static TimeSpan Seconds(IConfiguration configuration, string key) => TimeSpan.FromSeconds(Read(configuration, key));
}

// The last configuration source: what the admin saved stands over the environment, from the moment it is saved.
public sealed class RuntimeOverlay : ConfigurationProvider, IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => this;
    internal void Apply(IReadOnlyDictionary<string, int> values) => Data = RuntimeSettings.All.Where(s => values.ContainsKey(s.Key))
        .ToDictionary(s => s.Key, s => s.Flag ? values[s.Key] == 1 ? "true" : "false" : (string?)values[s.Key].ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);
}
