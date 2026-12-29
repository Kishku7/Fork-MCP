using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;
using Fork.logic.ChunkShift;
using Fork.Logic.Controller;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Fork.Logic.Model.Settings;
using Fork.logic.Utils;
using Fork.View.Xaml2.Pages.Server;
using Fork.ViewModel;

namespace Fork.View.Xaml2.Pages.Settings;

public partial class ForkServerSettingsPage : Page, ISettingsPage
{
    private readonly ServerViewModel serverViewModel;
    private readonly SettingsViewModel viewModel;

    public ForkServerSettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        SettingsFile = new SettingsFile(FileName);
        this.viewModel = viewModel;
        serverViewModel = viewModel.EntityViewModel as ServerViewModel;
        if (serverViewModel == null)
        {
            throw new Exception("ForkServerSettings was created for Network");
        }

        DataContext = serverViewModel;
        List<TypeChoice> types = new(TypeChoice.All);
        if (types.All(t => !IsCurrentChoice(t)))
        {
            types.Add(new TypeChoice(serverViewModel.Server.Version.Type));
        }

        // Lists that are still downloading get their selection once entries arrive
        foreach (TypeChoice choice in types)
        {
            ObservableRangeCollection<ServerVersion> versions = choice.Versions;
            if (versions == null)
            {
                continue;
            }

            versions.CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Add && versionComboBox.SelectedItem == null &&
                    ReferenceEquals(versionComboBox.ItemsSource, versions))
                {
                    SelectInList();
                }
            };
        }

        typeComboBox.ItemsSource = types;
        Loaded += (_, _) =>
        {
            SelectCurrentVersion();
            ShowShift();
        };
        // The picker column sizes to its content but never takes more than half of the pane
        pane.SizeChanged += (_, args) => pickerColumn.MaxWidth = args.NewSize.Width / 2;
    }

    private string ServerDirectory => System.IO.Path.Combine(App.ServerPath, serverViewModel.Server.Name);

    private string WorldDirectory =>
        System.IO.Path.Combine(ServerDirectory, serverViewModel.Server.ServerSettings.LevelName);

    private void ShowShift()
    {
        ShiftSection.Visibility = serverViewModel.Server.Version.Type == ServerVersion.VersionType.Fabric
            ? Visibility.Visible
            : Visibility.Collapsed;
        shiftPanel.Show(ChunkShiftFiles.Read(WorldDirectory));
        shiftNote.Text = ModNote();
    }

    private string ModNote() => ChunkShiftFiles.IsModInstalled(ServerDirectory)
        ? "Chunk Shift mod found in mods."
        : "Chunk Shift mod not in mods: these settings do nothing without it.";

    private void ShiftSave_Click(object sender, RoutedEventArgs e)
    {
        const string title = "Chunk Shift";
        if (serverViewModel.CurrentStatus != ServerStatus.STOPPED)
        {
            MessageBox.Show("Stop the server first.", title);
            return;
        }

        ShiftSpot spot = null;
        if (shiftPanel.IsShiftEnabled && !shiftPanel.TryGetSpot(out spot, out string error))
        {
            MessageBox.Show(error, title);
            return;
        }

        if (spot == ChunkShiftFiles.Read(WorldDirectory))
        {
            shiftNote.Text = "No change";
            return;
        }

        if (ChunkShiftFiles.HasChunks(WorldDirectory) && MessageBox.Show(
                "This world already has terrain.\n\nOnly chunks generated from now on will use the new setting, so " +
                "there will be hard cliffs where old and new terrain meet, and world spawn will not move. To apply " +
                "it cleanly, start a new world instead.\n\nChange it anyway?", title, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            if (spot == null)
            {
                ChunkShiftFiles.Remove(WorldDirectory);
            }
            else
            {
                ChunkShiftFiles.Write(WorldDirectory, spot);
            }

            shiftNote.Text = "Saved. " + ModNote();
        }
        catch (System.IO.IOException ex)
        {
            MessageBox.Show(ex.Message, title);
        }
    }

    private void SelectCurrentVersion()
    {
        typeComboBox.SelectedItem = typeComboBox.Items.OfType<TypeChoice>().FirstOrDefault(IsCurrentChoice);
        ShowVersionsOfSelectedType();
    }

    private void ShowVersionsOfSelectedType()
    {
        if (typeComboBox.SelectedItem is not TypeChoice choice)
        {
            return;
        }

        versionComboBox.ItemsSource = choice.Versions;
        versionComboBox.Items.Refresh();
        SelectInList();
    }

    // Preselects the installed Minecraft version, also after switching type. Matched by version string:
    // the jar link of the installed version can differ from the listed one
    private void SelectInList()
    {
        ServerVersion match = versionComboBox.Items.OfType<ServerVersion>()
            .FirstOrDefault(v => v.Version == serverViewModel.Server.Version.Version);
        versionComboBox.SelectedItem = match;
        if (match != null)
        {
            versionComboBox.ScrollIntoView(match);
        }
        else if (versionComboBox.Items.Count > 0)
        {
            versionComboBox.UpdateLayout();
            versionComboBox.ScrollIntoView(versionComboBox.Items[0]);
        }

        UpdateAvailability(match);
        UpdateApplyButton();
    }

    // Says so when the picked type has no build of the installed Minecraft version (yet)
    private void UpdateAvailability(ServerVersion match)
    {
        TypeChoice choice = (TypeChoice)typeComboBox.SelectedItem;
        bool missing = match == null && !IsCurrentChoice(choice);
        availabilityText.Text = versionComboBox.Items.Count == 0
            ? $"{choice} versions are still loading"
            : $"{choice} {serverViewModel.Server.Version.Version}: Not Available";
        availabilityText.Visibility = missing ? Visibility.Visible : Visibility.Hidden;
    }

    // A "Snapshot" server that runs a full release counts as Vanilla Release
    private bool IsCurrentChoice(TypeChoice choice)
    {
        ServerVersion current = serverViewModel.Server.Version;
        if (choice.Channel == null)
        {
            return choice.Type == current.Type;
        }

        bool vanilla = current.Type is ServerVersion.VersionType.Vanilla or ServerVersion.VersionType.Snapshot;
        bool sameFamily = vanilla
            ? choice.Type is ServerVersion.VersionType.Vanilla or ServerVersion.VersionType.Snapshot
            : choice.Type == current.Type;
        return sameFamily && choice.Channel == VersionManager.ChannelOf(current.Version);
    }

    private void UpdateApplyButton()
    {
        VersionChangeBtn.Visibility =
            versionComboBox.SelectedItem is ServerVersion selected &&
            !CurrentVersionVisibility.Same(selected, serverViewModel.Server.Version)
                ? Visibility.Visible
                : Visibility.Hidden;
    }

    private void TypeChange_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowVersionsOfSelectedType();

    public SettingsFile SettingsFile { get; set; }
    public string FileName => "Fork Config";
    public string FileExtension => "";

    public async Task SaveSettings()
    {
        //serverViewModel.UpdateSettings();
    }

    private void VersionChange_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateApplyButton();
    }

    private async void RegenNether_Click(object sender, RoutedEventArgs e)
    {
        bool success =
            await ServerManager.Instance.DeleteDimensionAsync(MinecraftDimension.Nether, serverViewModel.Server);
        DoubleAnimation doubleAnimation = new();
        doubleAnimation.From = 0.0;
        doubleAnimation.To = 0.4;
        doubleAnimation.Duration = new Duration(TimeSpan.FromMilliseconds(500));
        doubleAnimation.AutoReverse = true;
        Border target;
        if (success)
        {
            target = RegNetherSucc;
        }
        else
        {
            target = RegNetherFail;
        }

        Storyboard.SetTarget(doubleAnimation, target);
        Storyboard.SetTargetProperty(doubleAnimation, new PropertyPath(OpacityProperty));
        Storyboard storyboard = new();
        storyboard.Children.Add(doubleAnimation);
        storyboard.Begin();
    }

    private async void RegenEnd_Click(object sender, RoutedEventArgs e)
    {
        bool success =
            await ServerManager.Instance.DeleteDimensionAsync(MinecraftDimension.End, serverViewModel.Server);
        DoubleAnimation doubleAnimation = new();
        doubleAnimation.From = 0.0;
        doubleAnimation.To = 0.4;
        doubleAnimation.Duration = new Duration(TimeSpan.FromMilliseconds(500));
        doubleAnimation.AutoReverse = true;
        Border target;
        if (success)
        {
            target = RegEndSucc;
        }
        else
        {
            target = RegEndFail;
        }

        Storyboard.SetTarget(doubleAnimation, target);
        Storyboard.SetTargetProperty(doubleAnimation, new PropertyPath(OpacityProperty));
        Storyboard storyboard = new();
        storyboard.Children.Add(doubleAnimation);
        storyboard.Begin();
    }

    private async void AvailabilityButton_OnClick(object sender, RoutedEventArgs e)
    {
        serverViewModel.LastAvailabilityCheckResult = EntityViewModel.AvailabilityCheckResult.PENDING;
        bool isAvailable = await Task.Run(() => new APIController().IsServerReachable(serverViewModel.AddressInfo));
        serverViewModel.LastAvailabilityCheckResult = isAvailable
            ? EntityViewModel.AvailabilityCheckResult.OK
            : EntityViewModel.AvailabilityCheckResult.FAILED;
    }

    private async void VersionChange_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.EntityViewModel is ServerViewModel serverViewModel)
        {
            ServerPage serverPage = viewModel.EntityViewModel.EntityPage as ServerPage;
            serverPage?.OpenTerminal();
            bool success =
                await ServerManager.Instance.ChangeServerVersionAsync((ServerVersion)versionComboBox.SelectedValue,
                    serverViewModel);
            if (!success)
            {
                //TODO: Display error
            }

            SelectCurrentVersion();
        }
    }
}

