using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using Fork.logic.ChunkShift;
using Fork.Logic.ImportLogic;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Fork.logic.Utils;
using Fork.View.Xaml2.Pages.Settings;
using Fork.ViewModel;
using Application = System.Windows.Application;
using Binding = System.Windows.Data.Binding;

namespace Fork.View.Xaml2.Pages;

public partial class CreatePage : Page
{
    private string lastPath;
    private readonly AddServerViewModel viewModel;

    public CreatePage()
    {
        InitializeComponent();
        viewModel = new AddServerViewModel();
        DataContext = viewModel;

        // Lists that are still downloading get their selection once entries arrive
        foreach (TypeChoice choice in TypeChoice.All)
        {
            ObservableRangeCollection<ServerVersion> versions = choice.Versions;
            versions.CollectionChanged += (_, _) =>
            {
                if (versionComboBox.SelectedItem == null && ReferenceEquals(versionComboBox.ItemsSource, versions))
                {
                    SelectNewest();
                }
            };
        }

        typeList.ItemsSource = TypeChoice.All;
        typeList.SelectedIndex = 0;
    }

    private void TypeChange_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (typeList.SelectedItem is not TypeChoice choice)
        {
            return;
        }

        versionComboBox.ItemsSource = choice.Versions;
        shiftPanel.Available = choice.Type == ServerVersion.VersionType.Fabric;
        shiftNeedsFabric.Visibility = shiftPanel.Available ? Visibility.Collapsed : Visibility.Visible;
        SelectNewest();
    }

    private void VersionChange_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        CreateBtn.IsEnabled = versionComboBox.SelectedItem != null;

    private void SelectNewest()
    {
        versionComboBox.SelectedIndex = versionComboBox.Items.Count > 0 ? 0 : -1;
        if (versionComboBox.SelectedItem != null)
        {
            versionComboBox.ScrollIntoView(versionComboBox.SelectedItem);
        }

        CreateBtn.IsEnabled = versionComboBox.SelectedItem != null;
    }

    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        CreateBtn.IsEnabled = false;
        char[] illegalDirChars = Path.GetInvalidFileNameChars();
        ServerVersion selectedVersion = (ServerVersion)versionComboBox.SelectedValue;
        //TODO check if inputs are valid / server not existing

        string serverName = ServerName.Text;
        string refinedServerName = serverName;
        foreach (char c in serverName)
            if (illegalDirChars.Contains(c))
            {
                refinedServerName = refinedServerName.Replace(c + "", "");
            }

        if (refinedServerName.Equals(""))
        {
            refinedServerName = "Server";
        }

        string worldPath = null;
        if (lastPath != null)
        {
            WorldValidationInfo valInfo = DirectoryValidator.ValidateWorldDirectory(new DirectoryInfo(lastPath));
            if (valInfo.IsValid)
            {
                worldPath = lastPath;
            }
        }

        ShiftSpot shift = null;
        if (shiftPanel.Available && shiftPanel.IsShiftEnabled)
        {
            string problem = null;
            if (!shiftPanel.TryGetSpot(out shift, out string error))
            {
                problem = error;
            }
            else if (string.IsNullOrWhiteSpace(viewModel.ServerSettings.LevelSeed))
            {
                problem = "Enter the Level Seed you used in Chunkbase. The coordinates only mean something for that seed.";
            }
            else if (worldPath != null)
            {
                problem = "Chunk Shift is for a new world. Clear \"Use existing World\" or turn Chunk Shift off.";
            }

            if (problem != null)
            {
                System.Windows.MessageBox.Show(problem, "Chunk Shift");
                CreateBtn.IsEnabled = true;
                return;
            }
        }

        bool createServerSuccess = await ServerManager.Instance.CreateServerAsync(refinedServerName,
            selectedVersion, viewModel.ServerSettings, new JavaSettings(), worldPath, shift);

        if (shift != null)
        {
            System.Windows.MessageBox.Show(
                "The coordinates are saved with the new world. Add the Chunk Shift mod to the server's mods folder " +
                "BEFORE the first start. Without it the world generates unshifted.", "Chunk Shift");
        }

        shiftPanel.Show(null);

        viewModel.GenerateNewSettings();
        CreateBtn.IsEnabled = true;

        //TODO Do something if creating fails
    }

    private void ServerDirPath_MouseDown(object sender, MouseButtonEventArgs e)
    {
        FolderBrowserDialog fbd = new();
        if (lastPath != null)
        {
            fbd.SelectedPath = lastPath;
        }

        DialogResult result = fbd.ShowDialog();
        if (result == DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
        {
            worldFolderPathText.Text = fbd.SelectedPath;
            lastPath = fbd.SelectedPath;
            WorldValidationInfo valInfo =
                DirectoryValidator.ValidateWorldDirectory(new DirectoryInfo(fbd.SelectedPath));
            if (!valInfo.IsValid)
            {
                serverPathBgr.Background = (Brush)Application.Current.FindResource("buttonBgrRed");
            }
            else
            {
                serverPathBgr.Background = (Brush)Application.Current.FindResource("tabSelected");
            }
        }
    }
}