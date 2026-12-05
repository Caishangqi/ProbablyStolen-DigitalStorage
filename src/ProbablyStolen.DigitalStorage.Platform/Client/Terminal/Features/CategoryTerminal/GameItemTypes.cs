using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>The game's item types as built-in categories, with the names and colors the game shows for them.</summary>
internal static class GameItemTypes
{
    private static bool _reported;

    /// <summary>
    /// Reads the game's type lists. A failed read gives no built-in categories (custom ones still work) and is
    /// reported once per session, since every window open would repeat it.
    /// </summary>
    internal static IReadOnlyList<TerminalCategory> Categories(Action<string> warn)
    {
        try
        {
            return BuiltInCategories.Create(TypeHelper.ALL_TYPES_LIST, TypeHelper.MAJOR_TYPES_LIST);
        }
        catch (Exception error)
        {
            if (!_reported)
            {
                _reported = true;
                warn($"category_types failed={error.GetType().Name}");
            }

            return Array.Empty<TerminalCategory>();
        }
    }

    internal static string DisplayName(string type) => RuleText.TypeName(type);

    /// <summary>Gets the color the game marks a type with, or the body text color when the game cannot give one.</summary>
    internal static Color Color(string type)
    {
        try
        {
            return TypeHelper.GetTypeColor(type);
        }
        catch
        {
            return MachineryStyle.BODY_TEXT;
        }
    }
}
