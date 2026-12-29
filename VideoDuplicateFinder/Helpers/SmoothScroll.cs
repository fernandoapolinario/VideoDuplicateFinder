using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VideoDuplicateFinder.Helpers;

/// <summary>
/// Rolagem suave com a roda do mouse. A lista precisa rolar por pixel
/// (VirtualizingPanel.ScrollUnit="Pixel"), pois as distâncias são em pixels.
/// </summary>
public static class SmoothScroll
{
    // Com o padrão do Windows (3 linhas), cada clique da roda move 90 px, cerca de um terço de cartão.
    private const double PixelsPerLine = 30;

    // Tempo, em segundos, para percorrer ~63% da distância restante.
    private const double TimeConstant = 0.07;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScroll),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty AnimatorProperty =
        DependencyProperty.RegisterAttached(
            "Animator",
            typeof(Animator),
            typeof(SmoothScroll));

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        element.PreviewMouseWheel -= OnPreviewMouseWheel;
        element.Unloaded -= OnUnloaded;
        StopAnimation(element);

        if ((bool)e.NewValue)
        {
            element.PreviewMouseWheel += OnPreviewMouseWheel;
            element.Unloaded += OnUnloaded;
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e) =>
        StopAnimation((DependencyObject)sender);

    private static void StopAnimation(DependencyObject element) =>
        (element.GetValue(AnimatorProperty) as Animator)?.Stop();

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var element = (DependencyObject)sender;
        if (FindScrollViewer(element) is not { } viewer)
            return;

        if (element.GetValue(AnimatorProperty) is not Animator animator || animator.Viewer != viewer)
        {
            StopAnimation(element);
            animator = new Animator(viewer);
            element.SetValue(AnimatorProperty, animator);
        }

        // Valor negativo: o Windows está configurado para rolar uma página por clique.
        var lines = SystemParameters.WheelScrollLines;
        var notch = lines < 0 ? viewer.ViewportHeight : lines * PixelsPerLine;

        animator.ScrollBy(-e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * notch);
        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer viewer)
            return viewer;

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } found)
                return found;
        }

        return null;
    }

    private sealed class Animator(ScrollViewer viewer)
    {
        // Guarda a distância que falta, e não o destino: a lista virtualizada
        // pode corrigir a posição atual ao medir novos itens.
        private double _remaining;
        private TimeSpan _lastFrame;
        private bool _isRunning;

        public ScrollViewer Viewer => viewer;

        public void ScrollBy(double distance)
        {
            // Ao inverter o sentido, responde na hora em vez de terminar o movimento anterior.
            if (_remaining * distance < 0)
                _remaining = 0;

            _remaining += distance;

            if (_isRunning || _remaining == 0)
                return;

            _isRunning = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }

        public void Stop()
        {
            _remaining = 0;
            if (!_isRunning)
                return;

            _isRunning = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;

            // O WPF pode disparar o evento mais de uma vez no mesmo quadro.
            if (now == _lastFrame)
                return;

            var elapsed = _lastFrame == TimeSpan.Zero
                ? 1.0 / 60
                : Math.Min((now - _lastFrame).TotalSeconds, 0.05);
            _lastFrame = now;

            var offset = viewer.VerticalOffset;
            if ((_remaining < 0 && offset <= 0) ||
                (_remaining > 0 && offset >= viewer.ScrollableHeight))
            {
                Stop();
                return;
            }

            var step = Math.Abs(_remaining) < 1
                ? _remaining
                : _remaining * (1 - Math.Exp(-elapsed / TimeConstant));

            viewer.ScrollToVerticalOffset(offset + step);
            _remaining -= step;

            if (_remaining == 0)
                Stop();
        }
    }
}
