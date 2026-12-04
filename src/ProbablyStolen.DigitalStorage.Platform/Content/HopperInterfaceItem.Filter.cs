using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class HopperInterfaceItem
{
    internal const string EnabledTag = "digital_storage.hopper_interface.output_enabled";

    internal static bool Enabled(GameItem? intake) => intake?.IsTag(EnabledTag) == true && intake.GetTagReadonly(EnabledTag).GetBool();

    internal static Func<string, bool>? ReadExportFilter(GameItem intake)
    {
        if (!Enabled(intake)) return null;
        var mode = HopperHelper.GetFilterMode(intake);
        if (mode == HopperHelper.FILTER_ALL) return IsCargoId;

        var listed = new HashSet<string>(HopperHelper.GetFilterList(intake).Where(IsCargoId), StringComparer.Ordinal);
        return mode switch
        {
            HopperHelper.FILTER_BLOCK => id => IsCargoId(id) && !listed.Contains(id),
            HopperHelper.FILTER_ALLOW when listed.Count > 0 => listed.Contains,
            _ => null
        };

        static bool IsCargoId(string id) => id != HopperHelper.INTAKE_ID && id != HopperHelper.OUTLET_ID;
    }
}
