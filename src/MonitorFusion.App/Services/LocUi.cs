using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using MonitorFusion.Core;

namespace MonitorFusion.App.Services;

/// <summary>
/// Translates finished controls: when any element is loaded, its own English texts (text,
/// content, header, tooltip, title, switch labels, placeholder) are swapped for the current
/// language's. XAML and code keep English texts; texts that change after loading go through
/// <see cref="Loc.T"/> in code.
/// </summary>
internal static class LocUi
{
    public static void Install()
    {
        if (!Loc.IsActive) return;
        // WPF raises Loaded only on elements that have a Loaded handler of their own, so the
        // first layout is the hook: every element that gets a size raises SizeChanged, including
        // ones in menus and popups and ones shown later (a collapsed element has no size).
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) =>
        {
            if (e.PreviousSize.Width == 0 || e.PreviousSize.Height == 0) Translate(s as FrameworkElement);
        }), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Translate(s as FrameworkElement)), handledEventsToo: true);
    }

    /// <summary>Translates one element's own texts (not its children: they are loaded too).</summary>
    public static void Translate(FrameworkElement? e)
    {
        if (e == null) return;
        switch (e)
        {
            case TextBlock tb:
                if (IsBound(tb, TextBlock.TextProperty)) break;
                if (tb.Inlines.Count <= 1)
                    Swap(tb.Text, t => tb.Text = t);
                else
                    foreach (var run in tb.Inlines.OfType<Run>().ToList())
                        if (!IsBound(run, Run.TextProperty)) Swap(run.Text, t => run.Text = t);
                break;
            case ComboBox combo:
                foreach (var item in combo.Items.OfType<ComboBoxItem>()) SwapContent(item);
                break;
            case HeaderedContentControl hcc:
                SwapHeader(hcc, HeaderedContentControl.HeaderProperty, hcc.Header);
                SwapContent(hcc);
                break;
            case HeaderedItemsControl hic:   // MenuItem
                SwapHeader(hic, HeaderedItemsControl.HeaderProperty, hic.Header);
                break;
            case Wpf.Ui.Controls.CardControl card:
                SwapHeader(card, Wpf.Ui.Controls.CardControl.HeaderProperty, card.Header);
                SwapContent(card);
                break;
            case Wpf.Ui.Controls.ToggleSwitch sw:
                if (sw.OnContent is string on) Swap(on, t => sw.OnContent = t);
                if (sw.OffContent is string off) Swap(off, t => sw.OffContent = t);
                SwapContent(sw);
                break;
            case Wpf.Ui.Controls.InfoBar info:
                Swap(info.Title, t => info.Title = t);
                Swap(info.Message, t => info.Message = t);
                break;
            case Wpf.Ui.Controls.TextBox box:
                Swap(box.PlaceholderText, t => box.PlaceholderText = t);
                break;
            case Wpf.Ui.Controls.TitleBar bar:
                if (bar.Title is string title) Swap(title, t => bar.Title = t);
                break;
            case Window w:
                if (!IsBound(w, Window.TitleProperty)) Swap(w.Title, t => w.Title = t);
                break;
            case ContentControl cc:
                SwapContent(cc);
                break;
        }
        if (e.ToolTip is string tip && !IsBound(e, FrameworkElement.ToolTipProperty)) Swap(tip, t => e.ToolTip = t);
    }

    private static void SwapContent(ContentControl c)
    {
        if (c.Content is string s && !IsBound(c, ContentControl.ContentProperty)) Swap(s, t => c.Content = t);
    }

    private static void SwapHeader(DependencyObject d, DependencyProperty p, object? header)
    {
        if (header is string s && !IsBound(d, p)) Swap(s, t => d.SetValue(p, t));
    }

    private static void Swap(string? text, Action<string> set)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (Loc.TryTranslate(text, out var t)) set(t);
    }

    private static bool IsBound(DependencyObject d, DependencyProperty p) => BindingOperations.IsDataBound(d, p);
}
