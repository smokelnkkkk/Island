using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Timely
{
    internal sealed class PageTransition : Grid
    {
        private static readonly Duration Timing = new Duration(TimeSpan.FromMilliseconds(270));
        private readonly double maxTravel;
        private FrameworkElement current;
        private FrameworkElement leaving;
        private int version;

        public PageTransition(double maxTravel)
        {
            this.maxTravel = maxTravel;
            ClipToBounds = true;
        }

        public void Show(FrameworkElement page, int direction, bool animate)
        {
            if (page == current)
                return;
            int transition = ++version;
            var old = current;
            bool reversing = page == leaving;
            if (leaving != null && !reversing)
            {
                Children.Remove(leaving);
                Reset(leaving);
            }
            leaving = null;
            current = page;

            if (!animate || old == null || ActualWidth <= 0)
            {
                Children.Clear();
                if (old != null)
                    Reset(old);
                Reset(page);
                Children.Add(page);
                return;
            }

            leaving = old;
            old.IsHitTestVisible = false;
            KeyboardNavigation.SetTabNavigation(old, KeyboardNavigationMode.None);
            page.ClearValue(KeyboardNavigation.TabNavigationProperty);
            page.IsHitTestVisible = true;
            SetZIndex(old, 0);
            SetZIndex(page, 1);
            double distance = Math.Min(maxTravel, ActualWidth * 0.26) * direction;
            if (!reversing)
            {
                page.RenderTransform = new TranslateTransform(distance, 0);
                page.Opacity = 0;
                Children.Add(page);
            }

            Animate(old, -distance, 0);
            Animate(page, 0, 1, delegate
            {
                if (transition != version)
                    return;
                Children.Remove(old);
                Reset(old);
                Reset(page);
                leaving = null;
            });
        }

        private static void Animate(FrameworkElement element, double x, double opacity, EventHandler completed = null)
        {
            var offset = element.RenderTransform as TranslateTransform;
            if (offset == null || offset.IsFrozen)
                element.RenderTransform = offset = new TranslateTransform();
            double startX = offset.X;
            double startOpacity = element.Opacity;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            element.BeginAnimation(OpacityProperty, null);
            offset.X = x;
            element.Opacity = opacity;
            offset.BeginAnimation(TranslateTransform.XProperty, Slide(startX, x));
            var fade = Slide(startOpacity, opacity);
            if (completed != null)
                fade.Completed += completed;
            element.BeginAnimation(OpacityProperty, fade);
        }

        private static DoubleAnimation Slide(double from, double to)
        {
            return new DoubleAnimation(from, to, Timing)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
        }

        private static void Reset(FrameworkElement page)
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = 1;
            page.RenderTransform = Transform.Identity;
            page.IsHitTestVisible = true;
            page.ClearValue(KeyboardNavigation.TabNavigationProperty);
        }
    }
}
