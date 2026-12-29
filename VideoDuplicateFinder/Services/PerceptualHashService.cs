using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VideoDuplicateFinder.Services;

public class PerceptualHashService
{
    private const int Size = 32;
    private const int HashSize = 8;
    private static readonly double[,] Cosines = CreateCosines();

    public ulong ComputeHash(byte[] imageBytes)
    {
        using var stream = new MemoryStream(imageBytes, writable: false);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);
        BitmapSource source = decoder.Frames[0];

        var scaled = new TransformedBitmap(
            source,
            new ScaleTransform(
                Size / (double)source.PixelWidth,
                Size / (double)source.PixelHeight));
        var grayscale = new FormatConvertedBitmap(
            scaled,
            PixelFormats.Gray8,
            null,
            0);

        byte[] pixelBytes = new byte[Size * Size];
        grayscale.CopyPixels(pixelBytes, Size, 0);

        double[,] pixels = new double[Size, Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                pixels[y, x] = pixelBytes[y * Size + x];
            }
        }

        double[,] coefficients = new double[HashSize, HashSize];

        for (int v = 0; v < HashSize; v++)
        {
            for (int u = 0; u < HashSize; u++)
            {
                double sum = 0;

                for (int y = 0; y < Size; y++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        sum += pixels[y, x]
                            * Cosines[u, x]
                            * Cosines[v, y];
                    }
                }

                coefficients[v, u] = sum;
            }
        }

        var values = new List<double>();

        for (int v = 0; v < HashSize; v++)
        {
            for (int u = 0; u < HashSize; u++)
            {
                if (u == 0 && v == 0)
                    continue;

                values.Add(coefficients[v, u]);
            }
        }

        double median = values.OrderBy(x => x).ElementAt(values.Count / 2);

        ulong hash = 0;
        int bit = 0;

        for (int v = 0; v < HashSize; v++)
        {
            for (int u = 0; u < HashSize; u++)
            {
                if (u == 0 && v == 0)
                    continue;

                if (coefficients[v, u] > median)
                {
                    hash |= 1UL << bit;
                }

                bit++;
            }
        }

        return hash;
    }

    private static double[,] CreateCosines()
    {
        var cosines = new double[HashSize, Size];
        for (int frequency = 0; frequency < HashSize; frequency++)
        {
            for (int position = 0; position < Size; position++)
            {
                cosines[frequency, position] =
                    Math.Cos((2 * position + 1) * frequency * Math.PI / (2 * Size));
            }
        }

        return cosines;
    }

    public int CalculateDistance(ulong hash1, ulong hash2)
    {
        return System.Numerics.BitOperations.PopCount(hash1 ^ hash2);
    }

    public double CalculateSimilarity(ulong hash1, ulong hash2)
    {
        int distance = CalculateDistance(hash1, hash2);

        return 1.0 - (distance / 63.0);
    }
}
