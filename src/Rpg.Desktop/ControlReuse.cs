using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;

namespace Rpg.Desktop;

/// <summary>
/// The windows rebuild their content (language, state, database created…) but keep some controls in fields, so that what is
/// typed, selected or logged survives. A control can only have one parent: before a rebuild, those controls are taken out of
/// the previous content, otherwise Avalonia throws ("already has a visual parent") and the application stops.
/// </summary>
public static class ControlReuse
{
    /// <summary>Takes every control held in a field of <paramref name="owner"/> (the window itself excepted) out of its parent.</summary>
    public static void DetachFields(object owner)
    {
        foreach (var field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            if (typeof(Control).IsAssignableFrom(field.FieldType) && field.GetValue(owner) is Control control && !ReferenceEquals(control, owner))
                Detach(control);
    }

    public static void Detach(Control control)
    {
        switch (control.Parent)
        {
            case Panel panel:
                panel.Children.Remove(control);
                break;
            case ContentControl content when ReferenceEquals(content.Content, control):
                content.Content = null;
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, control):
                decorator.Child = null;
                break;
            case ContentPresenter presenter when ReferenceEquals(presenter.Content, control):
                presenter.Content = null;
                break;
        }
    }
}
