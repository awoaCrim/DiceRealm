using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record HarnessTokenArgs(string EntityId);
// One id says who it is; the server knows whether that is a party member, a piece already in play, a person or a foe.
// Without an id it is something new, and then it needs a name.
public sealed record HarnessSpawnArgs(string MapId, HarnessSpawn[] Spawns);
public sealed record HarnessSpawn(double X, double Y, string Id = "", string Name = "", string Summary = "", string IconKey = "", string Kind = "creature");
public sealed record HarnessMoveArgs(string MapId, string EntityId, BoardPoint Destination, BoardPoint[]? Path = null, bool Snap = false);
public sealed record HarnessUpdateArgs(string MapId, string EntityId, BoardAppearance Appearance);
public sealed record HarnessRemoveArgs(string MapId, string EntityId);
