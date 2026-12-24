namespace DiceRealm.Server.Domain;

// A missing persisted review is a legacy permission, never evidence of a human review.
public sealed record CharacterReview(int Revision, string Status, string Submission = "", string Reason = "",
    string ReviewedBy = "", DateTimeOffset? ReviewedAt = null, string Source = "submission");

public static class CharacterReviews
{
    public static CharacterReview View(CharacterReview? review) => review ?? new(0, "approved", Source: "legacy");
    public static bool Approved(CharacterReview? review) => review is null || review.Status == "approved";
    public static bool CanAct(Campaign c) => PartyEngine.HasCharacter(c) && Approved(PartyEngine.IsHost(c) ? c.HostReview : c.PartyMembers.Single(m => m.Id == c.ActingActorId).Review);
    public static void RequireApproved(Campaign c)
    {
        PartyEngine.RequireCharacter(c);
        if (!CanAct(c)) throw new GameException("character_review_required", "角色尚未通过 DM 审核。请阅读审核意见，退回后可补充说明并重新提交。", 403);
    }
}
