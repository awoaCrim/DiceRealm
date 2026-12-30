namespace DiceRealm.Server.Domain;

// Only CampaignStore persists these credentials; public views never serialize RoomSettings.
public sealed record RoomSettings(string Number, bool Enabled, string Salt, string PasswordHash);
public sealed record RoomJoinReceipt(string RequestId, string Fingerprint);
public sealed record RoomView(string RoomNumber, bool Enabled, int Version, string Difficulty, bool Odds);
public sealed record SetDifficultyRequest(string RequestId, int ExpectedVersion, string Difficulty);
// Odds: whether players see the exact chance to hit while aiming.
public sealed record SetOddsRequest(string RequestId, int ExpectedVersion, bool Odds);
public sealed record ConfigureRoomRequest(string RequestId, int ExpectedVersion, bool Enabled, string Password = "");
// Portrait: whether the character's picture is drawn after it takes its seat (the builder's 生成我的角色像).
public sealed record JoinRoomRequest(string RoomNumber, string Password, string RequestId, CharacterBuild? Build, bool Portrait = true);
public sealed record JoinedRoom(CampaignSnapshot Snapshot);
public sealed record RoomCheckRequest(string RoomNumber, string Password);
// The room a player can enter: campaignId when the account already holds a seat there, otherwise null (build a character).
public sealed record RoomCheck(string? CampaignId);
