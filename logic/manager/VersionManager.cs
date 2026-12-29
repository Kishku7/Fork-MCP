using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Fork.Logic.Logging;
using Fork.Logic.Model;
using Fork.Logic.Model.MinecraftVersionModels;
using Fork.logic.Utils;
using Fork.Logic.WebRequesters;
using Application = System.Windows.Application;

namespace Fork.Logic.Manager;

public enum ReleaseChannel
{
    Release,
    Beta,
    Alpha
}

public sealed class VersionManager
{
    private static VersionManager instance;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1); // a no-op until the 5 minute cache expires

    private readonly Timer refreshTimer;

    private readonly ObservableRangeCollection<ServerVersion>[] fabricChannels = { new(), new(), new() };
    private readonly ObservableRangeCollection<ServerVersion>[] snapshotChannels = { new(), new(), new() };

    public ServerVersion BungeeCordVersion;

    public ServerVersion WaterfallVersion;

    private VersionManager()
    {
        Task.Run(async () => { WaterfallVersion = await new WaterfallWebRequester().RequestLatestWaterfallVersion(); });
        Task.Run(() =>
        {
            BungeeCordVersion = new ServerVersion();
            BungeeCordVersion.Type = ServerVersion.VersionType.BungeeCord;
            BungeeCordVersion.Version = "";
            BungeeCordVersion.JarLink =
                "https://ci.md-5.net/job/BungeeCord/lastSuccessfulBuild/artifact/bootstrap/target/BungeeCord.jar";
        });
        Task.Run(async () =>
        {
            try
            {
                List<ServerVersion> paperVersions = await WebRequestManager.Instance.GetPaperVersions();
                Application.Current?.Dispatcher?.InvokeAsync(() => PaperVersions.AddRange(paperVersions));
            }
            catch (Exception e)
            {
                ErrorLogger.Append(e);
            }
        });
        Task.Run(async () =>
        {
            try
            {
                List<ServerVersion> purpurVersions = await WebRequestManager.Instance.GetPurpurVersions();
                Application.Current?.Dispatcher?.InvokeAsync(() => PurpurVersions.AddRange(purpurVersions));
            }
            catch (Exception e)
            {
                ErrorLogger.Append(e);
            }
        });
        Task.Run(async () =>
        {
            try
            {
                List<ServerVersion> spigotVersions = await WebRequestManager.Instance.GetSpigotVersions();
                Application.Current?.Dispatcher?.InvokeAsync(() => SpigotVersions.AddRange(spigotVersions));
            }
            catch (Exception e)
            {
                ErrorLogger.Append(e);
            }
        });
        Task.Run(RefreshMojangAndFabric);
        refreshTimer = new Timer(_ => Task.Run(RefreshMojangAndFabric), null, RefreshInterval, RefreshInterval);
    }

    private async Task RefreshMojangAndFabric()
    {
        await Task.WhenAll(
            Refresh(VanillaVersions,
                () => WebRequestManager.Instance.GetVanillaVersions(Manifest.VersionType.release)),
            RefreshSnapshots(),
            RefreshFabric(),
            Refresh(ForgeVersions, () => new ForgeWebRequester().RequestForgeVersions()),
            Refresh(NeoForgeVersions, () => new ForgeWebRequester().RequestNeoForgeVersions()));
    }

    private async Task RefreshSnapshots()
    {
        await Refresh(SnapshotVersions,
            () => WebRequestManager.Instance.GetVanillaVersions(Manifest.VersionType.snapshot));
        Application.Current?.Dispatcher?.InvokeAsync(() =>
        {
            foreach (ReleaseChannel channel in new[] { ReleaseChannel.Beta, ReleaseChannel.Alpha })
                Merge(SnapshotChannelVersions(channel),
                    SnapshotVersions.Where(v => ChannelOf(v.Version) == channel).ToList());
        });
    }

    public ObservableRangeCollection<ServerVersion> SnapshotChannelVersions(ReleaseChannel channel) =>
        snapshotChannels[(int)channel];

    private async Task RefreshFabric()
    {
        try
        {
            // Newest first
            List<ServerVersion> all = await Task.Run(() => WebRequestManager.Instance.GetFabricVersions());
            int firstRelease = all.FindIndex(v => ChannelOf(v.Version) == ReleaseChannel.Release);
            List<ServerVersion> forNewServers = all
                .Where((v, i) => i < firstRelease || ChannelOf(v.Version) == ReleaseChannel.Release).ToList();
            Application.Current?.Dispatcher?.InvokeAsync(() =>
            {
                Merge(FabricVersions, forNewServers);
                foreach (ReleaseChannel channel in Enum.GetValues<ReleaseChannel>())
                    Merge(FabricChannelVersions(channel), all.Where(v => ChannelOf(v.Version) == channel).ToList());
            });
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
        }
    }

    // Release: 26.4 or 1.21.11. Beta: pre-releases and release candidates. Alpha: everything else (snapshots)
    public static ReleaseChannel ChannelOf(string version)
    {
        if (Regex.IsMatch(version, @"^\d+(\.\d+)+$"))
        {
            return ReleaseChannel.Release;
        }

        return Regex.IsMatch(version, "-(pre|rc)| Pre-Release", RegexOptions.IgnoreCase)
            ? ReleaseChannel.Beta
            : ReleaseChannel.Alpha;
    }

    public ObservableRangeCollection<ServerVersion> FabricChannelVersions(ReleaseChannel channel) =>
        fabricChannels[(int)channel];

    private static async Task Refresh(ObservableRangeCollection<ServerVersion> target,
        Func<Task<List<ServerVersion>>> request)
    {
        try
        {
            List<ServerVersion> latest = await Task.Run(request);
            Application.Current?.Dispatcher?.InvokeAsync(() => Merge(target, latest));
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
        }
    }

    // Insert only: removing or replacing entries would clear the selection of a bound version dropdown
    private static void Merge(ObservableRangeCollection<ServerVersion> target, List<ServerVersion> latest)
    {
        if (target.Count == 0)
        {
            target.AddRange(latest);
            return;
        }

        int position = 0;
        foreach (ServerVersion version in latest)
        {
            ServerVersion existing = target.FirstOrDefault(v => v.Version == version.Version);
            if (existing == null)
            {
                target.Insert(position, version);
                position++;
            }
            else
            {
                existing.JarLink = version.JarLink;
                position = target.IndexOf(existing) + 1;
            }
        }
    }

    public static VersionManager Instance
    {
        get
        {
            if (instance == null)
            {
                instance = new VersionManager();
            }

            return instance;
        }
    }


    /// <summary>
    ///     The property that holds all Minecraft Vanilla Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> VanillaVersions { get; } = new();

    /// <summary>
    ///     The property that holds all Minecraft Snapshot Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> SnapshotVersions { get; } = new();

    /// <summary>
    ///     The property that holds all PaperMC Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> PaperVersions { get; } = new();

    /// <summary>
    ///     The property that holds all PurpurMC Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> PurpurVersions { get; } = new();

    /// <summary>
    ///     The property that holds all Minecraft Spigot Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> SpigotVersions { get; } = new();

    /// <summary>
    ///     The property that holds all Minecraft Fabric Server versions
    /// </summary>
    public ObservableRangeCollection<ServerVersion> FabricVersions { get; } = new();

    public ObservableRangeCollection<ServerVersion> ForgeVersions { get; } = new();

    public ObservableRangeCollection<ServerVersion> NeoForgeVersions { get; } = new();

    public ObservableRangeCollection<ServerVersion> VersionsFor(ServerVersion.VersionType type) => type switch
    {
        ServerVersion.VersionType.Vanilla => VanillaVersions,
        ServerVersion.VersionType.Snapshot => SnapshotVersions,
        ServerVersion.VersionType.Paper => PaperVersions,
        ServerVersion.VersionType.Purpur => PurpurVersions,
        ServerVersion.VersionType.Spigot => SpigotVersions,
        ServerVersion.VersionType.Fabric => FabricVersions,
        ServerVersion.VersionType.Forge => ForgeVersions,
        ServerVersion.VersionType.NeoForge => NeoForgeVersions,
        _ => null
    };

    public async Task<int> GetLatestBuild(ServerVersion version)
    {
        if (!version.SupportBuilds)
        {
            return 0;
        }

        switch (version.Type)
        {
            case ServerVersion.VersionType.Paper:
                return await WebRequestManager.Instance.GetLatestPaperBuild(version.Version);
            default:
                return 0;
        }
    }
}