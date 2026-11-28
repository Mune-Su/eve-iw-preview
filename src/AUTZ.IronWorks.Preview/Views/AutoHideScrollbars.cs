using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
namespace AUTZ.IronWorks.Preview.Views;
internal static class AutoHideScrollbars
{
    // Never recursively schedule another Loaded-priority operation when a template has no ScrollViewer.
    // The old retry loop could monopolize the UI dispatcher while restoring popouts at startup.
    public static void Attach(FrameworkElement element)
    {
        void Initialize()
        {
            var scroll = element as ScrollViewer ?? Find<ScrollViewer>(element);
            if (scroll is null) return; // Optional: not all controls expose a ScrollViewer.
            var bars = new List<ScrollBar>(FindAll<ScrollBar>(scroll));
            if (bars.Count == 0) return;
            var timer = new DispatcherTimer(DispatcherPriority.Background, element.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(1100) };
            void Set(double opacity) { foreach (var bar in bars) bar.Opacity = opacity; }
            void Reveal() { Set(1); timer.Stop(); timer.Start(); }
            timer.Tick += (_,_) => { timer.Stop(); Set(0); };
            scroll.ScrollChanged += (_,e) => { if (e.VerticalChange != 0 || e.HorizontalChange != 0) Reveal(); };
            scroll.PreviewMouseWheel += (_,_) => Reveal();
            scroll.PreviewMouseDown += (_,_) => Reveal();
            element.Unloaded += (_,_) => timer.Stop();
            Set(0);
        }
        // Exactly one deferred initialization. No repeated dispatch, no recursive retries.
        element.Dispatcher.BeginInvoke(new Action(Initialize), DispatcherPriority.Loaded);
    }
    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            var nested = Find<T>(child); if (nested is not null) return nested;
        }
        return null;
    }
    private static IEnumerable<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
