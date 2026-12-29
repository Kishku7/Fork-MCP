using System;
using System.Collections.Generic;
using System.Linq;
using Fork.Logic.Players;

int failures = 0;

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
    if (!ok) failures++;
}

PlayerConnectionTracker Feed(params string[] lines)
{
    PlayerConnectionTracker tracker = new();
    foreach (string line in lines) tracker.Process(line);
    return tracker;
}

// Lines below are copied from Server2019 logs; client IP addresses replaced with 192.0.2.x.

// Minecraft 26.4, Fabric (Kishcraft-Main, 2026-12-28): the reported bug.
string[] joins264 =
{
    "[13:09:10] [Server thread/INFO]: Kishku7[/192.0.2.101:50520] logged in with entity id 364 at (3913.848062442468, 71.0, 8921.769715536238)",
    "[13:09:10] [Server thread/INFO]: System chat: Kishku7 joined the game",
    "[13:12:19] [Server thread/INFO]: SentinelKish[/192.0.2.102:37344] logged in with entity id 1688 at (-4858.5, 90.0, 804.5)",
    "[13:12:19] [Server thread/INFO]: System chat: SentinelKish joined the game"
};
PlayerConnectionTracker main = Feed(joins264);
Check(main.IsOnline("Kishku7") && main.IsOnline("SentinelKish"), "26.4 joins mark players online");

main.Process("[13:22:32] [Server thread/INFO]: System chat: SentinelKish is sleeping, 2 of 1 required.");
Check(main.IsOnline("SentinelKish"), "26.4 other system chat changes nothing");

main.Process("[15:43:30] [Server thread/INFO]: System chat: SentinelKish left the game");
Check(!main.IsOnline("SentinelKish"), "26.4 'System chat: X left the game' marks offline");
Check(main.IsOnline("Kishku7"), "26.4 the other player stays online");

main = Feed(joins264);
main.Process("[14:40:55] [Server thread/INFO]: Kishku7 lost connection: Disconnected");
Check(!main.IsOnline("Kishku7"), "26.4 'lost connection' alone marks offline");

// Each join and leave is two log lines but must raise one event.
PlayerConnectionTracker events = new();
string[] session =
{
    joins264[2], joins264[3],
    "[15:43:30] [Server thread/INFO]: SentinelKish lost connection: Disconnected",
    "[15:43:30] [Server thread/INFO]: System chat: SentinelKish left the game"
};
var transitions = session.SelectMany(events.Process).Where(c => c.IsTransition).Select(c => c.IsOnline);
Check(transitions.SequenceEqual(new[] { true, false }), "one join event and one leave event per session");

// Minecraft 1.21.11 (MC1.21.11-Archive-20260729): no "System chat:".
PlayerConnectionTracker old = Feed(
    "[11:51:23] [Server thread/INFO]: Kishku7[/192.0.2.101:58187] logged in with entity id 17 at (-232.67579022965592, 138.2093750976855, 40.22822921541161)",
    "[11:51:23] [Server thread/INFO]: Kishku7 joined the game");
Check(old.IsOnline("Kishku7"), "1.21 join marks online");
old.Process("[11:55:37] [Server thread/INFO]: Kishku7 left the game");
Check(!old.IsOnline("Kishku7"), "1.21 'X left the game' marks offline");

// Reply to the "list" command replaces the whole set (26.4 empty reply is a real line).
PlayerConnectionTracker listed = Feed(joins264);
listed.Process("[13:01:57] [Server thread/INFO]: System chat: There are 0 of a max of 20 players online: ");
Check(!listed.IsOnline("Kishku7") && !listed.IsOnline("SentinelKish"), "empty list reply clears everyone");
listed.Process("[13:01:57] [Server thread/INFO]: There are 2 of a max of 20 players online: Kishku7, SentinelKish");
Check(listed.IsOnline("Kishku7") && listed.IsOnline("SentinelKish"), "list reply sets the named players online");

// Other server types (constructed from their log formats, not captured).
Check(!Feed("[12:00:00 INFO]: Steve joined the game", "[12:01:00 INFO]: Steve left the game").IsOnline("Steve"),
    "Paper/Purpur prefix");
Check(Feed("[28Dec2026 12:00:00.000] [Server thread/INFO] [minecraft/MinecraftServer]: Steve joined the game")
    .IsOnline("Steve"), "Forge/NeoForge prefix");

// Chat must not be able to imitate a server message.
PlayerConnectionTracker spoof = Feed(joins264);
spoof.Process("[13:23:00] [Server thread/INFO]: <Kishku7> SentinelKish left the game");
spoof.Process("[13:23:01] [Server thread/INFO]: <Kishku7> [13:23:01] [Server thread/INFO]: SentinelKish left the game");
Check(spoof.IsOnline("SentinelKish"), "chat text cannot mark a player offline");

listed.Clear();
Check(!listed.IsOnline("Kishku7"), "Clear (server exit) marks everyone offline");

// Player names. UUIDs and names are the pairs in Kishcraft-Main's usercache.json (offline mode).
const string sentinel = "0cf2fafc35e93d0cbf3c52ab25b7f31f";
const string kish = "4bd1103d1d73307299e718e4e7129714";
var cache = new Dictionary<string, string> { [sentinel] = "SentinelKish", [kish] = "Kishku7" };
var none = new Dictionary<string, string>();

Check(PlayerNames.OfflineUuid("SentinelKish") == sentinel && PlayerNames.OfflineUuid("Kishku7") == kish,
    "offline UUIDs match the server's");
// players.json had Name == Uid for both.
Check(PlayerNames.Resolve(sentinel, sentinel, cache, Array.Empty<string>()) == "SentinelKish",
    "saved UUID-as-name is replaced from usercache");
Check(PlayerNames.Resolve(kish, kish, none, new[] { sentinel, "Kishku7", "SentinelKish" }) == "Kishku7",
    "without usercache, a known name that hashes to the UUID is used");
Check(PlayerNames.Resolve(sentinel, "SentinelKish", none, Array.Empty<string>()) == "SentinelKish",
    "a good saved name is kept");
Check(PlayerNames.Resolve(sentinel, sentinel, none, new[] { "Kishku7" }) == null,
    "no guess when nothing matches");
Check(PlayerNames.IsOfflineUuid(sentinel) && !PlayerNames.IsOfflineUuid("75571f4fec5947bdbcc793d1d14bdb34"),
    "offline and Mojang UUIDs are told apart");

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;
