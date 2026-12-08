using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fork.Logic.Logging;
using Fork.Logic.Model;
using Fork.Logic.Model.MinecraftVersionModels;
using Fork.logic.Utils;
using Fork.Logic.WebRequesters;
using Application = System.Windows.Application;

namespace Fork.Logic.Manager;

public sealed class VersionManager
{
    private static VersionManager instance;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1); // a no-op until the 5 minute cache expires

    private readonly Timer refreshTimer;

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
            Refresh(SnapshotVersions,
                () => WebRequestManager.Instance.GetVanillaVersions(Manifest.VersionType.snapshot)),
            Refresh(FabricVersions, () => WebRequestManager.Instance.GetFabricVersions()));
    }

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

    public ObservableRangeCollection<ServerVersion> VersionsFor(ServerVersion.VersionType type) => type switch
    {
        ServerVersion.VersionType.Vanilla => VanillaVersions,
        ServerVersion.VersionType.Snapshot => SnapshotVersions,
        ServerVersion.VersionType.Paper => PaperVersions,
        ServerVersion.VersionType.Purpur => PurpurVersions,
        ServerVersion.VersionType.Spigot => SpigotVersions,
        ServerVersion.VersionType.Fabric => FabricVersions,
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