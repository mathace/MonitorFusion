using MonitorFusion.Core;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

public partial class WindowToolsView : UserControl
{
    private static readonly (string Action, string Title, string Description, SymbolRegular Icon)[] Tools =
    {
        ("ToggleAlwaysOnTop", "Always on top", "Keeps the window above all others; press again to stop", SymbolRegular.Pin24),
        ("CycleTransparency", "See-through", "Steps through 85, 70 and 55 % opacity and back to solid", SymbolRegular.Blur24),
        ("MinimizeToTray", "Hide to the notification area", "The window leaves the taskbar; click its icon next to the clock to bring it back", SymbolRegular.ArrowDownload24),
        ("ToggleRollUp", "Roll up", "Shrinks the window to its title bar; press again to unroll", SymbolRegular.ArrowCollapseAll24),
        ("MirrorWindow", "Live mirror", "Opens a live copy of the window that you can put on another monitor. Double-click it to switch to the window.", SymbolRegular.CopySelect20),
    };

    private bool _loading = true;

    public WindowToolsView()
    {
        InitializeComponent();
        var all = App.SettingsService.Load();
        HighlightSwitch.IsChecked = all.WindowTools.HighlightActiveWindow;
        ReadoutSwitch.IsChecked = all.WindowTools.ShowMoveSizeReadout;
        DialogsSwitch.IsChecked = all.WindowTools.DialogsFollowParent;
        foreach (ComboBoxItem item in AltTabCombo.Items)
            if ((string)item.Tag == all.WindowTools.AltTab.ToString()) AltTabCombo.SelectedItem = item;
        AltTabPartsSwitch.IsChecked = all.WindowTools.AltTabPartsAsMonitors;

        foreach (var (action, title, description, icon) in Tools)
        {
            var binding = all.Hotkeys.Bindings.FirstOrDefault(b => b.Action == action);
            string shortcut = binding != null && binding.Enabled && !string.IsNullOrEmpty(binding.Key)
                ? $"{binding.Modifiers}+{binding.Key}" : Loc.T("No shortcut");

            var header = new StackPanel();
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = Loc.T(title), Style = (Style)FindResource("BodyTextBlockStyle") });
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = Loc.T(description), Style = (Style)FindResource("SecondaryText") });
            ShortcutPanel.Children.Add(new CardControl
            {
                Margin = (Thickness)FindResource("CardSpacing"),
                Icon = new SymbolIcon(icon) { FontSize = 24 },
                Header = header,
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = shortcut,
                    Style = (Style)FindResource("MonoText"),
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }
        _loading = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.WindowTools.HighlightActiveWindow = HighlightSwitch.IsChecked == true;
        all.WindowTools.ShowMoveSizeReadout = ReadoutSwitch.IsChecked == true;
        all.WindowTools.DialogsFollowParent = DialogsSwitch.IsChecked == true;
        if (AltTabCombo.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<MonitorFusion.Core.Services.AltTabMode>(tag, out var mode))
            all.WindowTools.AltTab = mode;
        all.WindowTools.AltTabPartsAsMonitors = AltTabPartsSwitch.IsChecked == true;
        App.SettingsService.Save(all);
        App.WindowWatcher.Configure(all.WindowTools);
        App.AltTabService.Configure(all.WindowTools);
    }
}
