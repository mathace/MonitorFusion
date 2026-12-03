using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

public partial class DesktopIconsView : UserControl
{
    private bool _loading = true;

    public DesktopIconsView()
    {
        InitializeComponent();
        AutoRestoreSwitch.IsChecked = App.SettingsService.Load().DesktopIcons.AutoRestore;
        RefreshList();
        _loading = false;
    }

    private void AutoRestore_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.DesktopIcons.AutoRestore = AutoRestoreSwitch.IsChecked == true;
        App.SettingsService.Save(all);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0) name = $"Icons {DateTime.Now:yyyy-MM-dd HH:mm}";

        var layout = DesktopIconService.Capture(name);
        if (layout == null)
        {
            ShowStatus(Loc.T("Could not read the desktop"), Loc.T("The desktop icons are not available right now. Try again in a moment."), InfoBarSeverity.Error);
            return;
        }

        var all = App.SettingsService.Load();
        all.DesktopIcons.Saved.RemoveAll(l => l.Name == name);
        all.DesktopIcons.Saved.Add(layout);
        App.SettingsService.Save(all);
        NameBox.Text = string.Empty;
        RefreshList();
        ShowStatus(Loc.T("Arrangement saved"), Loc.F("{0} icons saved as “{1}”.", layout.Icons.Count, name), InfoBarSeverity.Success);
    }

    private void Restore(DesktopIconLayout layout)
    {
        var result = DesktopIconService.Restore(layout);
        if (result.AutoArrange)
            ShowStatus(Loc.T("Auto arrange is on"), Loc.T("Windows is arranging the icons itself. Right-click the desktop › View and turn off “Auto arrange icons”, then try again."), InfoBarSeverity.Warning);
        else if (!result.Done)
            ShowStatus(Loc.T("Could not move the icons"), Loc.T("The desktop icons are not available right now. Try again in a moment."), InfoBarSeverity.Error);
        else
            ShowStatus(Loc.T("Arrangement restored"),
                result.Missing > 0
                    ? Loc.F("{0} icons moved. {1} saved icons are no longer on the desktop.", result.Moved, result.Missing)
                    : result.Moved == 0 ? Loc.T("Every icon was already in place.") : Loc.F("{0} icons moved.", result.Moved),
                InfoBarSeverity.Success);
    }

    private void Delete(DesktopIconLayout layout)
    {
        var all = App.SettingsService.Load();
        all.DesktopIcons.Saved.RemoveAll(l => l.Name == layout.Name);
        App.SettingsService.Save(all);
        RefreshList();
    }

    private void RefreshList()
    {
        SavedPanel.Children.Clear();
        var saved = App.SettingsService.Load().DesktopIcons.Saved;
        NoneLabel.Visibility = saved.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var layout in saved.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var header = new StackPanel();
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = layout.Name, Style = (Style)FindResource("BodyTextBlockStyle") });
            header.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = Loc.F("{0} icons · saved {1:g}", layout.Icons.Count, layout.SavedAt),
                Style = (Style)FindResource("SecondaryText"),
            });

            var restore = new Wpf.Ui.Controls.Button { Content = Loc.T("Restore"), MinWidth = 96 };
            restore.Click += (_, _) => Restore(layout);
            var delete = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Transparent,
                Icon = new SymbolIcon(SymbolRegular.Delete24),
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = Loc.T("Delete"),
            };
            delete.Click += (_, _) => Delete(layout);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(restore);
            buttons.Children.Add(delete);

            SavedPanel.Children.Add(new CardControl
            {
                Margin = (Thickness)FindResource("CardSpacing"),
                Icon = new SymbolIcon(SymbolRegular.Grid24) { FontSize = 24 },
                Header = header,
                Content = buttons,
            });
        }
    }

    private void ShowStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }
}
