using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Infrastructure;

public sealed partial class HarnessRunStore
{
    private IEnumerable<(string Path, HarnessRun Run)> CampaignFiles(string campaign, string? folder = null)
    {
        string root = folder ?? Path.Combine(directory.Root, "harness", JsonFiles.CampaignId(campaign));
        if (!Directory.Exists(root)) yield break;
        foreach (string file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            var run = JsonFiles.Read<HarnessRun>(file);
            Validate(run, campaign, run.ActorId, Path.GetFileNameWithoutExtension(file));
            if (run.TimelineId is not null && !Guid.TryParseExact(run.TimelineId, "D", out _)) throw HarnessJson.Conflict("harness_corrupt_run");
            string seat = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (seat != JsonFiles.Hash(run.ActorId)) throw HarnessJson.Conflict("harness_corrupt_run");
            yield return (file, run);
        }
    }
    internal void RequireReadable(string campaign)
    {
        lock (gate) foreach (var _ in CampaignFiles(campaign)) { }
    }
    // A loaded game goes on from where it was saved: an input that was waiting then is waiting now, and its next step is
    // asked for anew, whatever an abandoned branch had already been told.
    internal void PrepareGameRestore(string campaign, string folder, string timeline)
    {
        lock (gate)
            foreach (var (path, run) in CampaignFiles(campaign, folder).ToArray())
            {
                run.TimelineId = timeline;
                Validate(run, campaign, run.ActorId, run.Id);
                JsonFiles.Write(path, run);
            }
    }
    internal void ReindexCampaign(string campaign)
    {
        lock (gate)
        {
            history.ForgetCampaign(campaign);
            unindexedSeats.RemoveWhere(seat => seat.StartsWith(campaign + "/", StringComparison.Ordinal));
            foreach (var (_, run) in CampaignFiles(campaign)) history.Add(run);
        }
    }
}
