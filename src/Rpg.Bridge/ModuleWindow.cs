using Rpg.AI.Configuration;
using Avalonia.Controls;
using Avalonia.Layout;
using Rpg.Desktop;

namespace Rpg.Bridge;

/// <summary>Adds or edits a module: the shared model form (<see cref="ModelConfigView"/>), then Save or Cancel.</summary>
public sealed class ModuleWindow : Window
{
    public ModuleWindow(DesktopLanguage l, SecretProtector secrets, ModelSettings module)
    {
        Title = l.T("Modèle", "Model");
        Width = 520;
        Height = 640;
        var form = new ModelConfigView(l, secrets, () => new HttpClient(), ModelSettings.PlayerPresets);
        form.Load(module);
        var save = new Button { Content = l.T("Enregistrer", "Save") };
        save.Click += (_, _) => Close(form.Read());
        var cancel = new Button { Content = l.T("Annuler", "Cancel") };
        cancel.Click += (_, _) => Close(null);
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new(16),
                Spacing = 12,
                Children =
                {
                    form,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel } },
                },
            },
        };
    }
}
