using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

public partial class MouseSettingsView : UserControl
{
    private bool _loading = true;

    public MouseSettingsView()
    {
        InitializeComponent();
        var all = App.SettingsService.Load();
        var settings = all.Mouse;

        foreach (ComboBoxItem item in CrossingCombo.Items)
            if ((string)item.Tag == settings.EdgeCrossing.ToString()) CrossingCombo.SelectedItem = item;
        WrapHorizontalSwitch.IsChecked = settings.WrapHorizontal;
        WrapVerticalSwitch.IsChecked = settings.WrapVertical;

        var binding = all.Hotkeys.Bindings.FirstOrDefault(b => b.Action == "ToggleCursorLock");
        LockShortcutText.Text = binding != null && binding.Enabled && !string.IsNullOrEmpty(binding.Key)
            ? $"{binding.Modifiers}+{binding.Key}"
            : Loc.T("Set a shortcut on the Hotkeys page");

        UpdateDescription(settings.EdgeCrossing);
        _loading = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        if (CrossingCombo.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<EdgeCrossingMode>(tag, out var mode))
            all.Mouse.EdgeCrossing = mode;
        all.Mouse.WrapHorizontal = WrapHorizontalSwitch.IsChecked == true;
        all.Mouse.WrapVertical = WrapVerticalSwitch.IsChecked == true;
        App.SettingsService.Save(all);
        App.CursorService.Configure(all.Mouse);
        UpdateDescription(all.Mouse.EdgeCrossing);
    }

    private void UpdateDescription(EdgeCrossingMode mode) => CrossingDescription.Text = mode switch
    {
        EdgeCrossingMode.Jump => Loc.T("Where a neighbouring monitor is shorter, the pointer goes across to its nearest point instead of stopping at the edge"),
        EdgeCrossingMode.Scale => Loc.T("Monitors of different heights line up top to top and bottom to bottom, so the pointer keeps its relative height"),
        _ => Loc.T("The pointer stops wherever a monitor has no neighbour"),
    };
}
