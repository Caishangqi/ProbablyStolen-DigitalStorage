using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

/// <summary>
/// The game's mod scanner refuses reflection whose type it cannot read, even when the type is one of this mod's own, and
/// a refused scan stops the mod from loading. Every AccessTools lookup therefore names its type literally.
/// </summary>
[TestFixture]
public sealed class ScannerReflectionTests
{
    private static readonly Regex ComputedType = new(
        @"AccessTools\s*\.\s*(Method|Field|Property|PropertyGetter|PropertySetter|DeclaredMethod|DeclaredField|DeclaredProperty|Constructor|GetDeclaredMethods)\s*\(\s*(?!typeof\s*\(|""|AccessTools\s*\.\s*TypeByName\s*\(\s*"")",
        RegexOptions.Compiled);

    private static string RepositoryRoot => typeof(ScannerReflectionTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RepositoryRoot").Value!;

    [Test]
    public void AccessToolsLookups_NameTheirTypeLiterally()
    {
        var src = Path.Combine(RepositoryRoot, "src");
        var violations = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .SelectMany(file => Lookups(Path.GetRelativePath(RepositoryRoot, file).Replace('\\', '/'), File.ReadAllText(file)))
            .ToArray();

        Assert.That(violations, Is.Empty);
    }

    [TestCase("AccessTools.Method(type, nameof(Patch.Prefix))")]
    [TestCase("AccessTools.Field(item.GetType(), \"count\")")]
    [TestCase("AccessTools.GetDeclaredMethods(owner)")]
    public void Rule_FlagsComputedTypes(string line) => Assert.That(Lookups("Foo.cs", line), Is.Not.Empty);

    [TestCase("AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.EndNight), Type.EmptyTypes)")]
    [TestCase("AccessTools.Method(\"AgriExpansion.AgriWardrobe:Morning\", Type.EmptyTypes)")]
    [TestCase("AccessTools.GetDeclaredMethods(AccessTools.TypeByName(\"NightRun.HomeReturn\"))")]
    [TestCase("// AccessTools.Method(type, name) is refused")]
    public void Rule_AllowsLiteralTypesAndComments(string line) => Assert.That(Lookups("Foo.cs", line), Is.Empty);

    private static IEnumerable<string> Lookups(string path, string text)
    {
        var code = Regex.Replace(text, @"//[^\n]*", string.Empty);
        foreach (Match match in ComputedType.Matches(code))
        {
            var line = code.Take(match.Index).Count(character => character == '\n') + 1;
            yield return $"{path}:{line} {match.Value.Trim()}";
        }
    }
}
