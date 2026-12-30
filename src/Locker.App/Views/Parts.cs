using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Locker.App.Views;

/// <summary>A locker door that covers its content when shut.</summary>
sealed class Door : Decorator
{
    const double Ajar = 0.16;
    public static readonly DependencyProperty ShutProperty = DependencyProperty.Register(nameof(Shut), typeof(bool), typeof(Door), new(false, (d, _) => ((Door)d).Move()));
    static readonly DependencyProperty ShareProperty = DependencyProperty.Register("Share", typeof(double), typeof(Door), new FrameworkPropertyMetadata(Ajar, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty OrderProperty = DependencyProperty.Register(nameof(Order), typeof(int), typeof(Door), new(0));
    public bool Shut { get => (bool)GetValue(ShutProperty); set => SetValue(ShutProperty, value); }
    /// <summary>Doors move one after the other.</summary>
    public int Order { get => (int)GetValue(OrderProperty); set => SetValue(OrderProperty, value); }
    public static int Delay(int order) => Math.Min(order, 12) * 45;

    void Move() => Motion.Go(this, ShareProperty, Shut ? 1 : Ajar, 280, Delay(Order));

    protected override Size MeasureOverride(Size room)
    {
        var size = new Size(room.Width * (double)GetValue(ShareProperty), room.Height);
        Child?.Measure(size);
        return default; // takes whatever the locker gives it
    }

    protected override Size ArrangeOverride(Size room)
    {
        Child?.Arrange(new(0, 0, room.Width * (double)GetValue(ShareProperty), room.Height));
        return room;
    }
}

/// <summary>A bar whose length is a share of the free width.</summary>
sealed class Bar : FrameworkElement
{
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(Bar), new(0.0, (d, e) => Motion.Go((Bar)d, ShownProperty!, (double)e.NewValue, 300)));
    static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Bar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
    public Brush? Fill { get; set; }
    public Brush? Track { get; set; }

    protected override void OnRender(DrawingContext d)
    {
        if (Track is not null) d.DrawRoundedRectangle(Track, null, new(0, 0, ActualWidth, ActualHeight), 2, 2);
        d.DrawRectangle(Fill ?? (Brush)FindResource("Door"), null, new(0, 0, ActualWidth * Math.Clamp((double)GetValue(ShownProperty), 0, 1), ActualHeight));
    }
}

/// <summary>Seven days by 24 hours. Click, drag, or use Tab, arrows and Space.</summary>
sealed class WeekGrid : Grid
{
    readonly ToggleButton[] cells = new ToggleButton[168];
    bool? painting;
    HashSet<int> shown = [];
    public event Action<int[]>? Edited;

    public WeekGrid()
    {
        Background = Brushes.Transparent;
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        Build();
    }

    public void Build()
    {
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        ColumnDefinitions.Add(new() { Width = new(58) });
        for (var d = 0; d < 7; d++) ColumnDefinitions.Add(new());
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        for (var h = 0; h < 24; h++) RowDefinitions.Add(new() { MinHeight = 18 });

        for (var d = 0; d < 7; d++) Put(new TextBlock { Text = Texts.Day((DayOfWeek)d), FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis }, 0, d + 1);
        for (var h = 0; h < 24; h++)
        {
            Put(new TextBlock { Text = $"{h}:00", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, TextAlignment = Texts.Arabic ? TextAlignment.Right : TextAlignment.Left }, h + 1, 0);
            for (var d = 0; d < 7; d++)
            {
                var slot = d * 24 + h;
                var cell = new ToggleButton { Template = CellTemplate, Margin = new(1.5), IsChecked = shown.Contains(slot), Cursor = Cursors.Hand };
                AutomationProperties.SetName(cell, Texts.Get("cell", Texts.Day((DayOfWeek)d), $"{h}:00"));
                cell.PreviewMouseLeftButtonDown += (_, e) => { painting = cell.IsChecked != true; cell.IsChecked = painting; cell.Focus(); CaptureMouse(); e.Handled = true; };
                cell.Click += (_, _) => Send(); // keyboard
                cells[slot] = cell;
                Put(cell, h + 1, d + 1);
            }
        }
    }

    static readonly ControlTemplate CellTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
          <Border x:Name="B" Background="{DynamicResource CellOff}" BorderBrush="{DynamicResource CellEdge}" BorderThickness="1" CornerRadius="2" />
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True"><Setter TargetName="B" Property="Background" Value="{DynamicResource Door}" /><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource DoorEdge}" /></Trigger>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource Ink}" /></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="{DynamicResource Tag}" /><Setter TargetName="B" Property="BorderThickness" Value="3" /></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    void Put(UIElement e, int row, int column) { SetRow(e, row); SetColumn(e, column); Children.Add(e); }

    /// <summary>Shows the saved schedule, unless a drag is under way.</summary>
    public void Show(int[] hours, bool force = false)
    {
        if (painting is not null || (!force && shown.SetEquals(hours))) return;
        shown = [.. hours];
        for (var i = 0; i < 168; i++) cells[i].IsChecked = shown.Contains(i);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (painting is not { } on) return;
        var at = e.GetPosition(this);
        foreach (var c in cells)
        {
            var corner = c.TranslatePoint(new(0, 0), this);
            // In right-to-left layouts both points are mirrored together, so this holds in both directions.
            if (at.X >= corner.X && at.X < corner.X + c.ActualWidth && at.Y >= corner.Y && at.Y < corner.Y + c.ActualHeight) { c.IsChecked = on; return; }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (painting is null) return; painting = null; Send(); }

    void Send() => Edited?.Invoke([.. Enumerable.Range(0, 168).Where(i => cells[i].IsChecked == true)]);
}
