using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rendering;

/// <summary>Draws the terminal entries of one key type that have no stored item to take a picture from.</summary>
internal interface IKeyRenderer
{
    /// <summary>Gets whether this renderer draws the key.</summary>
    bool Handles(Key key);

    /// <summary>Gets the slot picture of an entry; the slot badge shows the amount separately.</summary>
    ItemPicture Picture(TerminalEntry entry);
}
