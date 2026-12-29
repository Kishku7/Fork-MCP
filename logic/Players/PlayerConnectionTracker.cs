using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Fork.Logic.Players;

/// <summary>One player whose online state was reported by a console line.</summary>
/// <param name="Name">Player name as printed by the server.</param>
/// <param name="IsOnline">State the line reported.</param>
/// <param name="IsTransition">True when a join or leave actually flipped the state (raise an event once).</param>
public readonly record struct PlayerChange(string Name, bool IsOnline, bool IsTransition);

/// <summary>
///     Turns server console lines into who is online. No UI dependencies, so it can be tested with real log lines.
///     Lines must be fed in the order the server wrote them.
/// </summary>
public class PlayerConnectionTracker
{
    // "[12:00:00] [Server thread/INFO]: "                              Vanilla, Fabric, Spigot
    // "[12:00:00] [Server thread/INFO] [minecraft/MinecraftServer]: "  Forge, NeoForge
    // "[12:00:00 INFO]: "                                              Paper, Purpur
    // Anchored at the start so that chat text cannot imitate a server message.
    private const string Prefix =
        @"^(?:\[[0-9:]+ INFO\]|\[[^\]]+\] \[Server thread/INFO\](?: \[[^\]]*\])?): ";

    // Minecraft 26.x writes broadcasts as "System chat: <name> left the game"; older versions omit it.
    private const string Broadcast = Prefix + @"(?:System chat: )?";

    private const string Name = @"(?<name>[0-9A-Za-z_]+)";

    private static readonly Regex[] JoinPatterns =
    {
        new(Broadcast + Name + @"(?: \(formerly known as [0-9A-Za-z_]+\))? joined the game$"),
        new(Prefix + Name + @"\[[^\]]*\] logged in with entity id [0-9]+ at ")
    };

    private static readonly Regex[] LeavePatterns =
    {
        new(Broadcast + Name + @" left the game$"),
        // Written on every disconnect, whatever the broadcast looks like.
        new(Prefix + Name + @" lost connection: ")
    };

    private static readonly Regex ListReply =
        new(Broadcast + @"There (?:are|is) [0-9]+ of a max(?: of)? [0-9]+ players? online:(?<names>.*)$");

    private readonly object _sync = new();
    private readonly HashSet<string> _online = new(StringComparer.OrdinalIgnoreCase);

    public bool IsOnline(string name)
    {
        lock (_sync)
        {
            return name != null && _online.Contains(name);
        }
    }

    /// <summary>Forget everyone, for when the server process has ended.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _online.Clear();
        }
    }

    /// <summary>
    ///     Apply one console line. Returns the players it says something about; empty for every other line.
    ///     A reply to the "list" command replaces the whole online set.
    /// </summary>
    public IReadOnlyList<PlayerChange> Process(string line)
    {
        if (string.IsNullOrEmpty(line)) return Array.Empty<PlayerChange>();
        line = line.TrimEnd();

        foreach (Regex pattern in JoinPatterns)
        {
            Match match = pattern.Match(line);
            if (match.Success) return Set(match.Groups["name"].Value, true);
        }

        foreach (Regex pattern in LeavePatterns)
        {
            Match match = pattern.Match(line);
            if (match.Success) return Set(match.Groups["name"].Value, false);
        }

        Match list = ListReply.Match(line);
        return list.Success ? Replace(list.Groups["names"].Value) : Array.Empty<PlayerChange>();
    }

    private PlayerChange[] Set(string name, bool online)
    {
        lock (_sync)
        {
            bool flipped = online ? _online.Add(name) : _online.Remove(name);
            return new[] { new PlayerChange(name, online, flipped) };
        }
    }

    private PlayerChange[] Replace(string nameList)
    {
        string[] names = nameList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lock (_sync)
        {
            List<PlayerChange> changes = _online.Except(names, StringComparer.OrdinalIgnoreCase)
                .Select(gone => new PlayerChange(gone, false, false))
                .ToList();
            changes.AddRange(names.Select(name => new PlayerChange(name, true, false)));

            _online.Clear();
            _online.UnionWith(names);
            return changes.ToArray();
        }
    }
}
