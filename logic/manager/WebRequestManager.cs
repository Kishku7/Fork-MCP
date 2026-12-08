using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fork.Logic.Logging;
using Fork.Logic.Model;
using Fork.Logic.Model.MinecraftVersionModels;
using Fork.Logic.WebRequesters;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Fork.Logic.Manager;

public sealed class WebRequestManager
{
    private static WebRequestManager instance;
    private WebRequestManager()
    {
    }

    public static WebRequestManager Instance
    {
        get
        {
            if (instance == null)
            {
                instance = new WebRequestManager();
            }

            return instance;
        }
    }

    /// <summary>
    ///     Always asks Mojang for the current list. The file cache only supplies jar links already looked up
    ///     (one request per version otherwise) and serves as the fallback when Mojang is unreachable.
    /// </summary>
    public async Task<List<ServerVersion>> GetVanillaVersions(Manifest.VersionType versionType)
    {
        List<ServerVersion> cached = await ReadVanillaCache(versionType);
        if (cached.Count > 0 &&
            DateTime.UtcNow - File.GetLastWriteTimeUtc(VanillaCachePath(versionType)) < ResponseCache.MaxCacheAge)
        {
            return cached;
        }

        string json;
        try
        {
            HttpWebRequest request = WebRequest.CreateHttp(
                new Uri("https://launchermeta.mojang.com/mc/game/version_manifest.json"));
            using WebResponse response = await request.GetResponseAsync();
            await using Stream stream = response.GetResponseStream();
            using StreamReader reader = new(stream);
            json = await reader.ReadToEndAsync();
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
            Console.WriteLine(
                "Could not update Vanilla Versions (either mojang.com is down or your internet connection is not working)");
            return cached;
        }

        Dictionary<string, string> knownLinks = new();
        foreach (ServerVersion version in cached) knownLinks[version.Version] = version.JarLink;

        Manifest manifest = JsonConvert.DeserializeObject<Manifest>(json);
        List<ServerVersion> result = new();
        // The snapshot list also carries the newest release, so release day does not end at the last rc
        bool latestReleaseListed = false;
        foreach (Manifest.Version version in manifest.versions)
        {
            if (version.type != versionType)
            {
                if (versionType != Manifest.VersionType.snapshot || version.type != Manifest.VersionType.release ||
                    latestReleaseListed)
                {
                    continue;
                }

                latestReleaseListed = true;
            }

            if (!knownLinks.TryGetValue(version.id, out string jarLink))
            {
                try
                {
                    jarLink = GetJarURL(version.url);
                }
                catch (Exception e)
                {
                    ErrorLogger.Append(e);
                    continue;
                }
            }

            if (jarLink != null)
            {
                result.Add(new ServerVersion
                {
                    Type = versionType == Manifest.VersionType.release
                        ? ServerVersion.VersionType.Vanilla
                        : ServerVersion.VersionType.Snapshot,
                    Version = version.id,
                    JarLink = jarLink
                });
            }
        }

        CacheVanillaVersions(versionType, result);
        return result;
    }

    public async Task<List<ServerVersion>> GetPaperVersions()
    {
        PaperWebRequester paperWebRequester = new();
        List<string> versionStrings = paperWebRequester.RequestPaperVersions();

        List<ServerVersion> versions = new();
        if (versionStrings == null)
        {
            Console.Error.WriteLine("[CRITICAL] No Paper versions found!");
            return versions;
        }

        foreach (string version in versionStrings)
        {
            ServerVersion serverVersion = new();
            serverVersion.Type = ServerVersion.VersionType.Paper;
            serverVersion.Version = version;
            string downloadUrl = await paperWebRequester.RequestDownloadUrlForLatestBuild(version);
            if (downloadUrl != null)
            {
                serverVersion.JarLink = downloadUrl;
                versions.Add(serverVersion);
            }
        }

        return versions;
    }


    public async Task<int> GetLatestPaperBuild(string version)
    {
        return await new PaperWebRequester().RequestLatestBuildId(version);
    }

    public async Task<List<ServerVersion>> GetPurpurVersions()
    {
        return await new PurpurWebRequester().RequestPurpurVersions();
    }

    public async Task<List<ServerVersion>> GetSpigotVersions()
    {
        return await new SpigotWebRequester().RequestSpigotVersions();
    }

    public async Task<List<ServerVersion>> GetFabricVersions()
    {
        return await new FabricWebRequester().RequestFabricVersions();
    }

    private string GetJarURL(string jsonURL)
    {
        Uri uri = new(jsonURL);
        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
        string json;
        using (WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        using (StreamReader reader = new(stream))
            json = reader.ReadToEnd();

        VersionDetails versionDetails = JsonConvert.DeserializeObject<VersionDetails>(json);

        if (versionDetails.downloads.server == null)
        {
            return null;
        }

        return versionDetails.downloads.server.url;
    }

    private static string VanillaCachePath(Manifest.VersionType versionType)
    {
        return Path.Combine(App.ApplicationPath, "persistence", "vanilla-" + versionType + ".json");
    }

    private void CacheVanillaVersions(Manifest.VersionType versionType, List<ServerVersion> versions)
    {
        VanillaVersionCache versionCache = new(DateTime.Now, versionType, versions);
        string json = JsonSerializer.Serialize(versionCache);
        try
        {
            Directory.CreateDirectory(Path.Combine(App.ApplicationPath, "persistence"));
            File.WriteAllText(VanillaCachePath(versionType), json, Encoding.UTF8);
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
            Console.WriteLine("Error while saving Vanilla version cache. Skipping...");
        }
    }

    private async Task<List<ServerVersion>> ReadVanillaCache(Manifest.VersionType versionType)
    {
        string path = VanillaCachePath(versionType);
        if (!File.Exists(path))
        {
            return new List<ServerVersion>();
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<VanillaVersionCache>(json)?.Versions ?? new List<ServerVersion>();
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
            Console.WriteLine("Error while reading Vanilla version cache. Skipping...");
            return new List<ServerVersion>();
        }
    }

    private class VanillaVersionCache
    {
        public VanillaVersionCache(DateTime cacheCreation, Manifest.VersionType versionType,
            List<ServerVersion> versions)
        {
            CacheCreation = cacheCreation;
            VersionType = versionType;
            Versions = versions;
        }

        //Empty constructor for serializers
        public VanillaVersionCache()
        {
        }

        public DateTime CacheCreation { get; set; }
        public Manifest.VersionType VersionType { get; set; }
        public List<ServerVersion> Versions { get; set; }
    }
}
