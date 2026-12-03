using MonitorFusion.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using TriggerAction = MonitorFusion.Core.Models.TriggerAction;

namespace MonitorFusion.App.Views;

/// <summary>Edits one trigger: the event, which windows or programs it is about, and the steps it runs.</summary>
public partial class TriggerEditorDialog : FluentWindow
{
    private readonly TriggerRule _rule;
    private readonly List<MonitorInfo> _monitors = App.MonitorService.GetAllMonitors();
    private readonly AppSettings _settings = App.SettingsService.Load();
    private readonly List<AudioOutput> _outputs = AudioDeviceService.GetOutputs();

    public TriggerRule Result => _rule;

    public TriggerEditorDialog(TriggerRule rule)
    {
        InitializeComponent();
        // Work on a copy, so Cancel leaves the saved rule untouched.
        _rule = System.Text.Json.JsonSerializer.Deserialize<TriggerRule>(System.Text.Json.JsonSerializer.Serialize(rule))!;

        NameBox.Text = _rule.Name;
        foreach (var (e, name) in TriggerText.Events)
            EventCombo.Items.Add(new ComboBoxItem { Content = name, Tag = e });
        EventCombo.SelectedItem = EventCombo.Items.Cast<ComboBoxItem>().First(i => (TriggerEvent)i.Tag == _rule.Event);

        ProfileCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Any profile"), Tag = string.Empty });
        foreach (var p in _settings.MonitorProfiles)
            ProfileCombo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
        ProfileCombo.SelectedItem = ProfileCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _rule.DisplayProfile) ?? ProfileCombo.Items[0];
        TimerBox.Text = _rule.TimerMinutes.ToString();
        IdleBox.Text = _rule.IdleMinutes.ToString();
        CommandLineBox.Text = _rule.CommandLine;

        ProcessBox.Text = _rule.ProcessName;
        TitleBox.Text = _rule.WindowTitle;
        ClassBox.Text = _rule.WindowClass;
        OnceCheck.IsChecked = _rule.OncePerWindow;
        FillWindowPicker();

