using Avalonia.Controls.Primitives;

namespace SeekAndDecode.App.Views;

/// <summary>
/// A toggle button that is one choice of a group (the view modes of the Frame viewer): a click turns it on, a click while it is on keeps it on.
/// Another choice of the group turns it off through its binding. Looks like a ToggleButton.
/// </summary>
public class ChoiceButton : ToggleButton
{
    protected override Type StyleKeyOverride => typeof(ToggleButton);

    protected override void Toggle()
    {
        if (IsChecked != true)
        {
            base.Toggle();
        }
    }
}
