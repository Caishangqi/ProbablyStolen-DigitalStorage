using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

public sealed class NativeItemSourceTests
{
    [SetUp]
    public void RegisterMod()
    {
        Func<GameItem> factory = () => new GameItem("modded");
        DirectoryMaster.ItemFactories["modded"] = factory;
        ModSourceHelper.ModsByFactory[factory] = new LoadedMod
        {
            Manifest = new ModManifest { ID = "digital_storage", Name = "Digital Storage" }
        };
        DirectoryMaster.ItemFactories["vanilla"] = () => new GameItem("vanilla");
    }

    [TearDown]
    public void Clear()
    {
        DirectoryMaster.ItemFactories.Clear();
        ModSourceHelper.ModsByFactory.Clear();
        ModSourceHelper.ItemModName = null;
    }

    [Test]
    public void SearchNames_KeepTheManifestNameNextToATranslatedOne()
    {
        ModSourceHelper.ItemModName = _ => "数字存储";

        Assert.That(NativeItemSource.SearchNames(new GameItem("modded")),
            Is.EqualTo(new[] { "数字存储", "Digital Storage", "DigitalStorage", "digital_storage" }));
    }

    [TestCase("vanilla")]
    [TestCase("unregistered")]
    public void SearchNames_AreEmptyWithoutAMod(string identifier) =>
        Assert.That(NativeItemSource.SearchNames(new GameItem(identifier)), Is.Empty);

    [Test]
    public void SearchNames_PreferAnExplicitSourceEvenWhenItsModIsNotRunning()
    {
        ModSourceHelper.ItemModName = _ => "Removed Mod";
        var item = new GameItem("modded");
        item.ModifyTag(ModHelper.MOD_ID_TAG, tag => tag.Enable().SetString("removed_mod"));

        Assert.That(NativeItemSource.SearchNames(item), Is.EqualTo(new[] { "Removed Mod", "RemovedMod", "removed_mod" }));
    }

    [Test]
    public void ModIdOf_FallsBackToTheFactoryWhenTheSourceTagIsEmpty()
    {
        var item = new GameItem("modded");
        item.ModifyTag(ModHelper.MOD_ID_TAG, tag => tag.Enable().SetString(string.Empty));

        Assert.That(NativeItemSource.ModIdOf(item), Is.EqualTo("digital_storage"));
    }
}
