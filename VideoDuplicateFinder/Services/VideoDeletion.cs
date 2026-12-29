using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.VisualBasic.FileIO;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

/// <summary>Envio de vídeos à Lixeira, com a confirmação opcional lembrada entre execuções.</summary>
public sealed class VideoDeletion : INotifyPropertyChanged
{
    // Sem a pergunta, o segundo clique de um clique duplo cairia no próximo par.
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(800);

    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VideoDuplicateFinder",
        "skip-delete-confirmation.txt");
    private bool _skipConfirmation;
    private long? _lastDeletion;

    private VideoDeletion() => _skipConfirmation = File.Exists(_settingsPath);

    public static VideoDeletion Shared { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool SkipConfirmation
    {
        get => _skipConfirmation;
        set
        {
            if (value == _skipConfirmation)
                return;

            _skipConfirmation = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SkipConfirmation)));

            try
            {
                if (value)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
                    File.WriteAllText(_settingsPath, "");
                }
                else
                {
                    File.Delete(_settingsPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A escolha continua valendo até o programa ser fechado.
            }
        }
    }

    /// <summary>
    /// Pergunta antes de excluir. A pergunta é sempre feita quando não há Lixeira, porque a exclusão
    /// é definitiva, quando <paramref name="completePairs"/> pares perderiam os dois vídeos ou com
    /// <paramref name="alwaysAsk"/>, usado quando o programa escolheu os vídeos.
    /// </summary>
    public bool Confirm(
        Window owner,
        IReadOnlyList<VideoFile> videos,
        int completePairs = 0,
        bool alwaysAsk = false)
    {
        int permanent = videos.Count(video => !HasRecycleBin(video.FullPath));
        if (SkipConfirmation && !alwaysAsk && permanent == 0 && completePairs == 0)
            return _lastDeletion is not { } last || Stopwatch.GetElapsedTime(last) >= MinimumInterval;

        string question = videos.Count == 1
            ? permanent == 0
                ? "Deseja enviar este arquivo para a Lixeira?"
                : "Este local não tem Lixeira. Deseja excluir este arquivo DEFINITIVAMENTE?"
            : $"Deseja enviar {videos.Count} arquivos para a Lixeira?";
        if (videos.Count > 1 && permanent > 0)
            question += $"\n\nATENÇÃO: {permanent} estão em locais sem Lixeira e serão excluídos DEFINITIVAMENTE.";
        if (completePairs > 0)
        {
            question += completePairs == 1
                ? "\n\nATENÇÃO: em 1 par, os DOIS vídeos serão excluídos."
                : $"\n\nATENÇÃO: em {completePairs} pares, os DOIS vídeos serão excluídos.";
        }

        const int listed = 10;
        string files = string.Join("\n", videos.Take(listed).Select(video => video.FullPath));
        if (videos.Count > listed)
            files += $"\n... e mais {videos.Count - listed}";

        return System.Windows.MessageBox.Show(
            owner,
            $"{question}\n\n{files}",
            "Confirmar exclusão",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    public void Delete(VideoFile video)
    {
        FileSystem.DeleteFile(video.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        _lastDeletion = Stopwatch.GetTimestamp();
    }

    private static bool HasRecycleBin(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Fixed;
        }
        catch (ArgumentException)
        {
            // Caminho de rede.
            return false;
        }
    }
}