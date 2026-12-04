using System.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Counts the work of reading cell pages, so a terminal's first load can report how much of its cell time went to
/// reading item types and how much to walking pages, and within reading types which way each type was found. Reads run
/// on the main thread only; a caller takes a sample before and after its own step and keeps the difference.
/// </summary>
internal static class CellReadProfile
{
    private static long _pages;
    private static long _roots;
    private static long _identifyTicks;
    private static long _kept;
    private static long _saved;
    private static long _parseTicks;
    private static long _savedTicks;
    private static long _keepTicks;
    private static long _fullTicks;
    private static long _preparsed;

    internal static Sample Take() => new(_pages, _roots, _identifyTicks, _kept, _saved, _parseTicks, _savedTicks,
        _keepTicks, _fullTicks, _preparsed);

    internal static long Mark() => Stopwatch.GetTimestamp();

    internal static void AddPage() => _pages++;

    internal static long BeginIdentify()
    {
        _roots++;
        return Stopwatch.GetTimestamp();
    }

    internal static void EndIdentify(long start) => _identifyTicks += Stopwatch.GetTimestamp() - start;

    internal static void AddKept() => _kept++;

    internal static void AddSaved() => _saved++;

    internal static void AddPreparsed() => _preparsed++;

    internal static void AddParse(long start) => _parseTicks += Stopwatch.GetTimestamp() - start;

    internal static void AddSavedLookup(long start) => _savedTicks += Stopwatch.GetTimestamp() - start;

    internal static void AddKeep(long start) => _keepTicks += Stopwatch.GetTimestamp() - start;

    internal static void AddFull(long start) => _fullTicks += Stopwatch.GetTimestamp() - start;

    internal readonly struct Sample
    {
        internal Sample(long pages, long roots, long identifyTicks, long kept, long saved, long parseTicks,
            long savedTicks, long keepTicks, long fullTicks, long preparsed)
        {
            Preparsed = preparsed;
            Pages = pages;
            Roots = roots;
            IdentifyTicks = identifyTicks;
            Kept = kept;
            Saved = saved;
            ParseTicks = parseTicks;
            SavedTicks = savedTicks;
            KeepTicks = keepTicks;
            FullTicks = fullTicks;
        }

        internal long Pages { get; }
        /// <summary>Roots whose type was read, from a kept type or the item itself.</summary>
        internal long Roots { get; }
        internal long IdentifyTicks { get; }
        /// <summary>Roots whose type came from what was kept while they stayed on their page.</summary>
        internal long Kept { get; }
        /// <summary>Roots whose type came from the record saved on their cell (<see cref="CellContentsTag"/>).</summary>
        internal long Saved { get; }
        /// <summary>Time reading cells' saved records, once per cell; part of <see cref="SavedTicks"/>.</summary>
        internal long ParseTicks { get; }
        /// <summary>Time looking roots up in saved records, whether found or not, parsing included.</summary>
        internal long SavedTicks { get; }
        /// <summary>Time keeping a found type for a root, from a record or a full read.</summary>
        internal long KeepTicks { get; }
        /// <summary>Time reading the type from the item itself.</summary>
        internal long FullTicks { get; }
        /// <summary>Cells whose saved record was taken as read on a worker after the game loaded.</summary>
        internal long Preparsed { get; }

        public static Sample operator -(Sample after, Sample before) => new(after.Pages - before.Pages,
            after.Roots - before.Roots, after.IdentifyTicks - before.IdentifyTicks, after.Kept - before.Kept,
            after.Saved - before.Saved, after.ParseTicks - before.ParseTicks, after.SavedTicks - before.SavedTicks,
            after.KeepTicks - before.KeepTicks, after.FullTicks - before.FullTicks, after.Preparsed - before.Preparsed);

        public static Sample operator +(Sample left, Sample right) => new(left.Pages + right.Pages,
            left.Roots + right.Roots, left.IdentifyTicks + right.IdentifyTicks, left.Kept + right.Kept,
            left.Saved + right.Saved, left.ParseTicks + right.ParseTicks, left.SavedTicks + right.SavedTicks,
            left.KeepTicks + right.KeepTicks, left.FullTicks + right.FullTicks, left.Preparsed + right.Preparsed);
    }
}
