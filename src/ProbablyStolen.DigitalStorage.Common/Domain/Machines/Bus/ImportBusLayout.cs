using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// The import bus connection slots: a 4 × 4 info area surrounded by rings. Each installed slot expansion module adds
/// one stage, up to four modules, which is also how many 2 × 2 modules the base module bay holds.
/// </summary>
public static class ImportBusLayout
{
    /// <summary>The layout id.</summary>
    public const string Id = "digital_storage.import_bus";

    private static readonly string[][] Patterns =
    {
        new[] { ".####.", "#IIII#", "#IIII#", "#IIII#", "#IIII#", ".####." },
        new[] { "######", "#IIII#", "#IIII#", "#IIII#", "#IIII#", "######" },
        new[] { "..####..", ".######.", "##IIII##", "##IIII##", "##IIII##", "##IIII##", ".######.", "..####.." },
        new[] { ".######.", "########", "##IIII##", "##IIII##", "##IIII##", "##IIII##", "########", ".######." },
        new[] { "########", "########", "##IIII##", "##IIII##", "##IIII##", "##IIII##", "########", "########" },
    };

    /// <summary>Creates the validated definition.</summary>
    public static BusLayoutDefinition Create() =>
        new(Id, Patterns.Select(rows => BusLayoutPattern.Parse(rows)).ToArray());
}
