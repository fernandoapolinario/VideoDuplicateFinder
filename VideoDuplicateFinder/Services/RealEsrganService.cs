using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace VideoDuplicateFinder.Services;

/// <summary>
/// Instala e executa o Real-ESRGAN (versão ncnn/Vulkan), que amplia imagens com IA na placa de vídeo.
/// </summary>
public sealed class RealEsrganService
{
    public const int DownloadMegabytes = 45;

    private const string DownloadUrl =
        "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip";

    // Hash do pacote oficial: qualquer outro conteúdo é recusado antes de ser extraído.
    private const string DownloadSha256 =
        "ABC02804E17982A3BE33675E4D471E91EA374E65B70167ABC09E31ACB412802D";

    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VideoDuplicateFinder",
        "RealESRGAN-20220424");

    private string ExecutablePath => Path.Combine(_directory, "realesrgan-ncnn-vulkan.exe");

    private string ModelsPath => Path.Combine(_directory, "models");

    public bool IsInstalled => File.Exists(ExecutablePath) && Directory.Exists(ModelsPath);

    public async Task InstallAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (IsInstalled)
            return;

        string staging = $"{_directory}.{Guid.NewGuid():N}";
        string archive = Path.Combine(staging, "pacote.zip");
        string content = Path.Combine(staging, "conteudo");
        Directory.CreateDirectory(staging);

        try
        {
            using (var client = new HttpClient())
            using (var response = await client.GetAsync(
                DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? DownloadMegabytes * 1_000_000L;
                await using var source =
                    await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var file = File.Create(archive);

                var buffer = new byte[1 << 17];
                long received = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    received += count;
                    progress?.Report(Math.Min(100, received * 100.0 / total));
                }
            }

            await using (var file = File.OpenRead(archive))
            {
                string hash = Convert.ToHexString(
                    await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
                if (!hash.Equals(DownloadSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O arquivo baixado não confere com o pacote oficial.");
            }

            ZipFile.ExtractToDirectory(archive, content);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true); // Instalação incompleta.
            Directory.Move(content, _directory);
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>Amplia todos os PNGs de uma pasta, mantendo os nomes.</summary>
    /// <param name="onProgress">Recebe quantas imagens já ficaram prontas.</param>
    public async Task UpscaleDirectoryAsync(
        string inputDirectory,
        string outputDirectory,
        string model,
        int scale,
        Action<int>? onProgress,
        CancellationToken cancellationToken)
    {
        if (!IsInstalled)
            throw new InvalidOperationException("O Real-ESRGAN ainda não foi instalado.");

        Directory.CreateDirectory(outputDirectory);
        using var pollCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var poll = onProgress is null
            ? Task.CompletedTask
            : PollAsync(outputDirectory, onProgress, pollCancellation.Token);

        try
        {
            await ProcessRunner.RunAsync(
                ExecutablePath,
                [
                    "-i", inputDirectory,
                    "-o", outputDirectory,
                    "-m", ModelsPath,
                    "-n", model,
                    "-s", scale.ToString(CultureInfo.InvariantCulture),
                    "-f", "png"
                ],
                output => output.CopyToAsync(Stream.Null, CancellationToken.None),
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            // A saída traz dados da placa e porcentagens; só as últimas linhas interessam.
            var details = ex.Message
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => !line.EndsWith('%'))
                .TakeLast(2);
            throw new InvalidOperationException(
                $"O Real-ESRGAN falhou. Verifique se a placa de vídeo é compatível com Vulkan. {string.Join(" ", details)}",
                ex);
        }
        finally
        {
            pollCancellation.Cancel();
            await poll.ConfigureAwait(false);
        }

        // O programa pode terminar sem erro mesmo quando uma imagem falha.
        foreach (string input in Directory.EnumerateFiles(inputDirectory, "*.png"))
        {
            var result = new FileInfo(Path.Combine(outputDirectory, Path.GetFileName(input)));
            if (!result.Exists || result.Length == 0)
                throw new InvalidOperationException("O Real-ESRGAN não gerou todos os quadros.");
        }
    }

    private static async Task PollAsync(string directory, Action<int> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                onProgress(Directory.EnumerateFiles(directory, "*.png").Count());
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Pasta temporária não removida: {ex.Message}");
        }
    }
}
