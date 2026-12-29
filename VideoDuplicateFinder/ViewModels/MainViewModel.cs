
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.IO;
using VideoDuplicateFinder.Models;
using VideoDuplicateFinder.Services;

namespace VideoDuplicateFinder.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly VideoScannerService _scanner = new();
    private readonly ParallelFingerprintService _parallelFingerprintService = new();
    private readonly DuplicateDetectionService _detectionService = new();

    public ObservableCollection<DuplicateGroup> DuplicateGroups { get; } = new();

    public ObservableCollection<VideoFile> Videos { get; } = new();

    private CancellationTokenSource? _cancellationTokenSource;

    [ObservableProperty]
    private string selectedFolder = string.Empty;

    [ObservableProperty]
    private bool includeSubfolders = true;

    [ObservableProperty]
    private bool compareVisual = true;

    [ObservableProperty]
    private bool compareAudio = true;

    [ObservableProperty]
    private string sensitivity = "Média";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCacheCommand), nameof(SelectWorseCopiesCommand))]
    [NotifyPropertyChangedFor(nameof(CanMoveCache))]
    private bool isScanning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCacheCommand))]
    [NotifyPropertyChangedFor(nameof(CacheInfo))]
    private long cacheSize;

    [ObservableProperty]
    private double progress;

    [ObservableProperty]
    private bool isProcessingCurrentFile;

    [ObservableProperty]
    private string currentFileStatus = string.Empty;

    [ObservableProperty]
    private double currentFileProgress;

    [ObservableProperty]
    private string statusMessage = "Pronto para analisar.";

    [ObservableProperty]
    private int totalVideos;

    [ObservableProperty]
    private int duplicateVideos;

    [ObservableProperty]
    private long recoverableSpace;

    [ObservableProperty]
    private int processingCpuPercent = 75;

    /// <summary>Pasta sendo trocada; a análise espera terminar.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCacheCommand))]
    [NotifyPropertyChangedFor(nameof(CanMoveCache))]
    private bool isMovingCache;

    public bool CanMoveCache => !IsScanning && !IsMovingCache;

    public string CacheFolder => $"Pasta do cache: {AnalysisCacheService.Shared.CurrentDirectory}";

    public string CacheInfo => !AnalysisCacheService.Shared.IsAvailable
        ? "Cache: unidade desconectada"
        : CacheSize == 0
            ? "Cache vazio"
            : $"Cache: {CacheSize / 1024.0 / 1024.0:N1} MB";

    public async Task MoveCacheAsync(string folder)
    {
        if (!CanMoveCache)
            return;

        IsMovingCache = true;
        StatusMessage = "Movendo o cache...";
        try
        {
            await Task.Run(() => AnalysisCacheService.Shared.MoveTo(folder));
            StatusMessage = $"Cache em: {AnalysisCacheService.Shared.CurrentDirectory}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"O cache continua na pasta atual. Não foi possível movê-lo: {ex.Message}";
        }

        IsMovingCache = false;
        OnPropertyChanged(nameof(CacheFolder));
        OnPropertyChanged(nameof(CacheInfo));
        await RefreshCacheSizeAsync();
    }

    /// <summary>Confirmação feita pela janela antes de limpar o cache.</summary>
    public Func<bool>? ConfirmClearCache { get; set; }

    public async Task RefreshCacheSizeAsync() =>
        CacheSize = await Task.Run(AnalysisCacheService.Shared.GetSize);

    private bool CanClearCache() => CanMoveCache && CacheSize > 0;

    [RelayCommand(CanExecute = nameof(CanClearCache))]
    private async Task ClearCacheAsync()
    {
        if (ConfirmClearCache?.Invoke() == false)
            return;

        try
        {
            await Task.Run(AnalysisCacheService.Shared.Clear);
            StatusMessage = "Cache limpo. A próxima análise processará todos os vídeos novamente.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Não foi possível limpar todo o cache: {ex.Message}";
        }

        await RefreshCacheSizeAsync();
    }

    private const double MaximumResultsZoom = 1.75;
    private const double ResultsZoomStep = 0.25;

    /// <summary>Esconde os painéis de cima e dá todo o espaço aos resultados.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandLabel))]
    private bool isResultsExpanded;

    /// <summary>Escala de miniaturas, textos e botões dos resultados.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsZoomText))]
    [NotifyCanExecuteChangedFor(nameof(ZoomInCommand), nameof(ZoomOutCommand))]
    private double resultsZoom = 1;

    public string ExpandLabel => IsResultsExpanded ? "Mostrar painéis" : "Expandir resultados";

    public string ResultsZoomText => $"{ResultsZoom * 100:N0}%";

    [RelayCommand]
    private void ToggleResultsExpanded() => IsResultsExpanded = !IsResultsExpanded;

    private bool CanZoomIn() => ResultsZoom < MaximumResultsZoom;

    [RelayCommand(CanExecute = nameof(CanZoomIn))]
    private void ZoomIn() => ResultsZoom += ResultsZoomStep;

    private bool CanZoomOut() => ResultsZoom > 1;

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomOut() => ResultsZoom -= ResultsZoomStep;

    [RelayCommand]
    private async Task StartScanAsync()
    {
        if (IsScanning || IsMovingCache)
            return;

        if (string.IsNullOrWhiteSpace(SelectedFolder) ||
            !Directory.Exists(SelectedFolder))
        {
            StatusMessage = "Selecione uma pasta válida.";
            return;
        }

        if (!CompareVisual && !CompareAudio)
        {
            StatusMessage = "Ative pelo menos uma comparação.";
            return;
        }

        IsScanning = true;
        IsProcessingCurrentFile = false;
        CurrentFileStatus = string.Empty;
        CurrentFileProgress = 0;
        Progress = 0;

        TotalVideos = 0;
        DuplicateVideos = 0;
        RecoverableSpace = 0;

        Videos.Clear();
        DuplicateGroups.Clear();
        RefreshSelection();

        _cancellationTokenSource = new CancellationTokenSource();

        try
        {
            var token = _cancellationTokenSource.Token;

            StatusMessage = "Localizando vídeos...";

            var scanProgress =
                new Progress<(int Processed, int Total, string Current)>(
                    report =>
                    {
                        CurrentFileStatus =
                            $"Metadados lidos {report.Processed}/{report.Total}: {report.Current}";

                        Progress = report.Total > 0
                            ? report.Processed * 20.0 / report.Total
                            : 0;

                        StatusMessage = "Lendo metadados dos vídeos...";
                    });

            var results = await _scanner.ScanFolderAsync(
                SelectedFolder,
                IncludeSubfolders,
                scanProgress,
                token);

            IsProcessingCurrentFile = false;
            CurrentFileStatus = string.Empty;

            foreach (var video in results)
            {
                // A marcação para excluir é a única propriedade que avisa mudanças.
                video.PropertyChanged += (_, _) => RefreshSelection();
                Videos.Add(video);
            }

            TotalVideos = Videos.Count;

            if (TotalVideos == 0)
            {
                StatusMessage = "Nenhum vídeo encontrado.";
                Progress = 100;
                return;
            }

            StatusMessage = "Gerando fingerprints e procurando possíveis duplicados...";

            bool compareVisual = CompareVisual;
            bool compareAudio = CompareAudio;

            double threshold = Sensitivity switch
            {
                "Alta" => 0.92,
                "Média" => 0.85,
                "Abrangente" => 0.75,
                _ => 0.85
            };

            // Vídeos podem ser excluídos durante a análise, então os índices seguem esta cópia.
            var scannedVideos = Videos.ToList();
            var videosByPath = scannedVideos.ToDictionary(
                video => video.FullPath,
                StringComparer.OrdinalIgnoreCase);
            var completedFingerprints = new List<VideoFingerprint>();
            var fingerprintLock = new object();
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            int lastProcessed = 0;

            var fingerprintProgress = new Progress<(int Index, int Processed, VideoFingerprint? Fingerprint, bool IsComplete)>(
                report =>
                {
                    if (report.IsComplete)
                    {
                        IsProcessingCurrentFile = false;
                        Progress = Math.Max(Progress, 70);
                        return;
                    }

                    if (report.Processed < lastProcessed)
                        return;

                    lastProcessed = report.Processed;

                    if (report.Index >= 0 && report.Index < scannedVideos.Count)
                    {
                        IsProcessingCurrentFile = true;
                        string fileName = scannedVideos[report.Index].FileName;
                        CurrentFileStatus = $"Fingerprint {report.Processed}/{scannedVideos.Count}: {fileName}";
                        Progress = 20 + (report.Processed / (double)scannedVideos.Count * 50);
                    }
                });

            async Task CompareFingerprintAsReadyAsync(
                int _,
                VideoFingerprint fingerprint,
                CancellationToken cancellationToken)
            {
                bool hasVisual = fingerprint.Frames.Count > 0;
                bool hasAudio = !string.IsNullOrWhiteSpace(fingerprint.AudioFingerprint);

                if (!((compareVisual && hasVisual) || (compareAudio && hasAudio)))
                    return;

                VideoFingerprint[] priorFingerprints;
                lock (fingerprintLock)
                {
                    priorFingerprints = completedFingerprints.ToArray();
                    completedFingerprints.Add(fingerprint);
                }

                var matchingGroups = new List<DuplicateGroup>();
                foreach (var priorFingerprint in priorFingerprints)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var comparison = _detectionService.CompareDetailed(
                        priorFingerprint,
                        fingerprint,
                        compareVisual,
                        compareAudio,
                        threshold);

                    if (comparison.Overall >= threshold)
                    {
                        matchingGroups.Add(new DuplicateGroup
                        {
                            Videos = new[]
                            {
                                videosByPath[priorFingerprint.VideoPath],
                                videosByPath[fingerprint.VideoPath]
                            }.Order(VideoTitleComparer.Instance).ToList(),
                            Similarity = comparison.Overall,
                            VisualSimilarity = comparison.Visual,
                            AudioSimilarity = comparison.Audio
                        });
                    }
                }

                if (matchingGroups.Count == 0)
                    return;

                await dispatcher.InvokeAsync(() =>
                {
                    // Um dos vídeos pode ter sido excluído depois de processado.
                    foreach (var group in matchingGroups)
                    {
                        if (group.Videos.All(Videos.Contains))
                            DuplicateGroups.Add(group);
                    }

                    RefreshSelection();

                    DuplicateVideos = DuplicateGroups
                        .SelectMany(group => group.Videos)
                        .Select(video => video.FullPath)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Count();
                }).Task;
            }

            await _parallelFingerprintService.GenerateAllAsync(
                scannedVideos,
                8,
                ProcessingCpuPercent,
                token,
                fingerprintProgress,
                CompareFingerprintAsReadyAsync);

            DuplicateVideos = DuplicateGroups
                .SelectMany(group => group.Videos)
                .Select(video => video.FullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            StatusMessage =
                $"Concluído! {TotalVideos} vídeos analisados. " +
                $"{DuplicateGroups.Count} pares suspeitos encontrados." +
                (_parallelFingerprintService.CachedCount > 0
                    ? $" {_parallelFingerprintService.CachedCount} reaproveitados do cache."
                    : string.Empty);
            Progress = 100;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Análise cancelada.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erro: {ex.Message}";
        }
        finally
        {
            IsProcessingCurrentFile = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;

            IsScanning = false;
            await RefreshCacheSizeAsync();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(DeleteSelectedLabel))]
    private int selectedCount;

    public bool HasSelection => SelectedCount > 0;

    public string DeleteSelectedLabel => HasSelection
        ? $"Deletar selecionados ({SelectedCount})"
        : "Deletar selecionados";

    /// <summary>Só o que está à vista: um vídeo marcado cujo par saiu da lista não conta.</summary>
    public IReadOnlyList<VideoFile> GetSelectedVideos() => DuplicateGroups
        .SelectMany(group => group.Videos)
        .Where(video => video.IsSelected)
        .Distinct()
        .ToList();

    /// <summary>A seleção atual tem vídeos marcados pelo programa, e não um a um pelo usuário.</summary>
    public bool HasSuggestedSelection { get; private set; }

    private bool _isSelectingInBulk;

    private void RefreshSelection()
    {
        if (_isSelectingInBulk)
            return;

        SelectedCount = GetSelectedVideos().Count;
        if (SelectedCount == 0)
            HasSuggestedSelection = false;
    }

    private const double MinimumAutoSelectSimilarity = 0.95;

    private bool CanSelectWorseCopies() => !IsScanning;

    /// <summary>
    /// Marca a pior cópia dos pares muito semelhantes. Os melhores vídeos são tratados primeiro e
    /// uma cópia só é marcada se a melhor do seu par continuar desmarcada, então sempre sobra uma.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSelectWorseCopies))]
    private void SelectWorseCopies()
    {
        var pairs = DuplicateGroups
            .Where(IsSafeToAutoSelect)
            .Where(group => group.SuggestedKeep is not null)
            .Select(group => (Keep: group.SuggestedKeep!, Discard: group.SuggestedDiscard!))
            .OrderBy(pair => pair.Keep, VideoQualityComparer.Instance)
            .ToList();

        // Quem justifica uma cópia que já estava marcada precisa continuar na lista.
        var keptForMarked = pairs
            .Where(pair => pair.Discard.IsSelected)
            .Select(pair => pair.Keep)
            .ToHashSet();

        int marked = 0;
        _isSelectingInBulk = true;
        try
        {
            foreach (var (keep, discard) in pairs)
            {
                if (keep.IsSelected || discard.IsSelected || keptForMarked.Contains(discard))
                    continue;

                discard.IsSelected = true;
                marked++;
            }
        }
        finally
        {
            _isSelectingInBulk = false;
        }

        if (marked > 0)
            HasSuggestedSelection = true;

        RefreshSelection();
        StatusMessage = marked switch
        {
            0 => "Nenhuma outra cópia com 95% ou mais de similaridade para marcar.",
            1 => "1 cópia marcada. Revise antes de deletar.",
            _ => $"{marked} cópias marcadas. Revise antes de deletar."
        };
    }

    // Sem a comparação visual, vídeos diferentes com a mesma música pareceriam cópias.
    private static bool IsSafeToAutoSelect(DuplicateGroup group) =>
        group.VisualSimilarity >= MinimumAutoSelectSimilarity &&
        (group.AudioSimilarity is null || group.AudioSimilarity >= MinimumAutoSelectSimilarity);

    /// <summary>Pares que perderiam os dois vídeos sem sobrar outra cópia semelhante na lista.</summary>
    public int CountPairsWithoutSurvivor(IEnumerable<VideoFile> videosToDelete)
    {
        var deleted = videosToDelete.ToHashSet();
        var withSurvivor = DuplicateGroups
            .Where(group => group.Videos.Any(video => !deleted.Contains(video)))
            .SelectMany(group => group.Videos)
            .ToHashSet();

        return DuplicateGroups.Count(group =>
            group.Videos.All(deleted.Contains) &&
            !group.Videos.All(withSurvivor.Contains));
    }

    public void ClearSelection()
    {
        foreach (var video in Videos)
            video.IsSelected = false;
    }

    public void RemoveVideoFromDuplicateResults(string fullPath)
    {
        var video = Videos.FirstOrDefault(item =>
            string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));

        if (video is not null)
        {
            Videos.Remove(video);
            TotalVideos = Videos.Count;
        }

        var relatedGroups = DuplicateGroups
            .Where(group => group.Videos.Any(item =>
                string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var group in relatedGroups)
            DuplicateGroups.Remove(group);

        RefreshSelection();

            DuplicateVideos = DuplicateGroups
                .SelectMany(group => group.Videos)
                .Select(item => item.FullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
        }

        [RelayCommand]
        private void CancelScan()
    {
        _cancellationTokenSource?.Cancel();

        StatusMessage = "Cancelando análise...";
    }
}
