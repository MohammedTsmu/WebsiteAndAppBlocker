using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Locker.App.Views;

/// <summary>Every movement goes through here, so one switch, or the one in Windows, stops them all.</summary>
static class Motion
{
    public static bool Wanted { get; set; } = true;
    public static bool On => Wanted && SystemParameters.ClientAreaAnimation;

    /// <summary>Moves a property to a value, or sets it at once when motion is off or nobody can see it.</summary>
    public static void Go(FrameworkElement e, DependencyProperty property, double to, int length, int delay = 0, IEasingFunction? ease = null, IAnimatable? target = null)
    {
        target ??= e;
        if (e.IsVisible && On) { target.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(length)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = ease ?? new QuadraticEase() }); return; }
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, to);
    }

    public static void Hop(FrameworkElement e) => Path(e, TranslateTransform.YProperty, 320, 0, -5, 0);
    public static void Shake(FrameworkElement e) => Path(e, TranslateTransform.XProperty, 320, 0, 6, -6, 6, 0);
    public static void Appear(FrameworkElement e)
    {
        if (!e.IsVisible || !On) return;
        Path(e, TranslateTransform.YProperty, 220, -10, 0);
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
    }

    static void Path(FrameworkElement e, DependencyProperty property, int length, params double[] stops)
    {
        if (!e.IsVisible || !On) return;
        if (e.RenderTransform is not TranslateTransform { IsFrozen: false }) e.RenderTransform = new TranslateTransform();
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(length), FillBehavior = FillBehavior.Stop };
        for (var i = 0; i < stops.Length; i++) a.KeyFrames.Add(new EasingDoubleKeyFrame(stops[i], KeyTime.FromPercent((double)i / (stops.Length - 1)), new QuadraticEase()));
        e.RenderTransform.BeginAnimation(property, a);
    }

    // ---- For XAML ----

    /// <summary>Slides a new row in when it is first shown.</summary>
    public static readonly DependencyProperty RiseProperty = DependencyProperty.RegisterAttached("Rise", typeof(bool), typeof(Motion), new(false, (d, e) => { if (e.NewValue is true && d is FrameworkElement f) f.Loaded += (_, _) => Appear(f); }));
    public static void SetRise(DependencyObject d, bool v) => d.SetValue(RiseProperty, v);

    /// <summary>"pulse", "seek", "spin", "steam" and "draw" run only while the element can be seen.</summary>
    public static readonly DependencyProperty LoopProperty = DependencyProperty.RegisterAttached("Loop", typeof(string), typeof(Motion), new(null, (d, e) => { if (d is FrameworkElement f && e.NewValue is string kind) f.IsVisibleChanged += (_, _) => Loop(f, kind); }));
    public static void SetLoop(DependencyObject d, string v) => d.SetValue(LoopProperty, v);

    static void Loop(FrameworkElement e, string kind)
    {
        var run = e.IsVisible && On;
        DoubleAnimation Back(double from, double to, double seconds) => new(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        switch (kind)
        {
            case "pulse": e.BeginAnimation(UIElement.OpacityProperty, run ? Back(1, 0.45, 0.6) : null); break;
            case "steam": e.BeginAnimation(UIElement.OpacityProperty, run ? Back(0.3, 1, 0.8) : null); break;
            case "draw": e.BeginAnimation(Shape.StrokeDashOffsetProperty, run ? new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(350)) : null); break;
            default:
                if (e.RenderTransform is not RotateTransform { IsFrozen: false }) { e.RenderTransform = new RotateTransform(); e.RenderTransformOrigin = new(0.5, 0.5); }
                e.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, !run ? null : kind == "seek" ? Back(-14, 14, 0.7) : new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.7)) { RepeatBehavior = RepeatBehavior.Forever });
                break;
        }
    }
}
