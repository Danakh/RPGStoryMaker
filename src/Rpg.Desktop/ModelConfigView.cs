using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rpg.AI;

namespace Rpg.Desktop;

/// <summary>
/// The form of one model, shared by the ORACLE bridge and ORACLE Server: name, preset, URL (or command), model (with the
/// models found by the test), API key (kept encrypted, never shown back), timeout, and a "Test" button showing what is
/// wrong and the steps to fix it (<see cref="LlmDiagnostics"/>).
/// </summary>
public sealed class ModelConfigView : UserControl
{
    private readonly DesktopLanguage _l;
    private readonly SecretProtector _secrets;
    private readonly Func<HttpClient> _http;
    private readonly IReadOnlyList<LlmPreset> _presets;
    private readonly bool _showName;
    private ModelSettings _original = new();

    private readonly TextBlock _nameLabel = Label(), _presetLabel = Label(), _urlLabel = Label(), _modelLabel = Label(), _keyLabel = Label(), _timeoutLabel = Label();
    private readonly TextBox _name = new(), _url = new(), _model = new(), _key = new() { PasswordChar = '•' };
    private readonly ComboBox _preset = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _models = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    private readonly NumericUpDown _timeout = new() { Minimum = 10, Maximum = 3600, Increment = 30, FormatString = "0" };
    private readonly Button _test = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly StackPanel _steps = new() { Spacing = 4 };
    private bool _testing;

    public ModelConfigView(DesktopLanguage language, SecretProtector secrets, Func<HttpClient> http, IReadOnlyList<LlmPreset> presets, bool showName = true)
    {
        (_l, _secrets, _http, _presets, _showName) = (language, secrets, http, presets, showName);
        _preset.ItemsSource = presets.Select(p => p.DisplayName).ToList();
        _preset.SelectionChanged += (_, _) => OnPresetChanged();
        _models.SelectionChanged += (_, _) =>
        {
            if (_models.SelectedItem is string model)
                _model.Text = model;
        };
        _test.Click += async (_, _) => await TestAsync();

        var panel = new StackPanel { Spacing = 6 };
        if (showName)
            panel.Children.Add(Field(_nameLabel, _name));
        panel.Children.Add(Field(_presetLabel, _preset));
        panel.Children.Add(Field(_urlLabel, _url));
        panel.Children.Add(Field(_modelLabel, new StackPanel { Spacing = 4, Children = { _model, _models } }));
        panel.Children.Add(Field(_keyLabel, _key));
        panel.Children.Add(Field(_timeoutLabel, _timeout));
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 6, 0, 0), Children = { _test } });
        panel.Children.Add(_status);
        panel.Children.Add(_steps);
        Content = panel;

        _l.Changed += Translate;
        DetachedFromVisualTree += (_, _) => _l.Changed -= Translate;
        Load(new ModelSettings());
    }

    private static TextBlock Label() => new() { FontSize = 12, Opacity = 0.8 };

    private static StackPanel Field(TextBlock label, Control input) => new() { Spacing = 2, Children = { label, input } };

    /// <summary>Raised when "Test" found the settings usable.</summary>
    public event Action<LlmDiagnosis>? Tested;

    public void Load(ModelSettings settings)
    {
        _original = settings;
        _name.Text = settings.Name;
        var index = _presets.ToList().FindIndex(p => p.Id == settings.Preset);
        _preset.SelectedIndex = index >= 0 ? index : 0;
        _url.Text = settings.BaseUrl;
        _model.Text = settings.Model;
        _key.Text = "";
        _timeout.Value = settings.TimeoutSeconds;
        _status.Text = "";
        _steps.Children.Clear();
        Translate();
    }

    private LlmPreset Preset => _presets[Math.Max(0, _preset.SelectedIndex)];

    /// <summary>The settings in the form; a typed API key is encrypted, an empty field keeps the previous key.</summary>
    public ModelSettings Read() => _original with
    {
        Name = _showName ? (_name.Text ?? "").Trim() : _original.Name,
        Preset = Preset.Id,
        BaseUrl = (_url.Text ?? "").Trim(),
        Model = (_model.Text ?? "").Trim(),
        ProtectedApiKey = string.IsNullOrEmpty(_key.Text) ? _original.ProtectedApiKey : _secrets.Protect(_key.Text),
        TimeoutSeconds = (int)(_timeout.Value ?? 300),
    };

    private void OnPresetChanged()
    {
        // A preset brings its URL (or command) unless the field already holds another preset's address.
        var current = (_url.Text ?? "").Trim();
        if (current.Length == 0 || _presets.Any(p => string.Equals(p.BaseUrl, current, StringComparison.OrdinalIgnoreCase)))
            _url.Text = Preset.BaseUrl;
        Translate();
    }

    private void Translate()
    {
        _nameLabel.Text = _l.T("Nom affiché", "Display name");
        _presetLabel.Text = _l.T("Type de modèle", "Model type");
        _urlLabel.Text = Preset.Kind == LlmProviderKind.ClaudeCode
            ? _l.T("Commande (claude, ou le chemin complet de claude.exe)", "Command (claude, or the full path of claude.exe)")
            : _l.T("Adresse du serveur (se termine en général par /v1)", "Server address (usually ends with /v1)");
        _modelLabel.Text = Preset.Kind == LlmProviderKind.ClaudeCode
            ? _l.T("Modèle (sonnet, opus, haiku ou un identifiant)", "Model (sonnet, opus, haiku or an id)")
            : _l.T("Modèle", "Model");
        _keyLabel.Text = _original.ProtectedApiKey.Length > 0
            ? _l.T("Clé d’API (enregistrée, chiffrée ; laissez vide pour la garder)", "API key (saved, encrypted; leave empty to keep it)")
            : Preset.RequiresApiKey ? _l.T("Clé d’API (obligatoire)", "API key (required)") : _l.T("Clé d’API (facultative)", "API key (optional)");
        _timeoutLabel.Text = _l.T("Délai maximal d’une réponse (secondes)", "Longest wait for an answer (seconds)");
        _test.Content = _testing ? _l.T("Test en cours…", "Testing…") : _l.T("Tester", "Test");
    }

    private async Task TestAsync()
    {
        _testing = true;
        _test.IsEnabled = false;
        Translate();
        _status.Text = "";
        _steps.Children.Clear();
        try
        {
            var diagnosis = await LlmDiagnostics.CheckAsync(Read().ToOptions(_secrets), _http);
            if (diagnosis.Models.Count > 0)
            {
                _models.ItemsSource = diagnosis.Models;
                _models.IsVisible = true;
            }
            if (diagnosis.Ok)
            {
                _status.Foreground = Brushes.SeaGreen;
                _status.Text = _l.T("Ce modèle répond.", "This model answers.");
                Tested?.Invoke(diagnosis);
            }
            else
            {
                _status.Foreground = Brushes.IndianRed;
                _status.Text = _l.T(diagnosis.Error!);
                int number = 1;
                foreach (var step in diagnosis.Steps)
                    _steps.Children.Add(new TextBlock { Text = $"{number++}. {_l.T(step)}", TextWrapping = TextWrapping.Wrap });
            }
        }
        finally
        {
            _testing = false;
            _test.IsEnabled = true;
            Translate();
        }
    }
}
