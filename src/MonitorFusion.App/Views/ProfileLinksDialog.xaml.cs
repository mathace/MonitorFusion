using MonitorFusion.Core;
using System.Windows;
using System.Windows.Controls;
using MonitorFusion.Core.Services;
using Wpf.Ui.Controls;

namespace MonitorFusion.App.Views;

/// <summary>Chooses what a display profile switches along with the displays.</summary>
public partial class ProfileLinksDialog : FluentWindow
{
    private const string DontChange = "Don't change";
    private readonly string _profileName;

    public ProfileLinksDialog(string profileName)
    {
        InitializeComponent();
        _profileName = profileName;
        HeadingText.Text = Loc.F("When “{0}” is applied", profileName);

        var settings = App.SettingsService.Load();
        var profile = settings.MonitorProfiles.First(p => p.Name == profileName);

        // Sound outputs (a linked output that is unplugged right now is still shown)
        AudioCombo.Items.Add(new ComboBoxItem { Content = Loc.T(DontChange), Tag = null });
        var outputs = AudioDeviceService.GetOutputs();
        foreach (var output in outputs)
            AudioCombo.Items.Add(new ComboBoxItem { Content = output.Name, Tag = output });
        if (!string.IsNullOrEmpty(profile.LinkedAudioDeviceId) &&
            AudioDeviceService.Find(outputs, profile.LinkedAudioDeviceId, profile.LinkedAudioDeviceName) == null)
            AudioCombo.Items.Add(new ComboBoxItem
            {
                Content = Loc.F("{0} (not connected)", profile.LinkedAudioDeviceName ?? Loc.T("Unknown output")),
                Tag = new AudioOutput(profile.LinkedAudioDeviceId, profile.LinkedAudioDeviceName ?? string.Empty, false),
            });
        Select(AudioCombo, i => i.Tag is AudioOutput o &&
            (o.Id == profile.LinkedAudioDeviceId || (!string.IsNullOrEmpty(profile.LinkedAudioDeviceName) && o.Name == profile.LinkedAudioDeviceName)));

        FillNames(WallpaperCombo, settings.WallpaperProfiles.Select(p => p.Name), profile.LinkedWallpaperProfile);
        FillNames(IconsCombo, settings.DesktopIcons.Saved.Select(l => l.Name), profile.LinkedIconLayout);
    }

    private static void FillNames(ComboBox combo, IEnumerable<string> names, string? current)
    {
        combo.Items.Add(new ComboBoxItem { Content = Loc.T(DontChange), Tag = null });
        foreach (var name in names)
            combo.Items.Add(new ComboBoxItem { Content = name, Tag = name });
        Select(combo, i => i.Tag is string s && s == current);
    }

    private static void Select(ComboBox combo, Func<ComboBoxItem, bool> match)
    {
        combo.SelectedIndex = 0;
        foreach (ComboBoxItem item in combo.Items)
            if (match(item)) { combo.SelectedItem = item; break; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        var profile = settings.MonitorProfiles.FirstOrDefault(p => p.Name == _profileName);
        if (profile != null)
        {
            var audio = (AudioCombo.SelectedItem as ComboBoxItem)?.Tag as AudioOutput;
            profile.LinkedAudioDeviceId = audio?.Id;
            profile.LinkedAudioDeviceName = audio?.Name;
            profile.LinkedWallpaperProfile = (WallpaperCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            profile.LinkedIconLayout = (IconsCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            App.SettingsService.Save(settings);
        }
        DialogResult = true;
        Close();
    }
}
