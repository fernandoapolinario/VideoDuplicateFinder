using System.Buffers.Binary;
using System.IO;

namespace VideoDuplicateFinder.Services;

internal static class PngStream
{
    private const uint EndChunk = 0x49454E44; // "IEND"

    /// <summary>
    /// Copia para um arquivo a próxima imagem de uma sequência de PNGs concatenados.
    /// Retorna falso quando a sequência termina.
    /// </summary>
    public static async Task<bool> CopyImageAsync(
        Stream source,
        string path,
        CancellationToken cancellationToken)
    {
        var signature = new byte[8];
        int count = await source.ReadAtLeastAsync(
            signature, signature.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (count == 0)
            return false;
        if (count < signature.Length || signature[1] != 'P' || signature[2] != 'N' || signature[3] != 'G')
            throw new InvalidDataException("Quadro inválido recebido do FFmpeg.");

        await using var file = File.Create(path);
        await file.WriteAsync(signature, cancellationToken).ConfigureAwait(false);

        var header = new byte[8];
        var buffer = new byte[1 << 16];
        while (true)
        {
            // Cada bloco: tamanho (4 bytes), tipo (4 bytes), dados e CRC (4 bytes).
            await source.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            await file.WriteAsync(header, cancellationToken).ConfigureAwait(false);

            long remaining = BinaryPrimitives.ReadUInt32BigEndian(header) + 4L;
            while (remaining > 0)
            {
                int size = (int)Math.Min(buffer.Length, remaining);
                await source.ReadExactlyAsync(buffer.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                await file.WriteAsync(buffer.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                remaining -= size;
            }

            if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)) == EndChunk)
                return true;
        }
    }
}
