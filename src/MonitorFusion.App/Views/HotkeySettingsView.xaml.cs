using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>Global hotkey list. Shortcuts are recorded inline and applied immediately.</summary>
public partial class HotkeySettingsView : UserControl
{
    private HotkeySettings _settings = new();
    private List<HotkeyViewModel> _viewModels = new();
    private HotkeyViewModel? _editing;

    public HotkeySettingsView()
    {
        InitializeComponent();
        LoadSettings();
    }

    private void LoadSettings()
    {
        _settings = App.SettingsService.Load().Hotkeys ?? new HotkeySettings();
        _viewModels = _settings.Bindings.Select(b => new HotkeyViewModel(b)).ToList();
        HotkeysList.ItemsSource = _viewModels;
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not HotkeyViewModel vm) return;
        _editing = vm;
        EditTitle.Text = vm.ActionName;
        ListeningBox.Text = vm.IsBound ? vm.DisplayString : "";
        ErrorText.Visibility = Visibility.Collapsed;
        EditPanel.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => ListeningBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void HotkeyEnable_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle || toggle.Tag is not string actionId) return;
        var binding = _settings.Bindings.FirstOrDefault(b => b.Action == actionId);
        bool enabled = toggle.IsChecked == true;
        if (binding == null || binding.Enabled == enabled) return; // initial binding, nothing changed
        binding.Enabled = enabled;
        SaveAndApplySettings();
    }

    private void ListeningBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ListeningBox.Text)) ListeningBox.Text = Loc.T("Listening…");
    }

    private void ListeningBox_LostFocus(object sender, RoutedEventArgs e) { }

    private void ListeningBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape) { CloseEditor(); return; }

        // Wait for a non-modifier key
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        var modifiers = Keyboard.Modifiers;
        var modifierStr = new StringBuilder();
        if (modifiers.HasFlag(ModifierKeys.Control)) modifierStr.Append("Ctrl+");
        if (modifiers.HasFlag(ModifierKeys.Alt)) modifierStr.Append("Alt+");
        if (modifiers.HasFlag(ModifierKeys.Shift)) modifierStr.Append("Shift+");
        if (modifiers.HasFlag(ModifierKeys.Windows)) modifierStr.Append("Win+");

        string keyStr = key.ToString();
        if (key >= Key.D0 && key <= Key.D9) keyStr = keyStr.Replace("D", "");

        if (modifierStr.Length == 0)
        {
            ErrorText.Text = Loc.T("Add at least one modifier key (Ctrl, Alt, Shift or Win).");
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        ListeningBox.Text = modifierStr + keyStr;
        if (_editing != null)
        {
            _editing.Binding.Modifiers = modifierStr.ToString().TrimEnd('+');
            _editing.Binding.Key = keyStr;
            SaveAndApplySettings();
        }
        CloseEditor();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_editing == null) return;
        _editing.Binding.Modifiers = "";
        _editing.Binding.Key = "";
        SaveAndApplySettings();
        CloseEditor();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseEditor();

    private void CloseEditor()
    {
        _editing = null;
        EditPanel.Visibility = Visibility.Collapsed;
    }

    private void SaveAndApplySettings()
    {
        // Rebuild rows so the keycaps reflect the new binding
        HotkeysList.ItemsSource = null;
        HotkeysList.ItemsSource = _viewModels;

        var appSettings = App.SettingsService.Load();
        appSettings.Hotkeys = _settings;
        App.SettingsService.Save(appSettings);

        // Re-register hotkeys immediately — no restart needed
        if (Application.Current.MainWindow is MainWindow mainWindow)
            mainWindow.ReloadHotkeys();
    }
}

public class HotkeyViewModel
{
    public HotkeyBinding Binding { get; }

    public HotkeyViewModel(HotkeyBinding binding) => Binding = binding;

    public string ActionId => Binding.Action;

    public string ActionName => Binding.Action switch
    {
        "MoveWindowNextMonitor" => Loc.T("Move window to the next monitor"),
        "MoveWindowPrevMonitor" => Loc.T("Move window to the previous monitor"),
        "MaximizeWindow" => Loc.T("Maximize window"),
        "MinimizeWindow" => Loc.T("Minimize window"),
        "SpanWindow" => Loc.T("Stretch window across all monitors"),
        "CenterWindow" => Loc.T("Center window on its monitor"),
        "SaveWindowPositions" => Loc.T("Save window positions"),
        "RestoreWindowPositions" => Loc.T("Restore window positions"),
        "NextWallpaper" => Loc.T("Next wallpaper"),
        "ToggleFocusMode" => Loc.T("Turn focus mode on or off"),
        "MoveToZoneLeft" => Loc.T("Move window to the zone on the left"),
        "MoveToZoneRight" => Loc.T("Move window to the zone on the right"),
        "MoveToZoneUp" => Loc.T("Move window to the zone above"),
        "MoveToZoneDown" => Loc.T("Move window to the zone below"),
        "ToggleCursorLock" => Loc.T("Lock the mouse inside the active window, or release it"),
        "NextAudioOutput" => Loc.T("Switch to the next sound output"),
        "ToggleAlwaysOnTop" => Loc.T("Keep the active window on top, or stop"),
        "CycleTransparency" => Loc.T("Make the active window see-through (steps through 85, 70, 55 and 100 %)"),
        "MinimizeToTray" => Loc.T("Hide the active window into the notification area"),
        "ToggleRollUp" => Loc.T("Roll the active window up to its title bar, or unroll it"),
        "MirrorWindow" => Loc.T("Open a live mirror of the active window"),
        _ => Binding.Action
    };

    public bool IsBound => !string.IsNullOrEmpty(Binding.Key);

    /// <summary>The shortcut split into keys for keycap display, e.g. ["Ctrl", "Alt", "Right"].</summary>
    public IReadOnlyList<string> Keys => !IsBound
        ? Array.Empty<string>()
        : (string.IsNullOrEmpty(Binding.Modifiers) ? Binding.Key : $"{Binding.Modifiers}+{Binding.Key}")
            .Split('+', StringSplitOptions.RemoveEmptyEntries);

    public string DisplayString => string.Join(" + ", Keys);

    public bool IsEnabled
    {
        get => Binding.Enabled;
        set => Binding.Enabled = value;
    }
}
