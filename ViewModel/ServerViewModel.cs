using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Fork.Logic;
using Fork.Logic.ImportLogic;
using Fork.Logic.Logging;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Fork.Logic.Model.Automation;
using Fork.Logic.Model.EventArgs;
using Fork.Logic.Persistence;
using Fork.Logic.Players;
using Fork.Logic.RoleManagement;
using Fork.View.Xaml2.Pages.Server;
using Console = System.Console;
using Timer = System.Timers.Timer;

namespace Fork.ViewModel;

public class ServerViewModel : EntityViewModel
{
    private World activeWorld;
    private RoleUpdater banlistUpdater;
    private RoleUpdater oplistUpdater;
    private Timer restartTimer;

    private RoleUpdater whitelistUpdater;


    public ServerViewModel(Server server) : base(server)
    {
        if (Server == null)
        {
            throw new Exception();
        }

        DateTime start = DateTime.Now;
        Console.WriteLine("Starting initialization of ViewModel for Server " + Server.Name);
        if (Server.Version.Type == ServerVersion.VersionType.Vanilla)
        {
            Versions = VersionManager.Instance.VanillaVersions;
        }
        else if (Server.Version.Type == ServerVersion.VersionType.Snapshot)
        {
            Versions = VersionManager.Instance.SnapshotVersions;
        }
        else if (Server.Version.Type == ServerVersion.VersionType.Paper)
        {
            Versions = VersionManager.Instance.PaperVersions;
        }
        else if (Server.Version.Type == ServerVersion.VersionType.Purpur)
        {
            Versions = VersionManager.Instance.PurpurVersions;
        }
        else if (Server.Version.Type == ServerVersion.VersionType.Spigot)
        {
            Versions = VersionManager.Instance.SpigotVersions;
        }
        else if (Server.Version.Type == ServerVersion.VersionType.Fabric)
        {
            Versions = VersionManager.Instance.FabricVersions;
        }
        else
        {
            Versions = VersionManager.Instance.VersionsFor(Server.Version.Type);
        }

        Application.Current.Dispatcher.Invoke(new Action(() => EntityPage = new ServerPage(this)));
        Application.Current.Dispatcher.Invoke(new Action(() => ConsolePage = new ConsolePage(this)));
        Application.Current.Dispatcher.Invoke(new Action(() => WorldsPage = new WorldsPage(this)));
        Application.Current.Dispatcher.Invoke(new Action(() =>
            PluginsPage = new PluginsPage(new PluginViewModel(this))));
        Application.Current.Dispatcher.Invoke(new Action(() => SettingsViewModel = new SettingsViewModel(this)));

        PlayerList.CollectionChanged += PlayerListChanged;
        WhiteList.CollectionChanged += WhiteListChanged;
        BanList.CollectionChanged += BanListChanged;
        OPList.CollectionChanged += OPListChanged;

        Worlds = new ObservableCollection<World>();
        Worlds.CollectionChanged += WorldsChanged;

        InitializeLists(Server);

        if (!ApplicationManager.Initialized)
        {
            ApplicationManager.ApplicationInitialized +=
                () => Application.Current.Dispatcher?.Invoke(StartSettingsReader);
        }
        else
        {
            Application.Current.Dispatcher?.Invoke(StartSettingsReader);
        }

        TimeSpan t = DateTime.Now - start;
        Console.WriteLine("Server ViewModel for " + Server.Name + " initialized in " + t.Seconds + "." +
                          t.Milliseconds + "s");
    }


    public ObservableCollection<ServerPlayer> PlayerList { get; set; } = new();

    private readonly PlayerConnectionTracker _connections = new();
    private readonly object _playerUpdateLock = new();
    private Task _playerUpdates = Task.CompletedTask;

    public ObservableCollection<Player> BanList { get; set; } = new();
    public ObservableCollection<Player> OPList { get; set; } = new();
    public ObservableCollection<Player> WhiteList { get; set; } = new();
    public ObservableCollection<ServerVersion> Versions { get; set; } = new();
    public ObservableCollection<World> Worlds { get; set; }

    public Server Server => Entity as Server;

    /// <summary>The server's own log, which older console lines are paged in from.</summary>
    protected override string? ConsoleHistoryFile =>
        Server == null ? null : System.IO.Path.Combine(App.ServerPath, Server.Name, "logs", "latest.log");

    public bool Initialized { get; set; }

    public string NextAutomationName { get; set; }
    public bool AutomationEnabled { get; set; }
    public string NextAutomationHours { get; set; }
    public string NextAutomationMinutes { get; set; }
    public string NextAutomationSeconds { get; set; }

    public string ServerTitle => Name + " - " + Server.Version.Type + " " + Server.Version.Version;

    public Page WorldsPage { get; set; }

