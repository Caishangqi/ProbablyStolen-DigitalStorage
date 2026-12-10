using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class UiConstructionBoundaryTests
{
    private const string Factory = "ProbablyStolen.DigitalStorage.Platform/Client/UiComponentFactory.cs";
    private const string NativeFactory = "ProbablyStolen.DigitalStorage.Platform/Client/NativeControlFactory.cs";
    private const string WindowFrame = "ProbablyStolen.DigitalStorage.Platform/Client/CustomWindowFrame.cs";

    private static readonly (string? Path, Regex Pattern)[] Rules =
    {
        (null, new(@"\b(CustomUIBuilder|ItemSlotGrid|DockWindowSurface|DockView|FlyoutView|TerminalButtonView)\b")),
        (null, new(@"\b(TerminalDocks|VerticalButtonBar|RegisteredButton|RegisteredActionGroup|ButtonAppearance|ButtonState|" +
            @"ActionButton|ActionGroupButton|SelectionButton|TerminalSelectionButton|TerminalButton|TerminalAction|SettingToggleButton)\b")),
        (WindowFrame, new(@"\b(CreateWindow|BuildInto)\s*\(|\bCustomUIManager\s*\.\s*Window\s*\(")),
        (Factory, new(@"\b(SpawnElement\s*\(|CustomUIMachineryStyle\s*\.\s*Create(Frame)?\s*\(|(?:UnityEngine\s*\.\s*)?Object\s*\.\s*Instantiate\s*\()")),
        (Factory, new(@"\b(AddComponent\s*<\s*(Image|Button|Toggle|TMP_InputField|ScrollRect|TextMeshProUGUI)\s*>|new\s+GameObject\s*\([^;\r\n]*typeof\s*\(\s*RectTransform\s*\))")),
        (NativeFactory, new(@"\b(new\s+Machinery(Button|Text|ProgressBar|Intake|Stack)\s*\(|MachineryStack\s*\.\s*(Vertical|Horizontal)\s*\()")),
    };

    [Test]
    public void ProductionComposition_CreatesOwnedControlsThroughFactories()
    {
        var repository = typeof(UiConstructionBoundaryTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var production = Path.Combine(repository, "src");
        var violations = Directory.EnumerateFiles(production, "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: file, Relative: Path.GetRelativePath(production, file).Replace('\\', '/')))
            .Where(source => !source.Relative.Split('/').Any(part => part is "bin" or "obj"))
            .SelectMany(source => Violations(source.Relative, File.ReadAllText(source.File)))
            .ToArray();
        Assert.That(violations, Is.Empty);
    }

    [TestCase("CustomUIManager.Instance.CreateWindow(\"my_page\")")]
    [TestCase("CustomUIManager.Window(\"my_page\").AddWarning(message)")]
    [TestCase("new CustomUIBuilder(manager, window, container)")]
    [TestCase("manager.SpawnElement(kind, parent, window, name)")]
    [TestCase("CustomUIMachineryStyle.Create(kind, parent)")]
    [TestCase("Object.Instantiate(prefab, parent, false)")]
    [TestCase("UnityEngine.Object.Instantiate(prefab, parent, false)")]
    [TestCase("var image = root.AddComponent < Image > ()")]
    [TestCase("new GameObject(name, typeof(RectTransform), typeof(Image))")]
    [TestCase("var button = new MachineryButton(label, callback)")]
    [TestCase("internal VerticalButtonBar BuildRail()")]
    [TestCase("var action = new RegisteredButton(button, scope)")]
    [TestCase("var action = new SettingToggleButton<SizeTier>(setting, config)")]
    public void ProductionComposition_BypassFromFeaturePage_IsReported(string source)
    {
        Assert.That(Violations("FeaturePage.cs", source), Has.Exactly(1).Items);
    }

    private static IEnumerable<string> Violations(string path, string source)
    {
        source = Regex.Replace(source, @"(?m)^\s*//[^\r\n]*", string.Empty);
        return Rules.Where(rule => path != rule.Path || rule.Path == null)
            .SelectMany(rule => rule.Pattern.Matches(source).Select(match => $"{path} ({match.Value})"));
    }
}
