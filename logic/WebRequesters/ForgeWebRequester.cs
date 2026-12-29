using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Newtonsoft.Json.Linq;

namespace Fork.Logic.WebRequesters;

/// <summary>
///     Lists the Minecraft versions Forge and NeoForge can run, newest first, one loader build each.
///     Version stays the Minecraft version; JarLink is the installer of the loader build.
/// </summary>
public class ForgeWebRequester
{
    private const string ForgePromotions =
        "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";

    private const string NeoForgeVersions =
        "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge";

    public async Task<List<ServerVersion>> RequestForgeVersions()
    {
        JObject promos = (JObject)JObject.Parse(await GetJson(ForgePromotions))["promos"];
        // Keys look like "26.3-latest" and "26.3-recommended"; recommended wins
        Dictionary<string, string> builds = new();
        foreach (JProperty promo in promos.Properties().OrderBy(p => p.Name.EndsWith("-recommended")))
        {
            builds[promo.Name[..promo.Name.LastIndexOf('-')]] = (string)promo.Value;
        }

        // The starter jar used to launch Forge needs 1.17 or newer
        return NewestFirst(builds.Where(b => Regex.IsMatch(b.Key, @"^\d+(\.\d+)+$") && new Version(b.Key) >= new Version(1, 17)),
            ServerVersion.VersionType.Forge,
            (mc, build) =>
                $"https://maven.minecraftforge.net/net/minecraftforge/forge/{mc}-{build}/forge-{mc}-{build}-installer.jar");
    }

    public async Task<List<ServerVersion>> RequestNeoForgeVersions()
    {
        JArray versions = (JArray)JObject.Parse(await GetJson(NeoForgeVersions))["versions"];
        Dictionary<string, string> builds = new();
        // Oldest first; a beta never replaces a stable build of the same Minecraft version
        foreach (string build in versions.Select(v => (string)v))
        {
            string mc = MinecraftVersionOfNeoForge(build);
            if (mc != null && (!build.Contains("-beta") || !builds.TryGetValue(mc, out string old) || old.Contains("-beta")))
            {
                builds[mc] = build;
            }
        }

        return NewestFirst(builds, ServerVersion.VersionType.NeoForge,
            (_, build) =>
                $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{build}/neoforge-{build}-installer.jar");
    }

    // 21.1.77 is for 1.21.1 and 21.0.5 for 1.21. From 26 on, 26.4.0.3 is for 26.4 and 26.1.2.3 for 26.1.2.
    // Snapshot builds ("+snapshot-1") and joke versions are skipped
    private static string MinecraftVersionOfNeoForge(string build)
    {
        Match match = Regex.Match(build, @"^(\d+)\.(\d+)\.(\d+)(\.\d+)?(-beta)?$");
        if (!match.Success)
        {
            return null;
        }

        int major = int.Parse(match.Groups[1].Value);
        string minor = match.Groups[2].Value;
        string patch = match.Groups[3].Value;
        if (major < 20)
        {
            return null;
        }

        if (major < 26)
        {
            return minor == "0" ? $"1.{major}" : $"1.{major}.{minor}";
        }

        return patch == "0" ? $"{major}.{minor}" : $"{major}.{minor}.{patch}";
    }

    private static List<ServerVersion> NewestFirst(IEnumerable<KeyValuePair<string, string>> builds,
        ServerVersion.VersionType type, Func<string, string, string> installerLink)
    {
        return builds.OrderByDescending(b => new Version(b.Key))
            .Select(b => new ServerVersion { Type = type, Version = b.Key, JarLink = installerLink(b.Key, b.Value) })
            .ToList();
    }

    private static async Task<string> GetJson(string url)
    {
        string json = ResponseCache.Instance.UncacheResponse(url);
        if (json == null)
        {
            using HttpClient client = new();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ApplicationManager.UserAgent);
            json = await client.GetStringAsync(url);
            ResponseCache.Instance.CacheResponse(url, json);
        }

        return json;
    }
}
