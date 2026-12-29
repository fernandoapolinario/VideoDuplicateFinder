namespace VideoDuplicateFinder.Models;

/// <param name="ShortSide">Altura final (lado menor), ou nulo quando usa <paramref name="Factor"/>.</param>
/// <param name="Factor">Multiplicador da resolução original.</param>
public sealed record UpscaleTarget(string Name, string FileSuffix, int? ShortSide, int Factor)
{
    public const int MaxDimension = 8192;

    public static IReadOnlyList<UpscaleTarget> All { get; } =
    [
        new("1080p (Full HD)", "1080p", 1080, 0),
        new("1440p (Quad HD)", "1440p", 1440, 0),
        new("2160p (4K)", "4K", 2160, 0),
        new("2x o original", "2x", null, 2),
        new("3x o original", "3x", null, 3),
        new("4x o original", "4x", null, 4),
        new("Manter original", "original", null, 1)
    ];

    public bool KeepsResolution => Factor == 1;

    public (int Width, int Height) GetOutputSize(int width, int height)
    {
        double scale = ShortSide is { } side
            ? side / (double)Math.Max(1, Math.Min(width, height))
            : Factor;
        return (ToEven(width * scale), ToEven(height * scale));
    }

    // Expressões em vez de números: o FFmpeg aplica a rotação do vídeo antes do filtro.
    // "inputScale" desconta a ampliação que a IA já aplicou à imagem de entrada.
    public string GetScaleArguments(int inputScale = 1) => ShortSide is { } side
        ? $"w='if(gt(iw,ih),-2,{side})':h='if(gt(iw,ih),{side},-2)'"
        : $"w='trunc(iw*{Factor}/{inputScale}/2)*2':h='trunc(ih*{Factor}/{inputScale}/2)*2'";

    private static int ToEven(double value) => (int)Math.Round(value / 2) * 2;
}

/// <param name="Scales">Ampliações que o modelo oferece, em ordem crescente.</param>
/// <param name="BatchSize">Quadros por lote: lotes maiores recarregam menos vezes o modelo.</param>
public sealed record UpscaleAiModel(string Name, IReadOnlyList<int> Scales, int BatchSize)
{
    /// <summary>Menor ampliação suficiente para o destino; o ajuste final é feito depois.</summary>
    public int GetScale(UpscaleTarget target, int width, int height)
    {
        var (outputWidth, _) = target.GetOutputSize(width, height);
        double needed = outputWidth / (double)Math.Max(1, width);
        foreach (int scale in Scales)
        {
            if (scale >= needed - 0.01)
                return scale;
        }

        return Scales[^1];
    }
}

public sealed record UpscaleMethod(
    string Name,
    string Description,
    string BeforeScale,
    string AfterScale,
    UpscaleAiModel? AiModel = null)
{
    public static IReadOnlyList<UpscaleMethod> All { get; } =
    [
        new("Nítido", "Lanczos com realce de detalhes. Bom para a maioria dos vídeos.",
            "", ",cas=0.5"),
        new("Restaurar", "Reduz ruído e artefatos antes de ampliar. Para vídeos antigos ou muito comprimidos.",
            "hqdn3d=3:2:4:3,", ",cas=0.6"),
        new("Suave", "Só Lanczos, sem realce. O mais fiel ao original.",
            "", ""),
        new("IA – rápida", "Real-ESRGAN leve: contornos limpos, ideal para animação. Alguns quadros por segundo; requer placa com Vulkan.",
            "", "", new("realesr-animevideov3", [2, 3, 4], 96)),
        new("IA – realista", "Real-ESRGAN completo: recria texturas em filmagens. Extremamente lento, vários segundos por quadro; use em trechos curtos.",
            "", "", new("realesrgan-x4plus", [4], 8))
    ];

    // A interpolação vem antes da ampliação: processa menos pixels e fica bem mais rápida.
    public string BuildFilter(UpscaleTarget target, UpscaleFrameRate? frameRate = null) =>
        $"{BeforeScale}{frameRate?.Filter}scale={target.GetScaleArguments()}:flags=lanczos,format=yuv420p{AfterScale}";
}

public sealed record UpscaleFrameRate(string Name, string Description, string Filter)
{
    public const int Interpolated = 60;

    public static IReadOnlyList<UpscaleFrameRate> All { get; } =
    [
        new("Original", "Mantém os quadros por segundo do vídeo.", ""),
        new("60 fps – fluido (lento)",
            "Cria quadros novos acompanhando o movimento. Melhor resultado, mas muito demorado.",
            $"minterpolate=fps={Interpolated}:mi_mode=mci:mc_mode=obmc,"),
        new("60 fps – rápido",
            "Mistura os quadros vizinhos. Rápido, mas pode deixar rastros em movimentos.",
            $"framerate=fps={Interpolated},")
    ];

    public bool IsInterpolated => Filter.Length > 0;
}

public sealed record UpscaleEncoder(string Name, IReadOnlyList<string> Arguments, bool IsHevc)
{
    public static IReadOnlyList<UpscaleEncoder> All { get; } =
    [
        new("H.264 – processador", ["-c:v", "libx264", "-preset", "medium", "-crf", "18"], false),
        new("HEVC – placa NVIDIA (mais rápido)",
            ["-c:v", "hevc_nvenc", "-preset", "p5", "-cq", "20", "-b:v", "0"], true)
    ];
}

public sealed record UpscaleOptions(
    UpscaleTarget Target,
    UpscaleMethod Method,
    UpscaleEncoder Encoder,
    UpscaleFrameRate FrameRate);
