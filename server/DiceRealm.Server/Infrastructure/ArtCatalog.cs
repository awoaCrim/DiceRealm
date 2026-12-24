using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Infrastructure;

public sealed record ArtJob(string Id, string LeaseId, ImageGenerationRequest Request);

// Pictures shared by every room running the same module: one record per identity, PNGs content-addressed.
// A record is created when players reach or near what it shows; the worker paints it in the background
// and nothing waits for it. A failed or interrupted picture is not sent again for the same identity.
// Scene backdrops and NPC portraits are two catalogs of this kind, each in its own folders and size.
public abstract class ArtCatalog
{
    private readonly object gate = new();
    private readonly string records, images, missing;
    private readonly int width, height;
    private readonly IMapImageGenerator generator;
    private readonly Dictionary<string, SavedArt> arts = new(StringComparer.Ordinal);
    private sealed record SavedArt
    {
        public int SchemaVersion { get; init; } = 1;
        public string Id { get; init; } = "";
        public string CampaignId { get; init; } = "";
        public string Prompt { get; init; } = "";
        public string Status { get; init; } = "pending";
        public string LeaseId { get; init; } = "";
        public string ContentHash { get; init; } = "";
        public int Width { get; init; }
        public int Height { get; init; }
        public string Error { get; init; } = "";
    }

    protected ArtCatalog(DataDirectory directory, IMapImageGenerator generator, string folder, int width, int height, string missing)
    {
        this.generator = generator; this.width = width; this.height = height; this.missing = missing;
        records = Path.Combine(directory.Root, folder);
        images = Path.Combine(directory.Root, folder + "-images");
        Directory.CreateDirectory(records);
        Directory.CreateDirectory(images);
        foreach (var path in Directory.EnumerateFiles(records, "*.json"))
        {
            var saved = JsonFiles.Read<SavedArt>(path);
            Validate(saved);
            if (Path.GetFileNameWithoutExtension(path) != saved.Id || !arts.TryAdd(saved.Id, saved))
                throw new InvalidDataException("Invalid art identity.");
            // The request may already have been accepted and billed: never resend it.
            if (saved.Status == "generating") Save(saved with { Status = "unknown", LeaseId = "", Error = "art_interrupted" });
        }
    }

    private static void Validate(SavedArt saved)
    {
        if (saved.SchemaVersion != 1 || !JsonFiles.IsHash(saved.Id) || !Guid.TryParseExact(saved.CampaignId, "D", out _) ||
            string.IsNullOrWhiteSpace(saved.Prompt) || saved.Prompt.Length > 16000 ||
            saved.Status is not ("pending" or "generating" or "ready" or "failed" or "unknown") ||
            (saved.Status == "generating") != (saved.LeaseId.Length > 0) ||
            saved.Status == "ready" && (!JsonFiles.IsHash(saved.ContentHash) || saved.Width is < 1 or > 4096 || saved.Height is < 1 or > 4096) ||
            saved.Status is "failed" or "unknown" && string.IsNullOrEmpty(saved.Error))
            throw new InvalidDataException("Invalid art record; original file retained.");
    }
    private void Save(SavedArt saved)
    {
        Validate(saved);
        JsonFiles.Write(Path.Combine(records, saved.Id + ".json"), saved);
        arts[saved.Id] = saved;
        CampaignChanges.Signal(saved.CampaignId);
    }
    private string ImagePath(string hash) => Path.Combine(images, hash + ".png");

    // Queues the pictures that have no record yet. Without an image provider nothing is recorded,
    // so configuring one later paints them.
    public void Ensure(string campaignId, IEnumerable<ArtSpecification> specifications)
    {
        if (!generator.Enabled) return;
        lock (gate)
            foreach (var art in specifications)
                if (!arts.ContainsKey(art.Id))
                    Save(new SavedArt { Id = art.Id, CampaignId = campaignId, Prompt = art.Prompt });
    }

    public ArtView? View(ArtSpecification art)
    {
        lock (gate)
            return arts.TryGetValue(art.Id, out var saved) && saved.Status == "ready" && File.Exists(ImagePath(saved.ContentHash))
                ? new(saved.Id, saved.ContentHash, saved.Width, saved.Height)
                : null;
    }

    public string Image(string id, string contentHash)
    {
        lock (gate)
            return arts.TryGetValue(id, out var saved) && saved.Status == "ready" && saved.ContentHash == contentHash && File.Exists(ImagePath(contentHash))
                ? ImagePath(contentHash)
                : throw new GameException(missing, "图片尚未就绪。", 404);
    }

    public ArtJob? Claim()
    {
        lock (gate)
        {
            foreach (var pending in arts.Values.Where(a => a.Status == "pending").ToArray())
            {
                if (!generator.Enabled) return null;
                var saved = pending with { Status = "generating", LeaseId = Guid.NewGuid().ToString() };
                Save(saved); // Persist the possible dispatch before the provider boundary.
                return new(saved.Id, saved.LeaseId, new(saved.CampaignId, generator.CacheIdentity, saved.Prompt, width, height));
            }
            return null;
        }
    }
    private bool Owns(ArtJob job, out SavedArt saved) =>
        arts.TryGetValue(job.Id, out saved!) && saved.Status == "generating" && saved.LeaseId == job.LeaseId;

    public void Complete(ArtJob job, byte[] png)
    {
        PngGuard.Validate(png);
        var (width, height) = PngGuard.Dimensions(png);
        lock (gate)
        {
            if (!Owns(job, out var saved)) return;
            string hash = JsonFiles.Hash(png);
            JsonFiles.WriteBytes(ImagePath(hash), png);
            Save(saved with { Status = "ready", ContentHash = hash, Width = width, Height = height, LeaseId = "", Error = "" });
        }
    }
    public void Fail(ArtJob job, string error, bool unknown = false)
    {
        lock (gate)
            if (Owns(job, out var saved)) Save(saved with { Status = unknown ? "unknown" : "failed", LeaseId = "", Error = error });
    }
}

public sealed class SceneArtCatalog(DataDirectory directory, IMapImageGenerator generator)
    : ArtCatalog(directory, generator, "scene-art", SceneArt.Width, SceneArt.Height, "scene_art_unavailable");
public sealed class NpcPortraitCatalog(DataDirectory directory, IMapImageGenerator generator)
    : ArtCatalog(directory, generator, "npc-portraits", NpcPortraits.Size, NpcPortraits.Size, "npc_portrait_unavailable");
