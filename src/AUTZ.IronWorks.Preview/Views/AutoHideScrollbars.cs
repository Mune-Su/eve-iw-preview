using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace AUTZ.IronWorks.Preview.Views;

internal static class AutoHideScrollbars
{
    private static readonly ConditionalWeakTable<ScrollViewer, ScrollBarHider> Attached = new();

    // One deferred initialization per element. Never recursively dispatch another Loaded-priority
    // operation; the old retry loop could monopolize the UI dispatcher while restoring popouts.
    public static void Attach(FrameworkElement element)
    {
        element.Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (ScrollViewer scroll in FindAll<ScrollViewer>(element).ToArray()) AttachScroll(scroll);
        }), DispatcherPriority.Loaded);
    }

    private static void AttachScroll(ScrollViewer scroll)
    {
        if (Attached.TryGetValue(scroll, out _)) return;
        scroll.ApplyTemplate();
        var bars = FindAll<ScrollBar>(scroll)
            .Where(bar => ReferenceEquals(NearestScrollViewer(bar), scroll))
            .Distinct()
            .ToArray();
        if (bars.Length == 0) return;
        Attached.Add(scroll, new ScrollBarHider(scroll, bars));
    }

    private static ScrollViewer? NearestScrollViewer(DependencyObject element)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollViewer scroll) return scroll;
        return null;
    }

    private sealed class ScrollBarHider
    {
        private readonly ScrollBar[] _bars;
        private readonly DispatcherTimer _timer;

        public ScrollBarHider(ScrollViewer scroll, ScrollBar[] bars)
        {
            _bars = bars;
            _timer = new DispatcherTimer(DispatcherPriority.Background, scroll.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(1100) };
            _timer.Tick += (_, _) => { _timer.Stop(); Set(0); };
            scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 || e.HorizontalChange != 0) Reveal(); };
            scroll.PreviewMouseWheel += (_, _) => Reveal();
            scroll.PreviewMouseDown += (_, _) => Reveal();
            scroll.Unloaded += (_, _) => _timer.Stop();
            Set(0);
        }

        private void Set(double opacity) { foreach (ScrollBar bar in _bars) bar.Opacity = opacity; }

        private void Reveal()
        {
            Set(1);
            _timer.Stop();
            _timer.Start();
        }
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T self) yield return self;
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            foreach (T found in FindAll<T>(child)) yield return found;
        }
    }
}
