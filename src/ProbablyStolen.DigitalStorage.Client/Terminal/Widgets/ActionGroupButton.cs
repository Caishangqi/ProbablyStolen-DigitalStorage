using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

internal sealed class ActionGroupButton : SelectionButton
{
    private readonly RegisteredActionGroup _group;

    internal ActionGroupButton(VerticalButtonBar bar, RegisteredActionGroup group) : base(group.Id.ToString(), bar) => _group = group;

    internal Identifier GroupId => _group.Id;
    internal TerminalActionGroupLayout Layout => _group.Layout;

    public override ButtonAppearance GetAppearance(TerminalContext context) => _group.Appearance(context);

    public override IReadOnlyList<ButtonState> GetEntries(TerminalContext context) => Bar.GetGroupButtons(GroupId, context);

    public override void Select(TerminalContext context, string entryId) => Bar.PressGroupMember(GroupId, context, entryId);
}
