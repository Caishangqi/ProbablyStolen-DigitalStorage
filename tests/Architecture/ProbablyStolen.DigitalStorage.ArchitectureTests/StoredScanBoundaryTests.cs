using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

/// <summary>
/// The mod calls the game's item scans only through <c>StoredScans</c>, so every call states whether it simulates the
/// store or asks what the player has.
/// </summary>
[TestFixture]
public sealed class StoredScanBoundaryTests
{
    private static readonly Regex NativeScanCall = new(@"\.\s*(FindAllItem|GetAllItems|GetAllOwnedItems|GetParkedItems)\s*\(", RegexOptions.Compiled);
    private const string Entry = "src/ProbablyStolen.DigitalStorage.Platform/Storage/StoredScans.cs";

    private static string RepositoryRoot => typeof(StoredScanBoundaryTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RepositoryRoot").Value!;

    [Test]
    public void NativeItemScans_AreCalledOnlyFromStoredScans()
    {
        var src = Path.Combine(RepositoryRoot, "src");
        var violations = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .Select(file => (Relative: Path.GetRelativePath(RepositoryRoot, file).Replace('\\', '/'), Text: File.ReadAllText(file)))
            .Where(source => source.Relative != Entry)
            .SelectMany(source => Calls(source.Relative, source.Text))
            .ToArray();

        Assert.That(violations, Is.Empty);
    }

    [TestCase("foreach (var item in PlayerStore.Instance.FindAllItem())")]
    [TestCase("EmporiumEntry.Instance\n    .GetAllItems()")]
    [TestCase("store.GetAllOwnedItems(false, true)")]
    [TestCase("HiddenStashHelper.GetParkedItems()")]
    public void Rule_FlagsDirectCalls(string line) => Assert.That(Calls("Foo.cs", line), Is.Not.Empty);

    [TestCase("AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem), new[] { typeof(bool) })")]
    [TestCase("// the game's GetAllItems() walks into cell pages")]
    public void Rule_IgnoresPatchTargetsAndComments(string line) => Assert.That(Calls("Foo.cs", line), Is.Empty);

    private static IEnumerable<string> Calls(string path, string text)
    {
        var code = Regex.Replace(text, @"//[^\n]*", string.Empty);
        foreach (Match match in NativeScanCall.Matches(code)) yield return $"{path} calls {match.Groups[1].Value}";
    }
}
