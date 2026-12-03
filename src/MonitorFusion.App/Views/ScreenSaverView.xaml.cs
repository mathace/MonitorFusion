using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

public partial class ScreenSaverView : UserControl
{
    private static readonly (ScreenSaverKind Kind, string Name)[] Kinds =
    {
        (ScreenSaverKind.Clock, "Clock"),
        (ScreenSaverKind.Black, "Black"),
        (ScreenSaverKind.Slideshow, "Picture slideshow"),
        (ScreenSaverKind.DimmedDesktop, "Dimmed desktop"),
        (ScreenSaverKind.Nothing, "Nothing (stays as it is)"),
    };

    private bool _loading = true;

    public ScreenSaverView()
    {
        InitializeComponent();
        var s = App.SettingsService.Load().ScreenSaver;
        EnabledSwitch.IsChecked = s.Enabled;
        IdleBox.Text = s.IdleMinutes.ToString();
        SkipFullScreenSwitch.IsChecked = s.SkipWhenFullScreen;
        LockSwitch.IsChecked = s.LockWhenItEnds;

        foreach (var monitor in App.MonitorService.GetAllMonitors())
            MonitorPanel.Children.Add(BuildMonitorCard(monitor, MonitorKey.TryGet(s.Monitors, monitor, out var c) ? c : new ScreenSaverMonitor()));
        _loading = false;
    }

    private void StartNow_Click(object sender, RoutedEventArgs e) => App.ScreenSaverService.Start();

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.ScreenSaver.Enabled = EnabledSwitch.IsChecked == true;
        all.ScreenSaver.IdleMinutes = int.TryParse(IdleBox.Text.Trim(), out int m) ? Math.Clamp(m, 1, 600) : 10;
        IdleBox.Text = all.ScreenSaver.IdleMinutes.ToString();
        all.ScreenSaver.SkipWhenFullScreen = SkipFullScreenSwitch.IsChecked == true;
        all.ScreenSaver.LockWhenItEnds = LockSwitch.IsChecked == true;
        App.SettingsService.Save(all);
        App.ScreenSaverService.Configure(all.ScreenSaver);
    }

    private FrameworkElement BuildMonitorCard(MonitorInfo monitor, ScreenSaverMonitor config)
    {
        var header = new StackPanel();
        header.Children.Add(new System.Windows.Controls.TextBlock { Text = $"{monitor.DisplayNumber}  {monitor.FriendlyName}", Style = (Style)FindResource("BodyTextBlockStyle") });
        var folderText = new System.Windows.Controls.TextBlock { Style = (Style)FindResource("SecondaryText"), TextTrimming = TextTrimming.CharacterEllipsis };
        header.Children.Add(folderText);

        var combo = new ComboBox { MinWidth = 200, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (kind, name) in Kinds) combo.Items.Add(new ComboBoxItem { Content = Loc.T(name), Tag = kind });
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().First(i => (ScreenSaverKind)i.Tag == config.Kind);
        var folderButton = new Wpf.Ui.Controls.Button { Content = Loc.T("Folder…"), Margin = new Thickness(8, 0, 0, 0) };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(combo);
        content.Children.Add(folderButton);

        void Refresh()
        {
            bool slides = config.Kind == ScreenSaverKind.Slideshow;
            folderButton.Visibility = slides ? Visibility.Visible : Visibility.Collapsed;
            folderText.Text = slides ? (string.IsNullOrEmpty(config.Folder) ? Loc.T("Choose a folder of pictures") : config.Folder) : string.Empty;
            folderText.Visibility = slides ? Visibility.Visible : Visibility.Collapsed;
        }
        void Save()
        {
            var all = App.SettingsService.Load();
            MonitorKey.Set(all.ScreenSaver.Monitors, monitor, config);
            App.SettingsService.Save(all);
            Refresh();
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            config.Kind = (ScreenSaverKind)((ComboBoxItem)combo.SelectedItem).Tag;
            Save();
        };
        folderButton.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Pictures for the slideshow") };
            if (dialog.ShowDialog() != true) return;
            config.Folder = dialog.FolderName;
            Save();
        };
        Refresh();

        return new CardControl
        {
            Margin = (Thickness)FindResource("CardSpacing"),
            Icon = new SymbolIcon(SymbolRegular.Desktop24) { FontSize = 24 },
            Header = header,
            Content = content,
        };
    }
}
