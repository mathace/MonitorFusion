using MonitorFusion.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MonitorFusion.App.Services;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace MonitorFusion.App.Views;

public partial class RemoteControlView : UserControl
{
    private bool _loading = true;

    public RemoteControlView()
    {
        InitializeComponent();
        var remote = App.SettingsService.Load().Remote;
        EnabledSwitch.IsChecked = remote.Enabled;
        PortBox.Text = remote.Port.ToString();
        Refresh();
        _loading = false;
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.Remote.Enabled = EnabledSwitch.IsChecked == true;
        App.SettingsService.Save(all);
        App.RemoteControlService.Configure();
        Refresh();
    }

    private void NewPin_Click(object sender, RoutedEventArgs e)
    {
        App.RemoteControlService.NewPinAndSignOutAll();
        Refresh();
        ShowStatus(Loc.T("New PIN"), Loc.T("Phones that were signed in need the new PIN."), InfoBarSeverity.Informational);
    }

    private void Port_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Port_Changed(sender, e);
    }

    private void Port_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        if (!int.TryParse(PortBox.Text.Trim(), out int port) || port < 1024 || port > 65535)
        {
            PortBox.Text = all.Remote.Port.ToString();
            ShowStatus(Loc.T("Port not changed"), Loc.T("Use a number between 1024 and 65535."), InfoBarSeverity.Warning);
            return;
        }
        if (port == all.Remote.Port) return;
        all.Remote.Port = port;
        App.SettingsService.Save(all);
        App.RemoteControlService.Configure();
        Refresh();
    }

    private void Refresh()
    {
        var remote = App.SettingsService.Load().Remote;
        PinText.Text = string.IsNullOrEmpty(remote.Pin) ? "––––––" : remote.Pin;

        AddressPanel.Children.Clear();
        var addresses = RemoteControlService.Addresses(remote.Port);
        if (addresses.Count == 0)
            AddressPanel.Children.Add(new TextBlock { Text = Loc.T("No home network found"), Style = (Style)FindResource("SecondaryText") });
        foreach (var a in addresses)
            AddressPanel.Children.Add(new TextBox
            {
                Text = a, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent,
                FontSize = 16, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
                HorizontalAlignment = HorizontalAlignment.Right,
            });

        if (remote.Enabled && !App.RemoteControlService.IsRunning && !string.IsNullOrEmpty(App.RemoteControlService.LastError))
            ShowStatus(Loc.T("Remote control could not start"), App.RemoteControlService.LastError, InfoBarSeverity.Error);

        DevicesPanel.Children.Clear();
        var devices = App.RemoteControlService.RecentDevices.OrderByDescending(d => d.Value).Take(8).ToList();
        if (devices.Count == 0)
            DevicesPanel.Children.Add(new TextBlock { Text = Loc.T("No phone has connected since MonitorFusion started."), Style = (Style)FindResource("SecondaryText"), Margin = new Thickness(4, 0, 0, 0) });
        foreach (var (device, when) in devices)
            DevicesPanel.Children.Add(new TextBlock { Text = $"{device}   {when:t}", Style = (Style)FindResource("SecondaryText"), Margin = new Thickness(4, 2, 0, 0) });
    }

    private void ShowStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }
}