        foreach (var action in _rule.Actions) ActionsPanel.Children.Add(BuildActionRow(action));
        if (_rule.Actions.Count == 0) AddAction(new TriggerAction { Type = TriggerActionType.MoveToPart });
        UpdateEventControls();
    }

    // ── Event and filters ───────────────────────────────────────────────────

    private TriggerEvent SelectedEvent => EventCombo.SelectedItem is ComboBoxItem { Tag: TriggerEvent e } ? e : TriggerEvent.WindowOpened;

    private void Event_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded || ProfilePanel != null) UpdateEventControls();
    }

    private void UpdateEventControls()
    {
        var e = SelectedEvent;
        bool windowEvent = TriggerRule.IsWindowEvent(e);
        bool programEvent = e is TriggerEvent.ProgramStarted or TriggerEvent.ProgramExited;

        ProfilePanel.Visibility = e == TriggerEvent.DisplayProfileApplied ? Visibility.Visible : Visibility.Collapsed;
        TimerPanel.Visibility = e == TriggerEvent.Timer ? Visibility.Visible : Visibility.Collapsed;
        IdlePanel.Visibility = e is TriggerEvent.SystemIdle or TriggerEvent.SystemActive ? Visibility.Visible : Visibility.Collapsed;
        OnceCheck.Visibility = e is TriggerEvent.WindowFocused or TriggerEvent.WindowMinimized ? Visibility.Visible : Visibility.Collapsed;

        TitleLabel.Visibility = TitleBox.Visibility = ClassLabel.Visibility = ClassBox.Visibility =
            programEvent ? Visibility.Collapsed : Visibility.Visible;

        (FilterHeading.Text, FilterHint.Text) = e switch
        {
            _ when windowEvent => (Loc.T("Which windows"), Loc.T("Only windows that match everything filled in here. The steps act on that window.")),
            _ when programEvent => (Loc.T("Which program"), Loc.T("The steps that act on windows use every open window of this program.")),
            _ => (Loc.T("Windows to act on"), Loc.T("Steps that move or change windows act on every open window that matches. Leave empty when the steps do not need a window.")),
        };
    }

    /// <summary>Open windows, to fill the filters from one with a click.</summary>
    private void FillWindowPicker()
    {
        PickCombo.Items.Add(new ComboBoxItem { Content = Loc.T("Choose an open window…"), Tag = null });
        var seen = new HashSet<string>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
            string title = WindowTools.Title(hwnd);
            if (string.IsNullOrWhiteSpace(title) || WindowPlacementHelper.IsCloaked(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == Environment.ProcessId) return true;
            string process;
            try { using var p = Process.GetProcessById((int)pid); process = p.ProcessName; } catch { return true; }
            string cls = WindowTools.ClassName(hwnd);
            if (cls is "Progman" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow") return true;
            if (!seen.Add(process + "|" + title)) return true;
            PickCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{process}  —  {(title.Length > 70 ? title[..67] + "…" : title)}",
                Tag = (process, title, cls),
            });
            return true;
        }, IntPtr.Zero);
        PickCombo.SelectedIndex = 0;
    }

    private void Pick_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PickCombo.SelectedItem is not ComboBoxItem { Tag: ValueTuple<string, string, string> w }) return;
        ProcessBox.Text = w.Item1;
        ClassBox.Text = w.Item3;
        // The title often changes (tables, documents): keep it only when nothing else identifies the window.
        if (string.IsNullOrWhiteSpace(TitleBox.Text) && string.IsNullOrWhiteSpace(w.Item1)) TitleBox.Text = w.Item2;
        if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == "New trigger") NameBox.Text = w.Item1;
    }

    // ── Steps ───────────────────────────────────────────────────────────────

    private void AddAction_Click(object sender, RoutedEventArgs e) => AddAction(new TriggerAction { Type = TriggerActionType.Maximize });

    private void AddAction(TriggerAction action)
    {
        _rule.Actions.Add(action);
        ActionsPanel.Children.Add(BuildActionRow(action));
    }

    private FrameworkElement BuildActionRow(TriggerAction action)
    {
        var card = new Border { Style = (Style)FindResource("SurfaceCard"), Padding = new Thickness(12) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.Child = grid;

        var type = new ComboBox { VerticalAlignment = VerticalAlignment.Top };
        foreach (var (t, name) in TriggerText.Actions)
            type.Items.Add(new ComboBoxItem { Content = name, Tag = t });
        type.SelectedItem = type.Items.Cast<ComboBoxItem>().First(i => (TriggerActionType)i.Tag == action.Type);
        grid.Children.Add(type);

        var parameters = new WrapPanel { Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(parameters, 1);
        grid.Children.Add(parameters);

        var remove = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = new SymbolIcon(SymbolRegular.Delete24),
            ToolTip = Loc.T("Remove this step"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        remove.Click += (_, _) =>
        {
            _rule.Actions.Remove(action);
            ActionsPanel.Children.Remove(card);
        };
        Grid.SetColumn(remove, 2);
        grid.Children.Add(remove);

        void Rebuild()
        {
            parameters.Children.Clear();
            BuildParameters(action, parameters);
        }
        type.SelectionChanged += (_, _) =>
        {
            action.Type = (TriggerActionType)((ComboBoxItem)type.SelectedItem).Tag;
            if (action.Type == TriggerActionType.SetOpacity && (action.Number < 10 || action.Number > 100)) action.Number = 80;
            if (action.Type == TriggerActionType.Wait && action.Number < 50) action.Number = 500;
            if (action.Type is TriggerActionType.MoveToPart or TriggerActionType.MoveToZone && action.Number < 1) action.Number = 1;
            Rebuild();
        };
        Rebuild();
        return card;
    }

    private void BuildParameters(TriggerAction a, Panel panel)
    {
        switch (a.Type)
        {
            case TriggerActionType.MoveToMonitor:
            case TriggerActionType.TurnMonitorOff:
            case TriggerActionType.MakeMainMonitor:
                panel.Children.Add(MonitorPicker(a));
                break;
            case TriggerActionType.TurnMonitorOn:
                panel.Children.Add(MonitorPicker(a, includeTurnedOff: true));
                break;
            case TriggerActionType.MoveToPart:
                panel.Children.Add(MonitorPicker(a));
                panel.Children.Add(Label("part"));
                panel.Children.Add(NumberBox(a.Number, v => a.Number = Math.Max(1, v)));
                panel.Children.Add(Hint("1 = leftmost"));
                break;
            case TriggerActionType.MoveToZone:
                panel.Children.Add(MonitorPicker(a));
                panel.Children.Add(Label("zone"));
                panel.Children.Add(NumberBox(a.Number, v => a.Number = Math.Max(1, v)));
                break;
            case TriggerActionType.SetPosition:
                panel.Children.Add(MonitorPicker(a));
                panel.Children.Add(Label("x")); panel.Children.Add(NumberBox(a.X, v => a.X = v));
                panel.Children.Add(Label("y")); panel.Children.Add(NumberBox(a.Y, v => a.Y = v));
                panel.Children.Add(Label("w")); panel.Children.Add(NumberBox(a.Width, v => a.Width = v));
                panel.Children.Add(Label("h")); panel.Children.Add(NumberBox(a.Height, v => a.Height = v));
                panel.Children.Add(Hint("pixels, from the top-left of the monitor's usable area"));
                break;
            case TriggerActionType.SetOpacity:
                panel.Children.Add(NumberBox(a.Number, v => a.Number = Math.Clamp(v, 10, 100)));
                panel.Children.Add(Hint("% opaque"));
                break;
            case TriggerActionType.Wait:
                panel.Children.Add(NumberBox(a.Number, v => a.Number = Math.Max(0, v)));
                panel.Children.Add(Hint("milliseconds"));
                break;
            case TriggerActionType.ApplyDisplayProfile:
                panel.Children.Add(NamePicker(a, _settings.MonitorProfiles.Select(p => p.Name)));
                break;
            case TriggerActionType.RestoreDesktopIcons:
                panel.Children.Add(NamePicker(a, _settings.DesktopIcons.Saved.Select(l => l.Name)));
                break;
            case TriggerActionType.RestoreWindowLayout:
                panel.Children.Add(NamePicker(a, _settings.WindowProfiles.Select(l => l.Name)));
                break;
            case TriggerActionType.SetSoundOutput:
            {
                var combo = new ComboBox { MinWidth = 260 };
                foreach (var o in _outputs) combo.Items.Add(new ComboBoxItem { Content = o.Name, Tag = o });
                combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((AudioOutput)i.Tag).Id == a.Extra || ((AudioOutput)i.Tag).Name == a.Text);
                combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is ComboBoxItem { Tag: AudioOutput o }) { a.Extra = o.Id; a.Text = o.Name; } };
                if (combo.SelectedItem == null && combo.Items.Count > 0) combo.SelectedIndex = 0;
                panel.Children.Add(combo);
                break;
            }
            case TriggerActionType.ShowNotification:
                panel.Children.Add(TextField(a.Text, 300, "Message", v => a.Text = v));
                break;
            case TriggerActionType.RunProgram:
                panel.Children.Add(TextField(a.Text, 230, "Program or file", v => a.Text = v));
                panel.Children.Add(TextField(a.Extra, 120, "Arguments", v => a.Extra = v));
                break;
        }
    }

    private ComboBox MonitorPicker(TriggerAction a, bool includeTurnedOff = false)
    {
        var combo = new ComboBox { MinWidth = 210, Margin = new Thickness(0, 0, 6, 4) };
        foreach (var m in _monitors)
            combo.Items.Add(new ComboBoxItem { Content = $"{m.DisplayNumber}  {m.FriendlyName}", Tag = (MonitorKey.For(m), m.FriendlyName, m.IsPrimary) });
        if (includeTurnedOff)
            foreach (var t in _settings.TurnedOffMonitors)
                combo.Items.Add(new ComboBoxItem { Content = Loc.F("{0} (turned off)", t.Name), Tag = (string.IsNullOrEmpty(t.StableId) ? t.DeviceName : t.StableId, t.Name, false) });
        var items = combo.Items.Cast<ComboBoxItem>().ToList();
        combo.SelectedItem = items.FirstOrDefault(i => (((string, string, bool))i.Tag).Item1 == a.Monitor)
                             ?? items.FirstOrDefault(i => (((string, string, bool))i.Tag).Item2 == a.MonitorName && a.MonitorName != "")
                             ?? items.FirstOrDefault(i => (((string, string, bool))i.Tag).Item3)
                             ?? items.FirstOrDefault();
        void Store() { if (combo.SelectedItem is ComboBoxItem { Tag: ValueTuple<string, string, bool> m }) { a.Monitor = m.Item1; a.MonitorName = m.Item2; } }
        combo.SelectionChanged += (_, _) => Store();
        Store();
        return combo;
    }

    private static ComboBox NamePicker(TriggerAction a, IEnumerable<string> names)
    {
        var combo = new ComboBox { MinWidth = 260 };
        foreach (var n in names) combo.Items.Add(new ComboBoxItem { Content = n, Tag = n });
        if (combo.Items.Count == 0) combo.Items.Add(new ComboBoxItem { Content = Loc.T("None saved yet"), Tag = string.Empty, IsEnabled = false });
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == a.Text) ?? combo.Items[0];
        void Store() { if (combo.SelectedItem is ComboBoxItem { Tag: string n }) a.Text = n; }
        combo.SelectionChanged += (_, _) => Store();
        Store();
        return combo;
    }

    private static TextBox NumberBox(int value, Action<int> set)
    {
        var box = new TextBox { Width = 72, Text = value.ToString(), Margin = new Thickness(0, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center };
        box.TextChanged += (_, _) => { if (int.TryParse(box.Text.Trim(), out int v)) set(v); };
        return box;
    }

    private static Wpf.Ui.Controls.TextBox TextField(string value, double width, string placeholder, Action<string> set)
    {
        var box = new Wpf.Ui.Controls.TextBox { Width = width, Text = value, PlaceholderText = Loc.T(placeholder), Margin = new Thickness(0, 0, 6, 4) };
        box.TextChanged += (_, _) => set(box.Text);
        return box;
    }

    private TextBlock Label(string text) => new()
    {
        Text = Loc.T(text), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 4),
    };

    private TextBlock Hint(string text) => new()
    {
        Text = Loc.T(text), Style = (Style)FindResource("SecondaryText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 4),
    };

    // ── Save / run ──────────────────────────────────────────────────────────

    private void Collect()
    {
        _rule.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? "Trigger" : NameBox.Text.Trim();
        _rule.Event = SelectedEvent;
        _rule.ProcessName = ProcessBox.Text.Trim();
        bool programEvent = _rule.Event is TriggerEvent.ProgramStarted or TriggerEvent.ProgramExited;
        _rule.WindowTitle = programEvent ? string.Empty : TitleBox.Text.Trim();
        _rule.WindowClass = programEvent ? string.Empty : ClassBox.Text.Trim();
        _rule.DisplayProfile = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
        _rule.TimerMinutes = int.TryParse(TimerBox.Text.Trim(), out int m) ? Math.Clamp(m, 1, 1440) : 30;
        _rule.IdleMinutes = int.TryParse(IdleBox.Text.Trim(), out int idle) ? Math.Clamp(idle, 1, 1440) : 10;
        _rule.CommandLine = CommandLineBox.Text.Trim();
        _rule.OncePerWindow = OnceCheck.IsChecked == true;
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        Collect();
        await App.TriggerService.RunNowAsync(_rule);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Collect();
        DialogResult = true;
        Close();
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    private const uint GW_OWNER = 4;
}
