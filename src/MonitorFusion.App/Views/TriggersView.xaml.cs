using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

public partial class TriggersView : UserControl
{
    private bool _loading = true;

    public TriggersView()
    {
        InitializeComponent();
        EnabledSwitch.IsChecked = App.SettingsService.Load().Triggers.Enabled;
        Refresh();
        _loading = false;
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.Triggers.Enabled = EnabledSwitch.IsChecked == true;
        Save(all);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Edit(new TriggerRule(), isNew: true);

    private void Edit(TriggerRule rule, bool isNew)
    {
        var dialog = new TriggerEditorDialog(rule) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;
        var all = App.SettingsService.Load();
        int index = all.Triggers.Rules.FindIndex(r => r.Id == dialog.Result.Id);
        if (index >= 0) all.Triggers.Rules[index] = dialog.Result;
        else all.Triggers.Rules.Add(dialog.Result);
        Save(all);
    }

    private void Save(AppSettings all)
    {
        App.SettingsService.Save(all);
        App.TriggerService.Reload();
        Refresh();
    }

    private void Refresh()
    {
        RulesPanel.Children.Clear();
        var rules = App.SettingsService.Load().Triggers.Rules;
        NoneLabel.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var rule in rules)
        {
            var header = new StackPanel();
            header.Children.Add(new System.Windows.Controls.TextBlock { Text = rule.Name, Style = (Style)FindResource("BodyTextBlockStyle") });
            header.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = TriggerText.Summary(rule),
                Style = (Style)FindResource("SecondaryText"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var toggle = new ToggleSwitch { IsChecked = rule.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            string id = rule.Id;
            toggle.Click += (_, _) =>
            {
                var all = App.SettingsService.Load();
                var r = all.Triggers.Rules.FirstOrDefault(x => x.Id == id);
                if (r != null) r.Enabled = toggle.IsChecked == true;
                Save(all);
            };

            var edit = new Wpf.Ui.Controls.Button { Content = Loc.T("Edit"), MinWidth = 80 };
            edit.Click += (_, _) => Edit(rule, isNew: false);
            var run = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Transparent, Icon = new SymbolIcon(SymbolRegular.Play24),
                ToolTip = Loc.T("Run now on every matching window"), Margin = new Thickness(8, 0, 0, 0),
            };
            run.Click += async (_, _) => await App.TriggerService.RunNowAsync(rule);
            var delete = new Wpf.Ui.Controls.Button
            {
                Appearance = ControlAppearance.Transparent, Icon = new SymbolIcon(SymbolRegular.Delete24),
                ToolTip = Loc.T("Delete"), Margin = new Thickness(4, 0, 0, 0),
            };
            delete.Click += async (_, _) =>
            {
                if (!await Services.Dialogs.ConfirmAsync("Delete trigger", Loc.F("“{0}” will be deleted.", rule.Name), "Delete")) return;
                var all = App.SettingsService.Load();
                all.Triggers.Rules.RemoveAll(x => x.Id == id);
                Save(all);
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(toggle);
            buttons.Children.Add(edit);
            buttons.Children.Add(run);
            buttons.Children.Add(delete);

            RulesPanel.Children.Add(new CardControl
            {
                Margin = (Thickness)FindResource("CardSpacing"),
                Icon = new SymbolIcon(SymbolRegular.Flash24) { FontSize = 24 },
                Header = header,
                Content = buttons,
            });
        }
    }
}
