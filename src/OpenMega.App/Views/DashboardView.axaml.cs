using Avalonia.Controls;
using Avalonia.Threading;

namespace OpenMega.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        Carousel.SelectionChanged += (_, _) =>
        {
            var i = Carousel.SelectedIndex;
            if (i < 0) return;
            // Keep a couple of neighbours visible so the selection never hugs the screen edge.
            Dispatcher.UIThread.Post(() =>
            {
                Carousel.ScrollIntoView(Math.Min(i + 2, Carousel.ItemCount - 1));
                Carousel.ScrollIntoView(Math.Max(i - 2, 0));
                Carousel.ScrollIntoView(i);
            }, DispatcherPriority.Background);
        };
    }
}
