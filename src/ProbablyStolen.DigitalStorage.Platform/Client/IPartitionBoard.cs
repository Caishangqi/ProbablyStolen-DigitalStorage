using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The cell-specific side of the partition grid. The window owns the grid, its pointer gestures, the selection and the
/// samples dragged in; a board says what each grid cell holds, applies and stores changes, and opens the page that
/// configures one slot.
/// </summary>
internal interface IPartitionBoard
{
    /// <summary>Gets the id the window's position is remembered under.</summary>
    string WindowId { get; }

    /// <summary>Gets the window title key.</summary>
    string TitleKey { get; }

    /// <summary>Gets the picture source of the grid and the drag ghost.</summary>
    ItemPictureCapture Pictures { get; }

    /// <summary>Gets the number of grid cells that can hold a slot.</summary>
    int Capacity { get; }

    /// <summary>Gets whether a free cell is left for a new slot.</summary>
    bool CanAdd { get; }

    /// <summary>Gets a value that changes whenever the stored slots change, so a delayed drop can tell it is stale.</summary>
    object Revision { get; }

    /// <summary>Gets the slot page while one is open, shown or covered.</summary>
    SubScreen? SlotScreen { get; }

    /// <summary>Gets the message shown when the window first opens, or null.</summary>
    (string Key, object[] Args)? OpeningMessage { get; }

    /// <summary>Gets the slot count shown beside the status line.</summary>
    string CountText();

    /// <summary>Gets the status line shown when there is no message, or null.</summary>
    string? IdleNote();

    /// <summary>Gets an id for the slot at a cell, or null for an empty cell.</summary>
    string? IdAt(int slot);

    /// <summary>Gets the picture of the slot at a cell, or null.</summary>
    ItemPicture? PictureAt(int slot);

    /// <summary>Starts the tooltip of an occupied cell: its title and any warnings.</summary>
    RichTextBuilder TipAt(int slot);

    /// <summary>Gets the cell a new slot dropped on <paramref name="slot"/> lands in, or -1.</summary>
    int LandingSlot(int slot);

    /// <summary>Moves a slot, swapping with one already at the target.</summary>
    PartitionChange Move(int from, int to);

    /// <summary>Removes the slots at the given cells.</summary>
    PartitionChange Delete(IReadOnlyList<int> slots);

    /// <summary>Copies the slot at a cell into the nearest free cell.</summary>
    PartitionChange Duplicate(int slot);

    /// <summary>Removes the slots the clear button may remove.</summary>
    PartitionChange Clear();

    /// <summary>
    /// Reads an item dragged onto the grid while it is still held, and gives the change to make at the cell it is
    /// dropped on, with or without detailed conditions.
    /// </summary>
    Func<int, bool, PartitionChange> ReadDropped(GameItem item);

    /// <summary>Gets where a terminal item sample would land, or -1.</summary>
    int PreviewItem(ItemKey key, int slot, bool detailed);

    /// <summary>Adds a terminal item sample; <paramref name="item"/> is a stored instance to read its state from, or null.</summary>
    PartitionChange AddItem(ItemKey key, ItemPicture? picture, GameItem? item, int slot, bool detailed);

    /// <summary>Gets where a terminal bucket sample would land, or -1.</summary>
    int PreviewFluid(int slot);

    /// <summary>Adds a terminal bucket sample.</summary>
    PartitionChange AddFluid(FluidMixture sample, int slot);

    /// <summary>Opens the page that configures the slot at a cell.</summary>
    void Configure(int slot);

    /// <summary>Shows the slot page again after the window was rebuilt.</summary>
    void Reopen();

    /// <summary>Starts listening to the cell's sources while the window is open.</summary>
    void Subscribe();

    /// <summary>Stops listening and drops the slot page when the window closes for good.</summary>
    void Closed();
}

/// <summary>What a grid change did: whether the slots changed, the cell to scroll to, and the message to show.</summary>
internal readonly struct PartitionChange
{
    private PartitionChange(bool changed, int landed, string? messageKey, object[] args)
    {
        Changed = changed;
        Landed = landed;
        MessageKey = messageKey;
        Args = args;
    }

    /// <summary>Nothing changed and nothing is said.</summary>
    internal static PartitionChange None => new(false, -1, null, Array.Empty<object>());

    /// <summary>The slots changed; <paramref name="landed"/> is the cell to show, or -1.</summary>
    internal static PartitionChange Done(int landed = -1) => new(true, landed, null, Array.Empty<object>());

    /// <summary>Nothing changed, and a message says why.</summary>
    internal static PartitionChange Refused(string key, params object[] args) => new(false, -1, key, args);

    /// <summary>Gets this change with a message.</summary>
    internal PartitionChange Saying(string key, params object[] args) => new(Changed, Landed, key, args);

    /// <summary>Gets this change with a cell to show.</summary>
    internal PartitionChange Showing(int slot) => new(Changed, slot, MessageKey, Args);

    internal bool Changed { get; }
    internal int Landed { get; }
    internal string? MessageKey { get; }
    internal object[] Args { get; }
}
