using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorFusion.App.Services;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

public partial class MonitorsView : UserControl
{
    public MonitorsView()
    {
        InitializeComponent();
        ArrangementHost.SizeChanged += (_, _) => DrawArrangement();
    }

    private List<MonitorInfo> _monitors = new();

    private void OnLoaded(object sender, RoutedEventArgs e) => Refresh();

    public void Refresh()
    {
        _monitors = App.MonitorService.GetAllMonitors();
        MonitorList.ItemsSource = _monitors;
        DrawArrangement();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>Draws the monitors to scale at their virtual-desktop positions, like Windows Display settings.</summary>
    private void DrawArrangement()
    {
        ArrangementCanvas.Children.Clear();
        if (_monitors.Count == 0 || ArrangementHost.ActualWidth <= 0) return;

        int minX = _monitors.Min(m => m.Bounds.Left), minY = _monitors.Min(m => m.Bounds.Top);
        int maxX = _monitors.Max(m => m.Bounds.Right), maxY = _monitors.Max(m => m.Bounds.Bottom);
        double availW = ArrangementHost.ActualWidth, availH = ArrangementHost.ActualHeight;
        double scale = Math.Min(availW / (maxX - minX), availH / (maxY - minY));
        double offX = (availW - (maxX - minX) * scale) / 2, offY = (availH - (maxY - minY) * scale) / 2;
        const double gap = 3; // visual separation between touching monitors

        foreach (var m in _monitors)
        {
            var tile = new Border
            {
                Width = Math.Max(0, m.Bounds.Width * scale - gap),
                Height = Math.Max(0, m.Bounds.Height * scale - gap),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(m.IsPrimary ? 2 : 1),
                Child = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        Themed(new TextBlock { Text = m.DisplayNumber.ToString(), FontSize = 28, FontWeight = FontWeights.SemiBold,
                                               HorizontalAlignment = HorizontalAlignment.Center }, "TextFillColorPrimaryBrush"),
                        Themed(new TextBlock { Text = $"{m.Width} × {m.Height}", FontSize = 12,
                                               HorizontalAlignment = HorizontalAlignment.Center }, "TextFillColorSecondaryBrush"),
                    }
                }
            };
            tile.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, m.IsPrimary ? "AccentFillColorDefaultBrush" : "ControlStrokeColorSecondaryBrush");
            ToolTipService.SetToolTip(tile, m.IsPrimary ? Loc.F("{0} (primary)", m.FriendlyName) : m.FriendlyName);

            Canvas.SetLeft(tile, offX + (m.Bounds.Left - minX) * scale + gap / 2);
            Canvas.SetTop(tile, offY + (m.Bounds.Top - minY) * scale + gap / 2);
            ArrangementCanvas.Children.Add(tile);
        }
    }

    private static T Themed<T>(T element, string brushKey) where T : TextBlock
    {
        element.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return element;
    }

    /// <summary>Shows each monitor's number in its bottom-left corner for a few seconds, like Windows "Identify".</summary>
    private void IdentifyMonitors_Click(object sender, RoutedEventArgs e)
    {
        foreach (var monitor in App.MonitorService.GetAllMonitors())
            IdentifyOverlay.Show(monitor);
    }

    private static MainWindow? GetMainWindow() =>
        Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();

    private void SavePositions_Click(object sender, RoutedEventArgs e) =>
        GetMainWindow()?.SavePositions_Click(sender, e);

    private void RestorePositions_Click(object sender, RoutedEventArgs e) =>
        GetMainWindow()?.RestorePositions_Click(sender, e);

    private void NextWallpaper_Click(object sender, RoutedEventArgs e) =>
        GetMainWindow()?.NextWallpaper_Click(sender, e);
}
