using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Services;

/// <summary>
/// Shows a monitor's number in the bottom-left corner of that monitor for a few seconds,
/// like the "Identify" button in Windows Display settings.
/// </summary>
internal static class IdentifyOverlay
{
    public static void Show(MonitorInfo monitor, string? label = null)
    {
        double s = PhysicalPlacement.Scale(monitor);
        int size = (int)Math.Round(150 * s), margin = (int)Math.Round(48 * s);

        var content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = monitor.DisplayNumber.ToString(), FontSize = 72, FontWeight = FontWeights.SemiBold,
                                    Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = label ?? monitor.FriendlyName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                                    Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)),
                                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) },
                }
            }
        };

        var overlay = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Content = content,
        };
        overlay.Show();
        PhysicalPlacement.Place(overlay, monitor.WorkArea.Left + margin, monitor.WorkArea.Bottom - margin - size, size, size);

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { overlay.Close(); timer.Stop(); };
        timer.Start();
    }
}
