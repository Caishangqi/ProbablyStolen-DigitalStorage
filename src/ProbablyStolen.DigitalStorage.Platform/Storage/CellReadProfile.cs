using System.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Counts the work of reading cell pages, so a terminal's first load can report how much of its cell time went to
/// reading item types and how much to walking pages. Reads run on the main thread only; a caller takes a sample before
/// and after its own step and keeps the difference.
/// </summary>
internal static class CellReadProfile
{
    private static long _pages;
    private static long _roots;
    private static long _identifyTicks;
    private static long _kept;

    internal static Sample Take() => new(_pages, _roots, _identifyTicks, _kept);

    internal static void AddPage() => _pages++;

    internal static long BeginIdentify()
    {
        _roots++;
        return Stopwatch.GetTimestamp();
    }

    internal static void EndIdentify(long start) => _identifyTicks += Stopwatch.GetTimestamp() - start;

    internal static void AddKept() => _kept++;

    internal readonly struct Sample
    {
        internal Sample(long pages, long roots, long identifyTicks, long kept) =>
            (Pages, Roots, IdentifyTicks, Kept) = (pages, roots, identifyTicks, kept);

        internal long Pages { get; }
        /// <summary>Roots whose type was read, from a kept type or the item itself.</summary>
        internal long Roots { get; }
        internal long IdentifyTicks { get; }
        /// <summary>Roots whose type came from what was kept while they stayed on their page.</summary>
        internal long Kept { get; }

        public static Sample operator -(Sample after, Sample before) => new(after.Pages - before.Pages,
            after.Roots - before.Roots, after.IdentifyTicks - before.IdentifyTicks, after.Kept - before.Kept);

        public static Sample operator +(Sample left, Sample right) => new(left.Pages + right.Pages,
            left.Roots + right.Roots, left.IdentifyTicks + right.IdentifyTicks, left.Kept + right.Kept);
    }
}
