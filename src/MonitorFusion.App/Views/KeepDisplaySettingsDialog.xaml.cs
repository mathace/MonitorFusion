using System.Windows;
using System.Windows.Threading;
using MonitorFusion.Core;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

/// <summary>
/// Shown after a resolution change, like Windows Display settings: unless the user confirms
/// within the countdown, the previous mode comes back (a mode that leaves the screen black
/// can then never stick). DialogResult is true only for "Keep changes".
/// </summary>
public partial class KeepDisplaySettingsDialog : FluentWindow
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _secondsLeft;

    public KeepDisplaySettingsDialog(string modeDescription, int seconds = 15)
    {
        InitializeComponent();
        ModeText.Text = modeDescription;
        _secondsLeft = seconds;
        UpdateCountdown();

        _timer.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0) { _timer.Stop(); DialogResult = false; return; }
            UpdateCountdown();
        };
        Loaded += (_, _) => { _timer.Start(); Activate(); };
        Closed += (_, _) => _timer.Stop();
    }

    private void UpdateCountdown()
        => CountdownText.Text = _secondsLeft == 1
            ? Loc.F("Reverting to the previous settings in {0} second.", _secondsLeft)
            : Loc.F("Reverting to the previous settings in {0} seconds.", _secondsLeft);

    private void Keep_Click(object sender, RoutedEventArgs e) { _timer.Stop(); DialogResult = true; }

    private void Revert_Click(object sender, RoutedEventArgs e) { _timer.Stop(); DialogResult = false; }
}