public class CurrentVersionVisibility : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is ServerVersion item && values[1] is ServerVersion current &&
        Same(item, current)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public static bool Same(ServerVersion a, ServerVersion b) => a.Type == b.Type && a.Version == b.Version;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

// One row of the server type list. Vanilla and Fabric are split into three rows by release channel
public record TypeChoice(ServerVersion.VersionType Type, ReleaseChannel? Channel = null)
{
    // The rows offered, shared with the New Server page
    public static IReadOnlyList<TypeChoice> All { get; } = new TypeChoice[]
    {
        new(ServerVersion.VersionType.Vanilla, ReleaseChannel.Release),
        new(ServerVersion.VersionType.Snapshot, ReleaseChannel.Beta),
        new(ServerVersion.VersionType.Snapshot, ReleaseChannel.Alpha),
        new(ServerVersion.VersionType.Fabric, ReleaseChannel.Release),
        new(ServerVersion.VersionType.Fabric, ReleaseChannel.Beta),
        new(ServerVersion.VersionType.Fabric, ReleaseChannel.Alpha),
        new(ServerVersion.VersionType.Forge),
        new(ServerVersion.VersionType.NeoForge),
        new(ServerVersion.VersionType.Paper),
        new(ServerVersion.VersionType.Purpur)
    };

    public ObservableRangeCollection<ServerVersion> Versions => (Type, Channel) switch
    {
        (ServerVersion.VersionType.Fabric, { } channel) => VersionManager.Instance.FabricChannelVersions(channel),
        (ServerVersion.VersionType.Snapshot, { } channel) => VersionManager.Instance.SnapshotChannelVersions(channel),
        _ => VersionManager.Instance.VersionsFor(Type)
    };

    // Mojang's snapshot list is shown as Vanilla Beta / Vanilla Alpha
    public override string ToString() => Channel == null
        ? Type.ToString()
        : $"{(Type == ServerVersion.VersionType.Snapshot ? ServerVersion.VersionType.Vanilla : Type)} {Channel}";
}
