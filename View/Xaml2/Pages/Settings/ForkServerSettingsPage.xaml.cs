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
        List<ServerVersion.VersionType> types = new()
        {
            ServerVersion.VersionType.Vanilla,
            ServerVersion.VersionType.Snapshot,
            ServerVersion.VersionType.Fabric,
            ServerVersion.VersionType.Paper,
            ServerVersion.VersionType.Purpur
        };
        if (!types.Contains(serverViewModel.Server.Version.Type))
        {
            types.Add(serverViewModel.Server.Version.Type);
        }

        // Lists that are still downloading get their selection once entries arrive
        foreach (ServerVersion.VersionType type in types)
        {
            ObservableRangeCollection<ServerVersion> versions = VersionManager.Instance.VersionsFor(type);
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
        Loaded += (_, _) => SelectCurrentVersion();
    }

    private void SelectCurrentVersion()
    {
        typeComboBox.SelectedItem = serverViewModel.Server.Version.Type;
        ShowVersionsOfSelectedType();
    }

    private void ShowVersionsOfSelectedType()
    {
        if (typeComboBox.SelectedItem is not ServerVersion.VersionType type)
        {
            return;
        }

        versionComboBox.ItemsSource = VersionManager.Instance.VersionsFor(type);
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

        UpdateAvailability(match);
        UpdateApplyButton();
    }

    // Says so when the picked type has no build of the installed Minecraft version (yet)
    private void UpdateAvailability(ServerVersion match)
    {
        ServerVersion.VersionType type = (ServerVersion.VersionType)typeComboBox.SelectedItem;
        bool missing = match == null && type != serverViewModel.Server.Version.Type;
        availabilityText.Text = versionComboBox.Items.Count == 0
            ? $"{type} versions are still loading"
            : $"{type} {serverViewModel.Server.Version.Version}: Not Available";
        availabilityText.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateApplyButton()
    {
        VersionChangeBtn.Visibility =
            versionComboBox.SelectedItem is ServerVersion selected &&
            !CurrentVersionVisibility.Same(selected, serverViewModel.Server.Version)
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void TypeChange_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowVersionsOfSelectedType();

    public SettingsFile SettingsFile { get; set; }
    public string FileName => "Automation";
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
