using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Locker.App.Views;

/// <summary>The program's sign: a small locker. Open when idle, shut during a lock, swinging while it looks for the service.</summary>
sealed class Logo : FrameworkElement
{
    const double Open = 0.35;
    public static readonly DependencyProperty ShutProperty = DependencyProperty.Register(nameof(Shut), typeof(bool), typeof(Logo), new(false, (d, _) => ((Logo)d).Move()));
    public static readonly DependencyProperty SeekingProperty = DependencyProperty.Register(nameof(Seeking), typeof(bool), typeof(Logo), new(false, (d, _) => ((Logo)d).Move()));
    static readonly DependencyProperty ShareProperty = DependencyProperty.Register("Share", typeof(double), typeof(Logo), new FrameworkPropertyMetadata(Open, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Shut { get => (bool)GetValue(ShutProperty); set => SetValue(ShutProperty, value); }
    public bool Seeking { get => (bool)GetValue(SeekingProperty); set => SetValue(SeekingProperty, value); }

    public Logo() => IsVisibleChanged += (_, _) => Move();

    void Move()
    {
        if (Seeking && IsVisible && Motion.On)
            BeginAnimation(ShareProperty, new DoubleAnimation(1, 0.2, TimeSpan.FromSeconds(0.7)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        else Motion.Go(this, ShareProperty, Shut ? 1 : Open, 300, ease: new BackEase { Amplitude = 0.3 });
    }

    protected override void OnRender(DrawingContext d)
    {
        Brush B(string name) => (Brush)FindResource(name);
        d.PushTransform(new ScaleTransform(ActualWidth / 46, ActualHeight / 58));
        d.DrawRoundedRectangle(B("LogoFrame"), null, new(0, 0, 46, 58), 4, 4);
        d.PushTransform(new ScaleTransform((double)GetValue(ShareProperty), 1, 3, 29)); // hinged at its near edge
        d.DrawRoundedRectangle(B("Door"), null, new(3, 3, 40, 52), 2, 2);
        d.DrawRectangle(B("DoorEdge"), null, new(12, 11.5, 22, 3));
        d.DrawRectangle(B("DoorEdge"), null, new(12, 17.5, 22, 3));
        d.DrawEllipse(B("Tag"), null, new(33, 35), 5, 5);
        d.DrawRectangle(B("Tag"), null, new(31, 37, 4, 10));
        d.Pop(); d.Pop();
    }
}

/// <summary>The padlock on a shut door. Its bow drops in after the door has closed.</summary>
sealed class Padlock : FrameworkElement
{
    public static readonly DependencyProperty ShutProperty = DependencyProperty.Register(nameof(Shut), typeof(bool), typeof(Padlock), new(false, (d, _) => ((Padlock)d).Move()));
    public static readonly DependencyProperty OrderProperty = DependencyProperty.Register(nameof(Order), typeof(int), typeof(Padlock), new(0));
    static readonly DependencyProperty LiftProperty = DependencyProperty.Register("Lift", typeof(double), typeof(Padlock), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Shut { get => (bool)GetValue(ShutProperty); set => SetValue(ShutProperty, value); }
    public int Order { get => (int)GetValue(OrderProperty); set => SetValue(OrderProperty, value); }

    void Move()
    {
        BeginAnimation(LiftProperty, null);
        if (!Shut || !IsVisible || !Motion.On) return;
        var start = Door.Delay(Order) + 220;
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(-12, TimeSpan.Zero));
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(-12, TimeSpan.FromMilliseconds(start)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, TimeSpan.FromMilliseconds(start + 300), new BounceEase { Bounces = 1, Bounciness = 4 }));
        BeginAnimation(LiftProperty, a);
    }

    protected override Size MeasureOverride(Size _) => new(30, 46);

    protected override void OnRender(DrawingContext d)
    {
        d.PushTransform(new TranslateTransform(0, (double)GetValue(LiftProperty)));
        d.DrawGeometry(null, new((Brush)FindResource("Floor"), 5), Geometry.Parse("M7,20 V12 A8,8 0 0 1 23,12 V20"));
        d.Pop();
        d.DrawRoundedRectangle((Brush)FindResource("Ink"), null, new(0, 19, 30, 27), 4, 4);
        d.DrawEllipse((Brush)FindResource("Tag"), null, new(15, 30), 4, 4);
        d.DrawRectangle((Brush)FindResource("Tag"), null, new(13, 32, 4, 8));
    }
}

/// <summary>The time left, as a white ring around the key.</summary>
sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }

    protected override void OnRender(DrawingContext d)
    {
        double half = ActualWidth / 2, r = half - 6, share = Math.Clamp(Share, 0, 1);
        d.DrawEllipse(null, new((Brush)FindResource("Ink"), 12), new(half, half), r, r);
        if (share <= 0) return;
        var pen = new Pen(Brushes.White, 6);
        if (share > 0.999) { d.DrawEllipse(null, pen, new(half, half), r, r); return; }
        var turn = share * 2 * Math.PI;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new(half, half - r), false, false);
            g.ArcTo(new(half + r * Math.Sin(turn), half - r * Math.Cos(turn)), new(r, r), 0, share > 0.5, SweepDirection.Clockwise, true, false);
        }
        d.DrawGeometry(null, pen, arc);
    }
}

/// <summary>What the bar under the key shows: focus and rest parts, filled up to now. Round 0 is a plan that has not started.</summary>
sealed record Plan(int Focus, int Rest, int Rounds, int Round, bool Resting, double Done);

sealed class PlanBar : FrameworkElement
{
    public static readonly DependencyProperty PlanProperty = DependencyProperty.Register(nameof(Plan), typeof(Plan), typeof(PlanBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Plan? Plan { get => (Plan?)GetValue(PlanProperty); set => SetValue(PlanProperty, value); }

    protected override void OnRender(DrawingContext d)
    {
        if (Plan is not { } p) return;
        const double gap = 4;
        var parts = p.Rounds * 2 - 1;
        var unit = (ActualWidth - gap * (parts - 1)) / (p.Focus * p.Rounds + p.Rest * (p.Rounds - 1));
        var now = p.Round == 0 ? -1 : (p.Round - 1) * 2 + (p.Resting ? 1 : 0);
        var x = 0.0;
        for (var i = 0; i < parts; i++)
        {
            var rest = i % 2 == 1;
            var width = (rest ? p.Rest : p.Focus) * unit;
            d.DrawRoundedRectangle((Brush)FindResource(rest ? "Tag" : "Part"), null, new(x, 0, width, ActualHeight), 2, 2);
            var done = i < now ? 1 : i == now ? Math.Clamp(p.Done, 0, 1) : 0;
            if (done > 0) d.DrawRoundedRectangle((Brush)FindResource("Ink"), null, new(x, 0, width * done, ActualHeight), 2, 2);
            x += width + gap;
        }
    }
}

/// <summary>Carries the knob of a switch from one end to the other.</summary>
sealed class Slide : Decorator
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.Register(nameof(On), typeof(bool), typeof(Slide), new(false, (d, e) => Motion.Go((Slide)d, ShareProperty!, e.NewValue is true ? 1 : 0, 180)));
    static readonly DependencyProperty ShareProperty = DependencyProperty.Register("Share", typeof(double), typeof(Slide), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));
    public bool On { get => (bool)GetValue(OnProperty); set => SetValue(OnProperty, value); }

    protected override Size ArrangeOverride(Size room)
    {
        if (Child is { } c) c.Arrange(new(new((room.Width - c.DesiredSize.Width) * (double)GetValue(ShareProperty), 0), c.DesiredSize));
        return room;
    }
}
