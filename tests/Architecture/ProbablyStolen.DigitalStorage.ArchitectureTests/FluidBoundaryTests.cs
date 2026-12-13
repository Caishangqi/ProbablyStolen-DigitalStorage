using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

/// <summary>
/// Fluid storage keeps the layer rules of item storage: its rules and editors build without the game or the engine,
/// the storage view reaches the fluid features only through registered stages, and the key layer needs only the BCL.
/// </summary>
[TestFixture]
public sealed class FluidBoundaryTests
{
    private const string Root = "ProbablyStolen.DigitalStorage";
    private const string ClientRoot = Root + ".Client";
    private const string FluidFeature = ClientRoot + ".Terminal.Features.Fluids";
    private const string KeyTypeFeature = ClientRoot + ".Terminal.Features.VisibleKeyTypes";
    private const string KeyLayer = Root + ".Api.Stacks";

    private static readonly string[] StorageCore =
    {
        ClientRoot + ".Terminal.Presentation", ClientRoot + ".Terminal.Extensions", ClientRoot + ".Interaction.Drag"
    };

    [TestCase("CommonTargetPath", "FluidMixture")]
    [TestCase("CommonTargetPath", "FluidPartitionConfig")]
    [TestCase("ClientTargetPath", "FluidPartitionEditor")]
    [TestCase("ClientTargetPath", "FluidEntryFeature")]
    public void CompiledFluidLayers_HaveNoGameOrEngineReferences(string targetKey, string fluidType)
    {
        using var stream = OpenTarget(targetKey);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();

        Assert.That(TypeNames(metadata), Has.Some.EqualTo(fluidType), "The reader must see the fluid types.");
        Assert.That(ForbiddenAssemblies(metadata), Is.Empty);
        Assert.That(ForbiddenTypes(metadata), Is.Empty);
    }

    [Test]
    public void CompiledClient_StorageCoreDoesNotDependOnFluidFeatures()
    {
        using var stream = OpenTarget("ClientTargetPath");
        using var image = new PEReader(stream);
        var graph = CommonLayerTests.NamespaceGraph.Read(image, ClientRoot);

        var violations = graph.Where(pair => StorageCore.Any(host => InNamespace(pair.Key, host)))
            .SelectMany(pair => pair.Value
                .Where(target => InNamespace(target, FluidFeature) || InNamespace(target, KeyTypeFeature))
                .Select(target => $"{pair.Key} -> {target}"))
            .ToArray();

        Assert.That(graph.Keys, Has.Some.EqualTo(FluidFeature), "The reader must see the fluid feature namespace.");
        Assert.That(graph.Keys, Has.Some.EqualTo(KeyTypeFeature), "The reader must see the shown types feature namespace.");
        Assert.That(graph[FluidFeature], Does.Contain(ClientRoot + ".Terminal.Extensions"), "The feature joins through the extension points.");
        Assert.That(violations, Is.Empty);
    }

    [Test]
    public void CompiledApiCore_KeyLayerNeedsOnlyTheBaseLibrary()
    {
        using var stream = OpenTarget("Api.CoreTargetPath");
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        var graph = CommonLayerTests.NamespaceGraph.Read(image, Root);
        var references = metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .Where(name => !IsBaseLibrary(name))
            .ToArray();

        Assert.That(TypeNames(metadata), Is.SupersetOf(new[] { "FluidKey", "FluidKeys", "KeyType" }), "The reader must see the key layer.");
        Assert.That(graph[KeyLayer], Is.Empty, "The key layer must not reach other mod namespaces.");
        Assert.That(references, Is.Empty);
    }

    [Test]
    public void Rule_RecognizesTheFluidFeatureEdge()
    {
        Assert.That(InNamespace(FluidFeature + ".Inner", FluidFeature), Is.True);
        Assert.That(InNamespace(FluidFeature + "X", FluidFeature), Is.False);
        Assert.That(IsBaseLibrary("System.Runtime"), Is.True);
        Assert.That(IsBaseLibrary("UnityEngine.CoreModule"), Is.False);
    }

    private static IEnumerable<string> TypeNames(MetadataReader metadata) =>
        metadata.TypeDefinitions.Select(handle => metadata.GetString(metadata.GetTypeDefinition(handle).Name));

    private static string[] ForbiddenAssemblies(MetadataReader metadata) => metadata.AssemblyReferences
        .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
        .Where(name => name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                       name.StartsWith("Unity.", StringComparison.Ordinal) ||
                       name.StartsWith("Assembly-CSharp", StringComparison.Ordinal) ||
                       name.Equals("0Harmony", StringComparison.Ordinal) ||
                       name.StartsWith("Steamworks", StringComparison.Ordinal))
        .ToArray();

    private static string[] ForbiddenTypes(MetadataReader metadata) => metadata.TypeReferences
        .Select(handle => metadata.GetTypeReference(handle))
        .Select(type => (Namespace: metadata.GetString(type.Namespace), Name: metadata.GetString(type.Name)))
        .Where(type => InNamespace(type.Namespace, "UnityEngine") || InNamespace(type.Namespace, "HarmonyLib") ||
                       InNamespace(type.Namespace, "Steamworks") ||
                       (type.Namespace.Length == 0 && type.Name is "GameItem" or "LiquidContainer" or "ModHelper" or "ModHook"))
        .Select(type => $"{type.Namespace}.{type.Name}")
        .ToArray();

    private static bool IsBaseLibrary(string assembly) =>
        assembly is "netstandard" or "mscorlib" || assembly == "System" || assembly.StartsWith("System.", StringComparison.Ordinal);

    private static bool InNamespace(string typeNamespace, string prefix) =>
        typeNamespace == prefix || typeNamespace.StartsWith(prefix + ".", StringComparison.Ordinal);

    private static FileStream OpenTarget(string key)
    {
        var path = typeof(FluidBoundaryTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == key).Value!;
        Assert.That(File.Exists(path), Is.True, $"Build the core projects before running architecture checks: {path}");
        return File.OpenRead(path);
    }
}
