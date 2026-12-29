using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using Fork.logic.ChunkShift;

namespace Fork.View.Xaml2.Controls;

public partial class ChunkShiftPanel : UserControl
{
    public ChunkShiftPanel()
    {
        InitializeComponent();
        Refresh();
    }

    public bool IsShiftEnabled => enabledBox.IsChecked == true;

    private bool available = true;

    /// <summary>Greys out the settings. The mod link stays clickable.</summary>
    public bool Available
    {
        get => available;
        set
        {
            available = value;
            Refresh();
        }
    }

    private void OpenLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    public void Show(ShiftSpot spot)
    {
        enabledBox.IsChecked = spot != null;
        xBox.Text = spot?.X.ToString() ?? "";
        yBox.Text = spot?.Y?.ToString() ?? "";
        zBox.Text = spot?.Z.ToString() ?? "";
        netherBox.IsChecked = spot?.Nether ?? true;
        Refresh();
    }

    public bool TryGetSpot(out ShiftSpot spot, out string error) =>
        ShiftSpot.TryParse(xBox.Text, yBox.Text, zBox.Text, netherBox.IsChecked == true, out spot, out error);

    private void Changed(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (statusText == null || zBox == null)
        {
            return;
        }

        enabledBox.IsEnabled = Available;
        enabledBox.Opacity = Available ? 1 : 0.5;
        fields.IsEnabled = Available && IsShiftEnabled;
        fields.Opacity = fields.IsEnabled ? 1 : 0.5;
        if (!fields.IsEnabled)
        {
            statusText.Text = "";
            return;
        }

        statusText.Text = TryGetSpot(out ShiftSpot spot, out string error)
            ? $"{spot.X}, {spot.Z} will be at {spot.SpawnX}, {spot.SpawnZ}."
            : error;
    }
}
