using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Fork.Logic.Players;

/// <summary>Player names and offline-mode UUIDs. No UI or file dependencies, so it can be tested.</summary>
public static class PlayerNames
{
    private static readonly Regex ValidName = new(@"^[A-Za-z0-9_]{3,16}$");

    /// <summary>False for null and for a UUID standing in for a name (32 characters).</summary>
    public static bool IsValid(string name)
    {
        return name != null && ValidName.IsMatch(name);
    }

    /// <summary>The UUID an offline-mode server derives from a name, without dashes. Case sensitive.</summary>
    public static string OfflineUuid(string name)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool IsOfflineUuid(string uuid)
    {
        string u = uuid?.Replace("-", "");
        return u is { Length: 32 } && u[12] == '3';
    }

    /// <summary>
    ///     The name to show for a UUID: the server's usercache first, then the saved name, then (offline mode
    ///     only) whichever known name hashes to this UUID. Null when none of them gives a real name.
    /// </summary>
    /// <param name="uuid">UUID without dashes.</param>
    /// <param name="savedName">Name stored in players.json, may be null or a UUID.</param>
    /// <param name="userCache">The server's usercache.json as UUID without dashes to name.</param>
    /// <param name="knownNames">Any other names Fork has seen.</param>
    public static string Resolve(string uuid, string savedName, IReadOnlyDictionary<string, string> userCache,
        IEnumerable<string> knownNames)
    {
        if (userCache.TryGetValue(uuid, out string cached) && IsValid(cached)) return cached;
        if (IsValid(savedName)) return savedName;
        if (!IsOfflineUuid(uuid)) return null;

        return userCache.Values.Concat(knownNames)
            .Where(IsValid)
            .FirstOrDefault(name => string.Equals(OfflineUuid(name), uuid, StringComparison.OrdinalIgnoreCase));
    }
}
