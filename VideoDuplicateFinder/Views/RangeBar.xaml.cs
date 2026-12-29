using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VideoDuplicateFinder.Views;

/// <summary>Seleciona início e fim numa única barra e mostra, só como informação, a posição do vídeo.</summary>
public partial class RangeBar : System.Windows.Controls.UserControl
{
    private const double MinimumRange = 1;
    private const double HandleWidth = 10;

    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), 1);
    public static readonly DependencyProperty RangeStartProperty = Register(nameof(RangeStart), 0, twoWay: true);
    public static readonly DependencyProperty RangeEndProperty = Register(nameof(RangeEnd), 0, twoWay: true);
    public static readonly DependencyProperty PositionProperty = Register(nameof(Position), 0);

    public RangeBar() => InitializeComponent();

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double RangeStart
    {
        get => (double)GetValue(RangeStartProperty);
        set => SetValue(RangeStartProperty, value);
    }

    public double RangeEnd
    {
        get => (double)GetValue(RangeEndProperty);
        set => SetValue(RangeEndProperty, value);
    }

    public double Position
    {
        get => (double)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    private double TrackWidth => Math.Max(0, Surface.ActualWidth - 2 * HandleWidth);

    private static DependencyProperty Register(string name, double defaultValue, bool twoWay = false) =>
        DependencyProperty.Register(name, typeof(double), typeof(RangeBar), new FrameworkPropertyMetadata(
            defaultValue,
            twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : FrameworkPropertyMetadataOptions.None,
            (bar, _) => ((RangeBar)bar).UpdateBar()));

    private void UpdateBar()
    {
        double width = TrackWidth;
        if (width <= 0 || Maximum <= 0)
            return;

        double ToX(double seconds) => HandleWidth + width * Math.Clamp(seconds / Maximum, 0, 1);
        double start = ToX(RangeStart);
        double end = Math.Max(start, ToX(RangeEnd));
        double position = Math.Clamp(ToX(Position), start, end);

        Track.Width = width;
        Canvas.SetLeft(StartHandle, start - HandleWidth);
        Canvas.SetLeft(EndHandle, end);
        Canvas.SetLeft(Selection, start);
        Selection.Width = end - start;
        Canvas.SetLeft(Played, start);
        Played.Width = position - start;
        Canvas.SetLeft(Playhead, position - 1);
    }

    // Uma alça não ultrapassa a outra.
    private void MoveStart(double seconds) =>
        SetCurrentValue(RangeStartProperty, Math.Clamp(seconds, 0, Math.Max(0, RangeEnd - MinimumRange)));

    private void MoveEnd(double seconds) =>
        SetCurrentValue(RangeEndProperty, Math.Clamp(seconds, Math.Min(Maximum, RangeStart + MinimumRange), Maximum));

    private double ToSeconds(double pixels) => TrackWidth > 0 ? pixels / TrackWidth * Maximum : 0;

    private void Surface_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateBar();

    private void StartHandle_DragDelta(object sender, DragDeltaEventArgs e) =>
        MoveStart(RangeStart + ToSeconds(e.HorizontalChange));

    private void EndHandle_DragDelta(object sender, DragDeltaEventArgs e) =>
        MoveEnd(RangeEnd + ToSeconds(e.HorizontalChange));

    private void StartHandle_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (GetStep(e) is { } step)
            MoveStart(RangeStart + step);
    }

    private void EndHandle_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (GetStep(e) is { } step)
            MoveEnd(RangeEnd + step);
    }

    /// <summary>As setas ajustam a alça em foco de segundo em segundo.</summary>
    private static double? GetStep(System.Windows.Input.KeyEventArgs e)
    {
        double? step = e.Key switch { Key.Left => -1, Key.Right => 1, _ => null };
        e.Handled = step is not null;
        return step;
    }
}