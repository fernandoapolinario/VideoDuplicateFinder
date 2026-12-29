using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

/// <summary>
/// Guarda metadados e fingerprints entre execuções. Cada vídeo tem seus próprios arquivos, então
/// tarefas paralelas não disputam o mesmo arquivo e uma análise cancelada mantém o que já fez.
/// </summary>
public sealed class AnalysisCacheService
{
    // Mude ao alterar o formato ou o cálculo do áudio: as entradas antigas deixam de valer.
    private const string VersionFolder = "v2";
    private const string MetadataSuffix = ".meta.json";
    private const string FingerprintSuffix = ".fp.json";
    private const string LegacyMetadataFile = "metadata_cache.json";
    private const string LegacyFingerprintFile = "fingerprints_cache.json";

    private const string FolderName = "VideoDuplicateFinder Cache";

    private readonly object _importLock = new();

    // Leituras e gravações ocorrem em paralelo; mover ou limpar exige exclusividade.
    private readonly ReaderWriterLockSlim _accessLock = new();
    private readonly string _settingsPath;
    private string _directory;
    private bool _importChecked;

    public AnalysisCacheService(string? directory = null, string? settingsPath = null)
    {
        string applicationData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "VideoDuplicateFinder");
        _settingsPath = settingsPath ?? Path.Combine(applicationData, "cache-folder.txt");
        _directory = directory ?? LoadDirectory() ?? Path.Combine(applicationData, "Cache");
    }

    /// <summary>Pasta em que o cache está gravado.</summary>
    public string CurrentDirectory => _directory;

    /// <summary>Falso quando a unidade escolhida não está conectada.</summary>
    public bool IsAvailable => Directory.Exists(Path.GetPathRoot(_directory));

    /// <summary>Compartilhado pelas abas, que leem os mesmos metadados.</summary>
    public static AnalysisCacheService Shared { get; } = new();

    private string EntryDirectory => Path.Combine(_directory, VersionFolder);

    public VideoFile? GetMetadata(string filePath) => Read<VideoFile>(filePath, MetadataSuffix);

    public void SaveMetadata(VideoFile video) => Save(video.FullPath, MetadataSuffix, video);

    public CachedAnalysis? GetAnalysis(string filePath) => Read<CachedAnalysis>(filePath, FingerprintSuffix);

    public void SaveAnalysis(string filePath, CachedAnalysis analysis) =>
        Save(filePath, FingerprintSuffix, analysis);

    public long GetSize()
    {
        try
        {
            return GetCacheFiles().Sum(file => file.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Remove só os arquivos do cache; os vídeos nunca são tocados.</summary>
    public void Clear()
    {
        _accessLock.EnterWriteLock();
        try
        {
            foreach (var file in GetCacheFiles())
                file.Delete();
        }
        finally
        {
            _accessLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Move o cache para uma subpasta própria dentro de <paramref name="parentFolder"/> e lembra a
    /// escolha. Os arquivos antigos só são apagados depois que tudo foi copiado.
    /// </summary>
    public void MoveTo(string parentFolder)
    {
        string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parentFolder));
        string target = string.Equals(Path.GetFileName(parent), FolderName, StringComparison.OrdinalIgnoreCase)
            ? parent
            : Path.Combine(parent, FolderName);
        if (string.Equals(target, Path.GetFullPath(_directory), StringComparison.OrdinalIgnoreCase))
            return;

        _accessLock.EnterWriteLock();
        var created = new List<string>();
        try
        {
            string source = _directory;
            var files = GetCacheFiles();
            Directory.CreateDirectory(Path.Combine(target, VersionFolder));
            foreach (var file in files)
            {
                string destination = Path.Combine(target, Path.GetRelativePath(source, file.FullName));
                bool exists = File.Exists(destination);
                if (exists && File.GetLastWriteTimeUtc(destination) >= file.LastWriteTimeUtc)
                    continue;

                if (!exists)
                    created.Add(destination);
                file.CopyTo(destination, overwrite: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, target);
            _directory = target;
            _importChecked = false;

            DeleteLeftovers(source, files.Select(file => file.FullName));
        }
        catch
        {
            // Nada muda: o cache continua na pasta atual.
            if (!string.Equals(_directory, target, StringComparison.OrdinalIgnoreCase))
                DeleteLeftovers(target, created);
            throw;
        }
        finally
        {
            _accessLock.ExitWriteLock();
        }
    }

    private static void DeleteLeftovers(string directory, IEnumerable<string> files)
    {
        try
        {
            foreach (string file in files)
                File.Delete(file);

            // Só remove pastas vazias; qualquer outro arquivo é preservado.
            foreach (string folder in new[] { Path.Combine(directory, VersionFolder), directory })
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Sobras do cache não removidas: {ex.Message}");
        }
    }

    private string? LoadDirectory()
    {
        try
        {
            string directory = File.Exists(_settingsPath) ? File.ReadAllText(_settingsPath).Trim() : string.Empty;
            return Path.IsPathFullyQualified(directory) ? directory : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Pasta do cache não lida: {ex.Message}");
            return null;
        }
    }

    private List<FileInfo> GetCacheFiles()
    {
        var files = new List<FileInfo>();
        var entries = new DirectoryInfo(EntryDirectory);
        if (entries.Exists)
        {
            files.AddRange(entries.EnumerateFiles().Where(file =>
                file.Name.EndsWith(MetadataSuffix, StringComparison.Ordinal) ||
                file.Name.EndsWith(FingerprintSuffix, StringComparison.Ordinal) ||
                file.Extension == ".tmp"));
        }

        files.AddRange(new[] { LegacyMetadataFile, LegacyFingerprintFile }
            .Select(name => new FileInfo(Path.Combine(_directory, name)))
            .Where(file => file.Exists));
        return files;
    }

    private T? Read<T>(string filePath, string suffix) where T : class
    {
        _accessLock.EnterReadLock();
        try
        {
            ImportLegacyCache();
            string entryPath = GetEntryPath(filePath, suffix);
            if (!File.Exists(entryPath))
                return null;

            var entry = JsonSerializer.Deserialize<Entry<T>>(File.ReadAllBytes(entryPath));
            var file = new FileInfo(filePath);
            return entry is not null &&
                file.Exists &&
                entry.FileSize == file.Length &&
                entry.LastModifiedUtc == file.LastWriteTimeUtc
                    ? entry.Value
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // O cache é opcional: sem ele, o vídeo é analisado de novo.
            Debug.WriteLine($"Cache ignorado para {filePath}: {ex.Message}");
            return null;
        }
        finally
        {
            _accessLock.ExitReadLock();
        }
    }

    private void Save<T>(string filePath, string suffix, T value) where T : class
    {
        _accessLock.EnterReadLock();
        try
        {
            var file = new FileInfo(filePath);
            if (file.Exists)
                WriteEntry(filePath, suffix, new Entry<T>(file.Length, file.LastWriteTimeUtc, value));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Cache não gravado para {filePath}: {ex.Message}");
        }
        finally
        {
            _accessLock.ExitReadLock();
        }
    }

    private void WriteEntry<T>(string filePath, string suffix, Entry<T> entry)
    {
        Directory.CreateDirectory(EntryDirectory);

        // O arquivo temporário evita entradas pela metade se o programa for fechado.
        string temporary = Path.Combine(EntryDirectory, $"{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(entry));
        File.Move(temporary, GetEntryPath(filePath, suffix), overwrite: true);
    }

    private string GetEntryPath(string filePath, string suffix)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(filePath).ToUpperInvariant()));
        return Path.Combine(EntryDirectory, Convert.ToHexString(hash, 0, 16) + suffix);
    }

    /// <summary>Aproveita as análises feitas com o formato anterior, de arquivo único.</summary>
    private void ImportLegacyCache()
    {
        lock (_importLock)
        {
            if (_importChecked)
                return;
            _importChecked = true;

            ImportLegacyFile<LegacyMetadata>(
                LegacyMetadataFile, MetadataSuffix, item => (item.VideoFile?.FullPath, item.VideoFile));
            ImportLegacyFile<LegacyFingerprint>(
                LegacyFingerprintFile, FingerprintSuffix, item => (
                    item.Fingerprint?.VideoPath,
                    item.Fingerprint is null ? null : new CachedAnalysis(item.Fingerprint, null, FrameVersion: 0)));
        }
    }

    private void ImportLegacyFile<TItem>(
        string fileName,
        string suffix,
        Func<TItem, (string? Path, object? Value)> convert) where TItem : LegacyItem
    {
        string legacyPath = Path.Combine(_directory, fileName);
        try
        {
            if (!File.Exists(legacyPath))
                return;

            Dictionary<string, TItem>? items = null;
            try
            {
                items = JsonSerializer.Deserialize<Dictionary<string, TItem>>(File.ReadAllBytes(legacyPath));
            }
            catch (JsonException ex)
            {
                Debug.WriteLine($"Cache antigo corrompido: {ex.Message}");
            }

            foreach (var item in items?.Values ?? Enumerable.Empty<TItem>())
            {
                var (path, value) = convert(item);
                if (string.IsNullOrEmpty(path) || value is null || File.Exists(GetEntryPath(path, suffix)))
                    continue;

                WriteEntry(path, suffix, new Entry<object>(
                    item.FileSize, item.LastModified.ToUniversalTime(), value));
            }

            File.Delete(legacyPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // O arquivo antigo permanece para uma nova tentativa.
            Debug.WriteLine($"Cache antigo não importado: {ex.Message}");
        }
    }

    private sealed record Entry<T>(long FileSize, DateTime LastModifiedUtc, T Value);

    private abstract class LegacyItem
    {
        public long FileSize { get; set; }

        public DateTime LastModified { get; set; }
    }

    private sealed class LegacyMetadata : LegacyItem
    {
        public VideoFile? VideoFile { get; set; }
    }

    private sealed class LegacyFingerprint : LegacyItem
    {
        public VideoFingerprint? Fingerprint { get; set; }
    }
}

/// <param name="FrameVersion">Versão da extração de quadros; se for antiga, só o áudio é aproveitado.</param>
public sealed record CachedAnalysis(VideoFingerprint Fingerprint, byte[]? Thumbnail, int FrameVersion)
{
    public const int CurrentFrameVersion = 1;

    public bool HasCurrentFrames => FrameVersion == CurrentFrameVersion;
}