    public void InitializeLists(Server server)
    {
        Task.Run(async () =>
        {
            InitializeWorldsList();
            RoleUpdater.InitializeList(RoleType.WHITELIST, WhiteList, Server);
            RoleUpdater.InitializeList(RoleType.BAN_LIST, BanList, Server);
            RoleUpdater.InitializeList(RoleType.OP_LIST, OPList, Server);
            Console.WriteLine("Finished reading Role-lists for " + server);
            PlayerList = new ObservableCollection<ServerPlayer>();
            await foreach (ServerPlayer player in PlayerManager.Instance.GetInitialPlayerList(this))
                Application.Current.Dispatcher?.Invoke(() => PlayerList.Add(player));

            // Sort once after all players are loaded — not once per player (thread explosion risk)
            Application.Current.Dispatcher?.Invoke(() => PlayerList.Sort());
            Console.WriteLine("Initialized PlayerList for server " + server);

            whitelistUpdater = new RoleUpdater(RoleType.WHITELIST, WhiteList, Server.Version);
            banlistUpdater = new RoleUpdater(RoleType.BAN_LIST, BanList, Server.Version);
            oplistUpdater = new RoleUpdater(RoleType.OP_LIST, OPList, Server.Version);
            Initialized = true;
        });
    }

    public void RoleInputHandler(string line)
    {
        // Use Task.Delay instead of Thread.Sleep to avoid blocking the thread pool
        // while waiting for Initialized to be set.
        Task.Run(async () =>
        {
            while (!Initialized) await Task.Delay(500).ConfigureAwait(false);
            whitelistUpdater.HandleOutputLine(line);
            banlistUpdater.HandleOutputLine(line);
            oplistUpdater.HandleOutputLine(line);
        });

        // Read join and leave lines here, on the reader thread, so they are applied in the order
        // the server wrote them. The list itself is updated afterwards, one line at a time.
        IReadOnlyList<PlayerChange> changes = _connections.Process(line);
        if (changes.Count == 0) return;

        lock (_playerUpdateLock)
        {
            _playerUpdates = _playerUpdates
                .ContinueWith(_ => ApplyPlayerChangesAsync(changes), TaskScheduler.Default)
                .Unwrap();
        }
    }

