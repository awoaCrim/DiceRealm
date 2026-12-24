using DiceRealm.Server.Api;

if (RuntimeCommands.Execute(args, Console.Out, Console.Error) is int result) return result;
var app = DiceRealmHost.Build(args, builder =>
{
    // The AI host runs unless explicitly switched off; its entry is found next to the server or in the repo.
    builder.Configuration["Harness:Enabled"] ??= "true";
    builder.Configuration["Harness:AgentHostPath"] ??= Find(Path.Combine("agent-host", "dist", "main.js"), File.Exists);
    builder.Configuration["Art:Directory"] ??= Find(Path.Combine("local-art", "ui", "BG3"), Directory.Exists);
});
await app.RunAsync();
return 0;

static string? Find(string relative, Func<string, bool> exists)
{
    foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
    return null;
}
