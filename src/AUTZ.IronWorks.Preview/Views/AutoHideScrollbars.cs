using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
namespace AUTZ.IronWorks.Preview.Views;
internal static class AutoHideScrollbars
{
    public static void Attach(FrameworkElement element)
    {
        var scroll = element as ScrollViewer ?? Find<ScrollViewer>(element);
        if (scroll is null) { element.Dispatcher.BeginInvoke(new Action(() => Attach(element)), DispatcherPriority.Loaded); return; }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        void Set(double opacity)
        {
            scroll.ApplyTemplate();
            foreach (var bar in FindAll<ScrollBar>(scroll)) bar.Opacity = opacity;
        }
        timer.Tick += (_,_) => { timer.Stop(); Set(0); };
        void Reveal()
        {
            Set(1); timer.Stop(); timer.Start();
        }
        scroll.ScrollChanged += (_,e) => { if (e.VerticalChange != 0 || e.HorizontalChange != 0) Reveal(); };
        scroll.PreviewMouseWheel += (_,_) => Reveal();
        scroll.PreviewMouseDown += (_,e) => { if (e.OriginalSource is ScrollBar) Reveal(); };
        scroll.Loaded += (_,_) => element.Dispatcher.BeginInvoke(new Action(() => Set(0)), DispatcherPriority.Loaded);
        element.Unloaded += (_,_) => timer.Stop();
        Set(0);
    }
    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if (child is T found) return found;
            var nested=Find<T>(child); if (nested is not null) return nested;
        }
        return null;
    }
    private static IEnumerable<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if (child is T found) yield return found;
            foreach(var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
