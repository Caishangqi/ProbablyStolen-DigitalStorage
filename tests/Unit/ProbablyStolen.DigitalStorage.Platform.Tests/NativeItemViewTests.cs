using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

public sealed class NativeItemViewTests
{
    [TestCase(64f, 32f, 64f, 32f, 1f)]
    [TestCase(32f, 16f, 64f, 32f, 2f)]
    [TestCase(12f, 8f, 12f, 8f, 1f)]
    public void FitsSingleTile_AcceptsNativeSizeForBaseAndModifierLayers(float width, float height,
        float spriteWidth, float spriteHeight, float pixelsPerUnit)
    {
        Assert.That(NativeItemView.FitsSingleTile(true, false, width, height, spriteWidth, spriteHeight, pixelsPerUnit), Is.True);
    }

    [TestCase(true, false, 64.0005f, 32f)]
    [TestCase(true, false, 128f, 32f)]
    [TestCase(true, false, 32f, 32f)]
    [TestCase(true, false, 64f, 24f)]
    [TestCase(false, false, 64f, 32f)]
    [TestCase(true, true, 64f, 32f)]
    public void FitsSingleTile_RejectsRepetitionCroppingAndNonUniformFill(bool fillCenter, bool hasBorder, float width, float height)
    {
        Assert.That(NativeItemView.FitsSingleTile(fillCenter, hasBorder, width, height, 64f, 32f, 1f), Is.False);
    }
}
