using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Shows the whole text of a label cut with an ellipsis when the pointer rests on it. The label catches the pointer
/// only while its text is cut, so a label that fits shows no hint and lets the pointer through.
/// </summary>
internal sealed class EllipsisHint : MonoBehaviour
{
    private TMP_Text? _text;
    private Graphic? _target;
    private float _checkedWidth = -1f;
    private float _textWidth = -1f;
    private string? _measuredText;

    /// <summary>Gives <paramref name="label"/> a hint with <paramref name="fullText"/> for when its text is cut.</summary>
    internal static void Attach(CustomUIElement label, string fullText)
    {
        if (label?.root == null || label.text == null) return;
        TerminalTooltipPresenter.SetText(label, fullText);
        var hint = label.root.GetComponent<EllipsisHint>() ?? label.root.AddComponent<EllipsisHint>();
        hint._text = label.text;
        hint._target = label.image != null ? label.image : label.text;
        hint._checkedWidth = hint._textWidth = -1f;
        hint._measuredText = null;
        hint._target.raycastTarget = false;
    }

    // The text's own width is read once it is shown, as an inactive text measures nothing, and again when the text
    // changes; otherwise only a change of the label's width is checked.
    private void LateUpdate()
    {
        if (_text == null || _target == null) return;
        if (_textWidth < 0f || !string.Equals(_measuredText, _text.text, System.StringComparison.Ordinal))
        {
            _measuredText = _text.text;
            _textWidth = _text.preferredWidth;
            _checkedWidth = -1f;
        }

        var width = _text.rectTransform.rect.width;
        if (Mathf.Approximately(width, _checkedWidth)) return;
        _checkedWidth = width;
        _target.raycastTarget = _textWidth > width + 0.5f;
    }
}
