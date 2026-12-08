using System;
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
        serverViewModel.Versions.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Add && versionComboBox.SelectedItem == null)
            {
                SelectCurrentVersion();
            }
        };
        Loaded += (_, _) => SelectCurrentVersion();
    }

    // Matched by version string: the jar link of the installed version can differ from the listed one
    private void SelectCurrentVersion()
    {
        ServerVersion current = serverViewModel.Versions.FirstOrDefault(IsCurrentVersion);
        versionComboBox.Items.Refresh();
        versionComboBox.SelectedItem = current;
        if (current != null)
        {
            versionComboBox.ScrollIntoView(current);
        }
    }

    private bool IsCurrentVersion(ServerVersion version) => version.Version == serverViewModel.Server.Version.Version;

    public SettingsFile SettingsFile { get; set; }
    public string FileName => "Automation";
    public string FileExtension => "";

    public async Task SaveSettings()
    {
        //serverViewModel.UpdateSettings();
    }

    private void VersionChange_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        VersionChangeBtn.Visibility =
            versionComboBox.SelectedItem is ServerVersion selected && !IsCurrentVersion(selected)
                ? Visibility.Visible
                : Visibility.Collapsed;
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
        values.Length == 2 && Equals(values[0], values[1]) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
