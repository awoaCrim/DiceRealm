using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    public Task<RoomView> GetRoom(string id, string token, CancellationToken ct) => store.Access(id, token, false, c =>
    {
        PartyEngine.RequireHost(c);
        return Task.FromResult(new RoomView(c.Room?.Number ?? "", c.Room?.Enabled ?? false, c.Version, Difficulty.Of(c), !c.HidesOdds));
    }, ct);

    public Task<ActionResponse> SetDifficulty(string id, string token, SetDifficultyRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.difficulty", request, c => Difficulty.Set(c, request.Difficulty), ct, hostOnly: true);

    public Task<ActionResponse> SetOdds(string id, string token, SetOddsRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.odds", request, c =>
        {
            c.HidesOdds = !request.Odds;
            return new("resolved", "party.odds", request.Odds ? "瞄准时显示命中率。" : "瞄准时不再显示命中率。", null, []);
        }, ct, hostOnly: true);

    public Task<ActionResponse> ConfigureRoom(string id, string token, ConfigureRoomRequest request, CancellationToken ct)
    {
        // Fingerprint only after authorization. Account sessions rotate, so use the
        // persistent account/campaign secret; legacy capabilities keep their old bytes.
        return HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.room", request, c =>
        {
            if (request.Enabled)
            {
                RequireActive(c);
                RoomCredentials.ValidatePassword(request.Password);
                c.Room = RoomCredentials.Create(store.ReserveRoom(c), request.Password);
            }
            else
            {
                if (request.Password != "") throw new GameException("invalid_input", "关闭加入时不应提交新密码。", 400);
                if (c.Room is { } room) c.Room = room with { Enabled = false };
            }
            return new("resolved", "party.room", request.Enabled ? "房间加入已开启，队员可使用房间号和共享密码加入。" : "已关闭新成员加入；已有席位不受影响。", null, []);
        }, ct, allowArchived: true, hostOnly: true, authorizedFingerprint: c =>
        {
            var fingerprintInput = new { request.RequestId, request.ExpectedVersion, request.Enabled,
                passwordProof = Convert.ToHexStringLower(HMACSHA256.HashData(c.AccountRoomFingerprintKey ?? Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(request.Password ?? ""))) };
            return JsonFiles.Hash("party.room:" + JsonSerializer.Serialize(fingerprintInput, JsonFiles.Options));
        });
    }

    // Before a player builds a character: the room number and password are right and a seat is free,
    // or the account already sits there and goes straight in. Nothing is written.
    public async Task<RoomCheck> CheckRoom(AccountUser user, RoomCheckRequest request, CancellationToken ct)
    {
        if (user.IsAdmin) throw new GameException("forbidden", "主持的登录不能入座，请从玩家页登录后加入。", 403);
        if (!RoomCredentials.ValidNumber(request.RoomNumber)) throw RoomCredentials.Denied();
        RoomCredentials.ValidatePassword(request.Password);
        return await store.AccessRoom(new(request.RoomNumber, request.Password, "", null), user.Id, c =>
        {
            if (c.ActingActorId.Length > 0) return Task.FromResult(new RoomCheck(c.Id));
            RequireSeat(c);
            SeatPresence.Making(c.Id, user.Id);
            return Task.FromResult(new RoomCheck(null));
        }, ct, write: false);
    }
    private static void RequireSeat(Campaign c)
    {
        RequireActive(c);
        // Why a seat cannot be taken now, in the words of the table, and what to do next.
        int taken = c.PartyMembers.Count(m => !m.Revoked) + (c.HostOnlySeat ? 0 : 1);
        if (taken >= PartyEngine.Seats)
            throw new GameException("party_unavailable", $"房间已满（{taken}/{PartyEngine.Seats}）。请房主腾出一个席位，或换一个房间。", 409);
        if (CombatEngine.InCombat(c))
            throw new GameException("party_unavailable", "队伍正在战斗。等这场战斗结束后再加入，到时直接再点一次加入。", 409);
        if (!PartyEngine.Ready(c))
            throw new GameException("party_unavailable", "有队友倒地了。等他们站起来或被救下后再加入。", 409);
        if (c.PendingRolls.Any(r => r.Status == "pending"))
            throw new GameException("party_unavailable", "队友正在掷骰。等这一步结束（通常不到一分钟）后再加入。", 409);
    }

    // A player account joins with a complete build and is admitted at once; a lost answer is retried with the same request.
    public async Task<JoinedRoom> JoinRoom(AccountUser user, string accountToken, JoinRoomRequest request, CancellationToken ct)
    {
        // First-time connections cannot know the timeline; current room credentials remain authoritative.
        using var admission = CampaignTimeline.Bind(null, mutation: true, control: true);
        RequestId(request.RequestId);
        if (user.IsAdmin) throw new GameException("forbidden", "主持的登录不能入座，请从玩家页登录后加入。", 403);
        if (!RoomCredentials.ValidNumber(request.RoomNumber)) throw RoomCredentials.Denied();
        RoomCredentials.ValidatePassword(request.Password);
        request = request with { RequestId = Guid.Parse(request.RequestId).ToString() };
        PortraitRegistration? portrait = null;
        var joined = await store.AccessRoom(request, user.Id, c =>
        {
            string fingerprint = JsonFiles.Hash(JsonSerializer.Serialize(request, JsonFiles.Options));
            if (c.ActingActorId.Length > 0)
            {
                var seat = c.PartyMembers.Single(m => m.Id == c.ActingActorId);
                if (seat.RoomJoin?.RequestId != request.RequestId) throw new GameException("already_joined", "你已经在这个房间里了。", 409);
                if (seat.RoomJoin.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份加入请求。", 409);
                portrait = CapturePortraitRegistration(c);
                return Task.FromResult(new JoinedRoom(Snapshot(c)));
            }
            RequireSeat(c);
            string name = Text(request.Build?.Identity?.Name ?? "", 40, "characterName");
            var character = CharacterEngine.CreateComplete(name, CharacterEngine.Fighter, null, request.Build);
            var member = new PartyMember
            {
                Id = Guid.NewGuid().ToString(), TokenHash = "", UserId = user.Id, Character = character,
                Review = new(1, "approved", ReviewedAt: DateTimeOffset.UtcNow, Source: "room_join"), RoomJoin = new(request.RequestId, fingerprint)
            };
            c.PartyMembers.Add(member); c.ActingActorId = member.Id; c.Version++;
            portrait = CapturePortraitRegistration(c);
            var resolution = new Resolution("resolved", "party.join", name + " 加入了队伍。", null, ["member:" + member.Id]);
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, resolution.Kind, resolution.Summary, "", "system", DateTimeOffset.UtcNow, resolution, member.Id));
            return Task.FromResult(new JoinedRoom(Snapshot(c)));
        }, ct);
        SeatPresence.Made(joined.Snapshot.Id, user.Id);
        // Whoever has just come in is at the table before their page reads it.
        if (joined.Snapshot.Party?.SelfActorId is { } seated) SeatPresence.Saw(joined.Snapshot.Id, seated);
        return new(request.Portrait ? await FinishPortraitRegistration(joined.Snapshot, portrait, accountToken) : joined.Snapshot);
    }
}
