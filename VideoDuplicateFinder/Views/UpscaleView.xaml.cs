using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VideoDuplicateFinder.ViewModels;

namespace VideoDuplicateFinder.Views;

public partial class UpscaleView : System.Windows.Controls.UserControl
{
    private System.Windows.Point? _dragOrigin;

    public UpscaleViewModel ViewModel => (UpscaleViewModel)DataContext;

    public UpscaleView()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        IsVisibleChanged += (_, _) => ViewModel.SetPreviewVisible(IsVisible);
        UpdatePreviewLayout();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpscaleViewModel.PreviewBefore)
            or nameof(UpscaleViewModel.PreviewAfter)
            or nameof(UpscaleViewModel.ShowActualSize))
            UpdatePreviewLayout();
    }

    private void SelectFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Selecione a pasta que contém os vídeos"
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        ViewModel.Location = dialog.FolderName;
        ViewModel.LoadCommand.Execute(null);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is not { Video: var video })
            return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar vídeo ampliado",
            Filter = ViewModel.ResultExtension == ".mkv" ? "Vídeo MKV|*.mkv" : "Vídeo MP4|*.mp4",
            AddExtension = true,
            InitialDirectory = video.FolderPath,
            FileName = $"{Path.GetFileNameWithoutExtension(video.FileName)}_upscale_{ViewModel.Target.FileSuffix}{(ViewModel.FrameRate.IsInterpolated ? "_60fps" : string.Empty)}{ViewModel.RangeFileSuffix}"
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            await ViewModel.SaveResultAsync(dialog.FileName);
    }

    private void UpdatePreviewLayout()
    {
        var image = ViewModel.PreviewAfter ?? ViewModel.PreviewBefore as BitmapSource;
        PreviewHost.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        if (image is null)
            return;

        bool actualSize = ViewModel.ShowActualSize;
        var visibility = actualSize ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        PreviewScroll.HorizontalScrollBarVisibility = visibility;
        PreviewScroll.VerticalScrollBarVisibility = visibility;

        // 100% equivale a um pixel do vídeo por pixel do monitor, mesmo com escala do Windows.
        double scale = actualSize
            ? 1 / VisualTreeHelper.GetDpi(this).DpiScaleX
            : Math.Min(
                PreviewScroll.ActualWidth / image.PixelWidth,
                PreviewScroll.ActualHeight / image.PixelHeight);
        PreviewHost.Width = image.PixelWidth * scale;
        PreviewHost.Height = image.PixelHeight * scale;
        UpdateWipe();
    }

    private void UpdateWipe()
    {
        // Sem resultado para comparar, o original ocupa a área toda.
        bool canCompare = ViewModel.PreviewAfter is not null;
        WipeLine.Visibility = canCompare ? Visibility.Visible : Visibility.Collapsed;
        if (!canCompare)
        {
            BeforeImage.Clip = null;
            return;
        }

        // A divisória acompanha a área visível, inclusive com a imagem rolada.
        double visibleWidth = Math.Min(PreviewScroll.ViewportWidth, PreviewHost.Width);
        if (!(visibleWidth > 0))
            return;

        double x = PreviewScroll.HorizontalOffset + visibleWidth * WipeSlider.Value;
        BeforeImage.Clip = new RectangleGeometry(new Rect(0, 0, x, PreviewHost.Height));
        WipeLine.Margin = new Thickness(Math.Clamp(x - 1, 0, Math.Max(0, PreviewHost.Width - 2)), 0, 0, 0);
    }

    private void PreviewScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateWipe();

    private void PreviewScroll_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePreviewLayout();

    private void WipeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsInitialized)
            UpdateWipe();
    }

    private void RangeBar_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) =>
        ViewModel.BeginRangeDrag();

    private void RangeBar_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        ViewModel.EndRangeDrag();

    private void TimeBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not System.Windows.Controls.TextBox box)
            return;

        box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        box.SelectAll();
        e.Handled = true;
    }

    private void PreviewScroll_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Fora da área visível ficam as barras de rolagem.
        var point = e.GetPosition(PreviewScroll);
        if (!ViewModel.ShowActualSize ||
            point.X >= PreviewScroll.ViewportWidth ||
            point.Y >= PreviewScroll.ViewportHeight)
        {
            return;
        }

        _dragOrigin = new System.Windows.Point(
            PreviewScroll.HorizontalOffset + point.X,
            PreviewScroll.VerticalOffset + point.Y);
        PreviewScroll.CaptureMouse();
        e.Handled = true;
    }

    private void PreviewScroll_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragOrigin is not { } origin)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        var point = e.GetPosition(PreviewScroll);
        PreviewScroll.ScrollToHorizontalOffset(origin.X - point.X);
        PreviewScroll.ScrollToVerticalOffset(origin.Y - point.Y);
    }

    private void PreviewScroll_MouseUp(object sender, MouseButtonEventArgs e) => EndDrag();

    private void EndDrag()
    {
        if (_dragOrigin is null)
            return;

        _dragOrigin = null;
        PreviewScroll.ReleaseMouseCapture();
    }
}
