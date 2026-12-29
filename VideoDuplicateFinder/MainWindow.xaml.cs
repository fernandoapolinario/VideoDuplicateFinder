using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoDuplicateFinder.Services;
using VideoDuplicateFinder.ViewModels;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;
using Forms = System.Windows.Forms;

namespace VideoDuplicateFinder;

public partial class MainWindow : Window
{
    private bool _isInitializing = true;
    private bool _isDeleting;

    private static readonly string ThemeSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VideoDuplicateFinder",
        "theme.txt");

    public MainWindow()
    {
        InitializeComponent();

        string theme = LoadThemePreference();
        ThemeSelector.SelectedValue = theme;
        ApplyTheme(theme);
        _isInitializing = false;

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ConfirmClearCache = ConfirmClearCache;
            Loaded += async (_, _) => await viewModel.RefreshCacheSizeAsync();
        }
    }

    private async void MoveCache_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Escolha onde guardar o cache da análise"
        };
        if (dialog.ShowDialog(this) == true)
            await viewModel.MoveCacheAsync(dialog.FolderName);
    }

    private bool ConfirmClearCache() =>
        WpfMessageBox.Show(
            this,
            "A próxima análise terá de processar todos os vídeos novamente, o que pode demorar.\n" +
            "Seus vídeos não serão alterados.\n\nDeseja limpar o cache?",
            "Limpar cache",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        if (UpscaleTab.ViewModel.IsExporting &&
            WpfMessageBox.Show(
                this,
                "Há um upscale em andamento. Deseja cancelar e sair?",
                "Upscale em andamento",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        UpscaleTab.ViewModel.Shutdown();
    }

    private void ThemeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing ||
            ThemeSelector.SelectedValue is not string theme ||
            theme is not ("Claro" or "Escuro"))
        {
            return;
        }

        ApplyTheme(theme);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ThemeSettingsPath)!);
            File.WriteAllText(ThemeSettingsPath, theme);
        }
        catch (IOException ex)
        {
            WpfMessageBox.Show(
                $"O tema foi aplicado, mas não foi possível salvar a preferência.\n{ex.Message}",
                "Preferência de tema",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (UnauthorizedAccessException ex)
        {
            WpfMessageBox.Show(
                $"O tema foi aplicado, mas não foi possível salvar a preferência.\n{ex.Message}",
                "Preferência de tema",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static string LoadThemePreference()
    {
        try
        {
            string theme = File.ReadAllText(ThemeSettingsPath).Trim();
            return theme is "Claro" or "Escuro" ? theme : "Claro";
        }
        catch (FileNotFoundException)
        {
            return "Claro";
        }
        catch (DirectoryNotFoundException)
        {
            return "Claro";
        }
        catch (IOException ex)
        {
            WpfMessageBox.Show(
                $"Não foi possível ler a preferência de tema. O tema Claro será usado.\n{ex.Message}",
                "Preferência de tema",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return "Claro";
        }
        catch (UnauthorizedAccessException ex)
        {
            WpfMessageBox.Show(
                $"Não foi possível ler a preferência de tema. O tema Claro será usado.\n{ex.Message}",
                "Preferência de tema",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return "Claro";
        }
    }

    private static void ApplyTheme(string theme)
    {
        var dictionaries = WpfApplication.Current.Resources.MergedDictionaries;
        int themeIndex = -1;

        for (int i = 0; i < dictionaries.Count; i++)
        {
            if (dictionaries[i].Source?.OriginalString.Contains("Themes/") == true)
            {
                themeIndex = i;
                break;
            }
        }

        // Map Portuguese theme names to English file names
        string themeFileName = theme switch
        {
            "Claro" => "Light",
            "Escuro" => "Dark",
            _ => theme
        };

        var themeDictionary = new ResourceDictionary
        {
            Source = new Uri(
                $"/VideoDuplicateFinder;component/Themes/{themeFileName}Theme.xaml",
                UriKind.Relative)
        };

        if (themeIndex >= 0)
            dictionaries[themeIndex] = themeDictionary;
        else
            dictionaries.Add(themeDictionary);
    }

    private void SelectFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog();

        dialog.Description = "Selecione a pasta que contém os vídeos";

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            if (DataContext is MainViewModel vm)
            {
                vm.SelectedFolder = dialog.SelectedPath;
            }
        }
    }

    private void OpenVideo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: VideoDuplicateFinder.Models.VideoFile video })
            return;

        if (!File.Exists(video.FullPath))
        {
            WpfMessageBox.Show(
                $"O arquivo não foi encontrado. Ele pode ter sido movido ou excluído.\n{video.FullPath}",
                "Abrir arquivo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            // UseShellExecute abre o arquivo no programa padrão associado à extensão.
            using var process = Process.Start(new ProcessStartInfo(video.FullPath)
            {
                UseShellExecute = true
            });
        }
        catch (Win32Exception ex)
        {
            WpfMessageBox.Show(
                $"Não foi possível abrir o arquivo.\n{ex.Message}",
                "Abrir arquivo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VideoDuplicateFinder.Models.VideoFile video })
            CopyPaths([video.FullPath]);
    }

    private void CopySelectedPaths_Click(object sender, RoutedEventArgs e) =>
        CopyPaths(VideosGrid.SelectedItems
            .OfType<VideoDuplicateFinder.Models.VideoFile>()
            .Select(video => video.FullPath)
            .ToArray());

    private void CopyPaths(string[] paths)
    {
        if (paths.Length == 0)
            return;

        try
        {
            System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, paths));
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            // A área de transferência pode estar em uso por outro programa.
            WpfMessageBox.Show(
                $"Não foi possível copiar a localização.\n{ex.Message}",
                "Copiar localização",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        // Durante a análise, a barra de status continua mostrando o progresso.
        if (DataContext is MainViewModel { IsScanning: false } viewModel)
        {
            viewModel.StatusMessage = paths.Length == 1
                ? $"Localização copiada: {paths[0]}"
                : $"{paths.Length} localizações copiadas.";
        }
    }

    private async void DeleteVideo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VideoDuplicateFinder.Models.VideoFile video })
            await DeleteVideosAsync([video]);
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            await DeleteVideosAsync(viewModel.GetSelectedVideos());
    }

    private async void DeleteSelectedRows_Click(object sender, RoutedEventArgs e) =>
        await DeleteVideosAsync(VideosGrid.SelectedItems
            .OfType<VideoDuplicateFinder.Models.VideoFile>()
            .ToList());

    private void ClearSelection_Click(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.ClearSelection();

    private async Task DeleteVideosAsync(IReadOnlyList<VideoDuplicateFinder.Models.VideoFile> videos)
    {
        if (_isDeleting || videos.Count == 0 || DataContext is not MainViewModel viewModel)
            return;

        int completePairs = viewModel.CountPairsWithoutSurvivor(videos);
        bool alwaysAsk = viewModel.HasSuggestedSelection && videos.Any(video => video.IsSelected);
        if (!VideoDeletion.Shared.Confirm(this, videos, completePairs, alwaysAsk))
            return;

        _isDeleting = true;
        var failures = new List<string>();
        try
        {
            foreach (var video in videos)
            {
                try
                {
                    VideoDeletion.Shared.Delete(video);
                    viewModel.RemoveVideoFromDuplicateResults(video.FullPath);
                }
                catch (Exception ex)
                {
                    failures.Add($"{video.FullPath}\n{ex.Message}");
                }

                // Mantém a janela respondendo entre um arquivo e outro.
                await System.Windows.Threading.Dispatcher.Yield(
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        finally
        {
            _isDeleting = false;
        }

        int deleted = videos.Count - failures.Count;
        if (!viewModel.IsScanning && deleted > 0)
        {
            viewModel.StatusMessage = videos.Count == 1
                ? $"Enviado à Lixeira: {videos[0].FullPath}"
                : $"{deleted} de {videos.Count} vídeos excluídos.";
        }

        if (failures.Count > 0)
        {
            const int listed = 5;
            WpfMessageBox.Show(
                this,
                $"Não foi possível excluir {failures.Count} de {videos.Count} arquivo(s).\n\n" +
                string.Join("\n\n", failures.Take(listed)) +
                (failures.Count > listed ? $"\n\n... e mais {failures.Count - listed}" : ""),
                "Falha ao remover arquivo",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void CompareVideos_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement
            { DataContext: VideoDuplicateFinder.Models.DuplicateGroup group } ||
            group.Videos.Count < 2 ||
            DataContext is not MainViewModel viewModel)
        {
            return;
        }

        int startIndex = viewModel.DuplicateGroups.IndexOf(group);
        if (startIndex < 0)
            return;

        var pendingGroups = new Queue<VideoDuplicateFinder.Models.DuplicateGroup>(
            viewModel.DuplicateGroups.Skip(startIndex));

        while (pendingGroups.Count > 0)
        {
            var nextGroup = pendingGroups.Dequeue();
            if (!viewModel.DuplicateGroups.Contains(nextGroup) || nextGroup.Videos.Count < 2)
                continue;

            var comparisonWindow = new VideoDuplicateFinder.Views.VideoComparisonWindow(nextGroup)
            {
                Owner = this
            };

            bool? shouldContinue = comparisonWindow.ShowDialog();
            if (shouldContinue != true || !comparisonWindow.ContinueToNext)
                break;

            if (comparisonWindow.DeletedVideo is { } deletedVideo)
                viewModel.RemoveVideoFromDuplicateResults(deletedVideo.FullPath);
        }
    }
}