using System.Numerics;
using System.Runtime.InteropServices;

namespace VideoDuplicateFinder.Services;

public class AudioFingerprintComparisonService
{
    private const int MaxOffset = 20;

    public double Compare(uint[] first, uint[] second)
    {
        if (first.Length == 0 || second.Length == 0)
            return 0;

        int longest = Math.Max(first.Length, second.Length);
        int maxOffset = Math.Min(MaxOffset, longest - 1);
        double bestSimilarity = 0;

        for (int offset = -maxOffset; offset <= maxOffset; offset++)
        {
            int firstStart = Math.Max(0, -offset);
            int secondStart = Math.Max(0, offset);
            int length = Math.Min(first.Length - firstStart, second.Length - secondStart);
            if (length <= 0)
                continue;

            long distance = CountDifferentBits(
                first.AsSpan(firstStart, length),
                second.AsSpan(secondStart, length));
            double similarity = 1.0 - distance / (32.0 * length);

            // Penaliza alinhamentos que comparam apenas uma pequena parte dos fingerprints.
            similarity *= Math.Sqrt((double)length / longest);
            bestSimilarity = Math.Max(bestSimilarity, similarity);
        }

        return bestSimilarity;
    }

    private static long CountDifferentBits(ReadOnlySpan<uint> first, ReadOnlySpan<uint> second)
    {
        // De 64 em 64 bits; sobra no máximo um valor.
        var firstPairs = MemoryMarshal.Cast<uint, ulong>(first);
        var secondPairs = MemoryMarshal.Cast<uint, ulong>(second);
        long distance = 0;
        for (int i = 0; i < firstPairs.Length; i++)
            distance += BitOperations.PopCount(firstPairs[i] ^ secondPairs[i]);
        if (first.Length % 2 != 0)
            distance += BitOperations.PopCount(first[^1] ^ second[^1]);
        return distance;
    }
}