    /// <summary>Call when the server process has ended: nobody is connected any more.</summary>
    public void SetAllPlayersOffline()
    {
        _connections.Clear();
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            foreach (ServerPlayer serverPlayer in PlayerList.ToList())
                serverPlayer.IsOnline = false;
            RefreshPlayerList();
        });
    }

    private async Task ApplyPlayerChangesAsync(IReadOnlyList<PlayerChange> changes)
    {
        try
        {
            while (!Initialized) await Task.Delay(500).ConfigureAwait(false);

            foreach (PlayerChange change in changes)
            {
                await SyncPlayerStatusAsync(change.Name);
                if (change.IsTransition)
                {
                    ApplicationManager.Instance.TriggerPlayerEvent(this, new PlayerEventArgs(
                        change.IsOnline
                            ? PlayerEventArgs.PlayerEventType.Join
                            : PlayerEventArgs.PlayerEventType.Leave,
                        change.Name, this));
                }
            }
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
        }
    }

    /// <summary>Makes the list entry for a player match what the console last said about them.</summary>
    private async Task SyncPlayerStatusAsync(string name)
    {
        bool found = false;
        await Application.Current.Dispatcher.InvokeAsync(() => found = SetListedStatus(name));

        if (found || !_connections.IsOnline(name)) return;

        // Player not yet in list (first join, or list loaded after they connected).
        Player? p = await PlayerManager.Instance.GetPlayer(name);
        if (p == null) return;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            // They may have left, or been added, while the lookup ran.
            if (SetListedStatus(name)) return;
            bool isOp = OPList.Any(op => string.Equals(op.Name, name, StringComparison.OrdinalIgnoreCase));
            PlayerList.Add(new ServerPlayer(p, this, isOp, _connections.IsOnline(name)));
            RefreshPlayerList();
        });
    }

    /// <summary>Dispatcher thread only. Returns false when the player is not in the list.</summary>
    private bool SetListedStatus(string name)
    {
        List<ServerPlayer> entries = PlayerList
            .Where(p => string.Equals(p.Player?.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (entries.Count == 0) return false;

        // One name can have several entries (offline and online UUID): count the player once.
        bool online = _connections.IsOnline(name);
        ServerPlayer? current = online ? entries.FirstOrDefault(p => p.IsOnline) ?? entries[0] : null;
        foreach (ServerPlayer entry in entries)
            entry.IsOnline = entry == current;

        RefreshPlayerList();
        return true;
    }

    public void SetAutomationTime(AutomationTime automationTime)
    {
        restartTimer?.Dispose();
        AutomationEnabled = false;
        if (automationTime == null)
        {
            return;
        }

        if (automationTime is RestartTime)
        {
            NextAutomationName = "Restart";
        }
        else if (automationTime is StopTime)
        {
            NextAutomationName = "Shutdown";
        }
        else if (automationTime is StartTime)
        {
            NextAutomationName = "Starting";
        }

        TimeSpan timeSpan = TimeSpan.FromMilliseconds(ServerAutomationManager.Instance.CalculateTime(automationTime));
        AutomationEnabled = true;
        NextAutomationHours = $"{timeSpan.Hours}";
        NextAutomationMinutes = $"{timeSpan.Minutes:00}";
        NextAutomationSeconds = $"{timeSpan.Seconds:00}";

        new Thread(() =>
            {
                restartTimer = new Timer { Interval = 1000 };
                restartTimer.Elapsed += (sender, args) =>
                {
                    timeSpan = timeSpan.Subtract(TimeSpan.FromMilliseconds(1000));
                    if (timeSpan.Hours < 0 || timeSpan.Minutes < 0 || timeSpan.Seconds < 0)
                    {
                        timeSpan = TimeSpan.FromMilliseconds(
                            ServerAutomationManager.Instance.CalculateTime(automationTime));
                        //Update time stamp if we are restarting?
                    }

                    AutomationEnabled = true;
                    NextAutomationHours = $"{timeSpan.Hours}";
                    NextAutomationMinutes = $"{timeSpan.Minutes:00}";
                    NextAutomationSeconds = $"{timeSpan.Seconds:00}";
                    if (timeSpan.Hours == 0)
                    {
                        if (timeSpan.Minutes > 0)
                        {
                            if (timeSpan.Minutes == 30 || timeSpan.Minutes == 1 ||
                                (timeSpan.Minutes <= 15 && timeSpan.Minutes % 5 == 0))
                            {
                                if (timeSpan.Seconds == 0)
                                {
                                    WriteAutomationInfo(automationTime, $"{timeSpan.Minutes} minutes");
                                }
                            }
                        }
                        else
                        {
                            if (timeSpan.Seconds == 30 || (timeSpan.Seconds <= 10 && timeSpan.Seconds > 0))
                            {
                                WriteAutomationInfo(automationTime, $"{timeSpan.Seconds} seconds");
                            }
                        }
                    }
                };

                restartTimer.AutoReset = true;
                restartTimer.Enabled = true;
            })
            { IsBackground = true }.Start();
    }

    public async Task SaveProperties()
    {
        if (Server.ServerSettings.HasChanged)
        {
            await new FileWriter().WriteServerSettings(Path.Combine(App.ServerPath, Server.Name),
                Server.ServerSettings.SettingsDictionary);
            EntitySerializer.Instance.StoreEntities();
            Server.ServerSettings.HasChanged = false;
        }
    }

    public void UpdateActiveWorld(World world)
    {
        Server.ServerSettings.LevelName = world.Name;
        SaveSettings();
    }

    public void VersionChanged()
    {
        // Re-evaluates bindings below Server, e.g. whether the plugins tab shows
        raisePropertyChanged(nameof(Server));
    }

    public void ServerNameChanged()
    {
        EntitySerializer.Instance.StoreEntities();
        raisePropertyChanged(nameof(ServerTitle));
    }

    public void InitializeWorldsList()
    {
        DirectoryInfo serverDir = new(Path.Combine(App.ServerPath, Server.Name));
        if (!serverDir.Exists)
        {
            return;
        }

        Application.Current.Dispatcher?.Invoke(() => Worlds.Clear());
        foreach (DirectoryInfo directory in serverDir.EnumerateDirectories())
        {
            WorldValidationInfo worldVal = DirectoryValidator.ValidateWorldDirectory(directory);
            if (worldVal.IsValid)
            {
                World world = new(worldVal.Name, this, directory);
                if (Server.ServerSettings.LevelName.Equals(world.Name))
                {
                    world.IsActive = true;
                }

                Application.Current.Dispatcher?.Invoke(() => Worlds.Add(world));
            }
        }
    }

    public void RefreshPlayerList()
    {
        PlayerList.Sort();
    }

    private void WriteAutomationInfo(AutomationTime automationTime, string time)
    {
        if (automationTime is RestartTime)
        {
            ConsoleReader?.Read("say Next server restart in " + time + "!", this);
        }
        else if (automationTime is StopTime)
        {
            ConsoleReader?.Read("say Server shutdown in " + time + "!", this);
        }
    }

    private void PlayerListChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        raisePropertyChanged(nameof(PlayerList));
    }

    private void WhiteListChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        raisePropertyChanged(nameof(WhiteList));
    }

    private void WorldsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        raisePropertyChanged(nameof(Worlds));
    }

    private void BanListChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        raisePropertyChanged(nameof(BanList));
    }

    private void OPListChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        raisePropertyChanged(nameof(OPList));
        EvaluateOPs();
        RefreshPlayerList();
    }

    private void EvaluateOPs()
    {
        foreach (ServerPlayer serverPlayer in PlayerList)
        {
            // By name: an offline-mode entry and ops.json can carry different UUIDs.
            serverPlayer.IsOP = OPList.Any(op =>
                string.Equals(op.Name, serverPlayer.Player?.Name, StringComparison.OrdinalIgnoreCase));
        }
    }
}