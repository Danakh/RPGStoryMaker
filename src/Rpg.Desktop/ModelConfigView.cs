using Rpg.AI.Configuration;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rpg.AI;
using Rpg.Localization;

namespace Rpg.Desktop;

/// <summary>
/// The form of one model, shared by the Soroto bridge and Soroto Server: preset (model type), name (filled from the type and
/// the model until the player types their own), URL (or command), model (with the models found by the test, or those LM Studio
/// offers: for an LM Studio type the form looks for it as soon as it is shown), API key (kept encrypted, never shown back),
/// timeout, and a "Test" button showing what is wrong and the steps to fix it (<see cref="LlmDiagnostics"/>).
/// </summary>
public sealed class ModelConfigView : UserControl
{
    private readonly DesktopLanguage _l;
    private readonly SecretProtector _secrets;
    private readonly Func<HttpClient> _http;
    private readonly IReadOnlyList<LlmPreset> _presets;
    private readonly bool _showName;
    private ModelSettings _original = new();

    private readonly TextBlock _nameLabel = Label(), _presetLabel = Label(), _urlLabel = Label(), _modelLabel = Label(), _keyLabel = Label(), _timeoutLabel = Label(), _contextLabel = Label();
    private readonly TextBox _name = new(), _url = new(), _model = new(), _key = new() { PasswordChar = '•' };
    private readonly ComboBox _preset = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _models = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    private readonly NumericUpDown _timeout = new() { Minimum = 10, Maximum = 3600, Increment = 30, FormatString = "0" };
    /// <summary>The model's context in tokens; 0 = found on the server when it says (LM Studio), else unknown.</summary>
    private readonly NumericUpDown _context = new() { Minimum = 0, Maximum = 2_000_000, Increment = 4096, FormatString = "0" };
    /// <summary>Declared by the player: the model's terms of use allow adult content.</summary>
    private readonly CheckBox _adult = new();
    private readonly Button _test = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _lmStudio = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
    private readonly StackPanel _steps = new() { Spacing = 4 };
    private bool _testing, _loading, _listing;
    /// <summary>The name the form filled in last: while the field still holds it, it follows the type and the model.</summary>
    private string _autoName = "";
    /// <summary>The models offered under the model field: id, and whether LM Studio has it loaded (null = unknown).</summary>
    private List<(string Id, bool? Loaded)> _choices = [];
    private LocalizedText? _lmStudioMessage;
    private int _probe;
    private string _probedUrl = "";

    public ModelConfigView(DesktopLanguage language, SecretProtector secrets, Func<HttpClient> http, IReadOnlyList<LlmPreset> presets, bool showName = true)
    {
        (_l, _secrets, _http, _presets, _showName) = (language, secrets, http, presets, showName);
        _preset.ItemsSource = presets.Select(p => p.DisplayName).ToList();
        _preset.SelectionChanged += (_, _) => OnPresetChanged();
        _models.SelectionChanged += (_, _) =>
        {
            if (!_listing && _models.SelectedIndex >= 0 && _models.SelectedIndex < _choices.Count)
                _model.Text = _choices[_models.SelectedIndex].Id;
        };
        _model.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                FollowName();
        };
        _url.LostFocus += (_, _) =>
        {
            if (!string.Equals((_url.Text ?? "").Trim(), _probedUrl, StringComparison.OrdinalIgnoreCase))
                StartProbe();
        };
        _test.Click += async (_, _) => await TestAsync();

        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Field(_presetLabel, _preset));
        if (showName)
            panel.Children.Add(Field(_nameLabel, _name));
        panel.Children.Add(Field(_urlLabel, _url));
        panel.Children.Add(Field(_modelLabel, new StackPanel { Spacing = 4, Children = { _lmStudio, _model, _models } }));
        panel.Children.Add(Field(_keyLabel, _key));
        panel.Children.Add(Field(_timeoutLabel, _timeout));
        panel.Children.Add(Field(_contextLabel, _context));
        // Hidden with the adult content option until milestone 7.
        _adult.IsVisible = false;
        panel.Children.Add(_adult);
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

    /// <summary>The last look for LM Studio (done when an LM Studio type is shown or its address changes); for tests.</summary>
    public Task LastProbe { get; private set; } = Task.CompletedTask;

    public void Load(ModelSettings settings)
    {
        _loading = true;
        try
        {
            _original = settings;
            _name.Text = settings.Name;
            var index = _presets.ToList().FindIndex(p => p.Id == settings.Preset);
            _preset.SelectedIndex = index >= 0 ? index : 0;
            _url.Text = settings.BaseUrl;
            _model.Text = settings.Model;
            _key.Text = "";
            _timeout.Value = settings.TimeoutSeconds;
            _context.Value = settings.ContextTokens ?? 0;
            _adult.IsChecked = settings.AdultContent;
            _status.Text = "";
            _steps.Children.Clear();
            ShowChoices([]);
        }
        finally
        {
            _loading = false;
        }
        // A saved name equal to what the form would write keeps following the type and the model.
        _autoName = AutoName();
        if ((_name.Text ?? "").Trim().Length == 0)
            _name.Text = _autoName;
        Translate();
        StartProbe();
    }

    private LlmPreset Preset => _presets[Math.Max(0, _preset.SelectedIndex)];

    /// <summary>LM Studio's own API tells which models it has, and which are loaded.</summary>
    private bool IsLmStudio => Preset.Id == LlmPresets.LmStudio.Id || Preset.Kind == LlmProviderKind.ServerTestModel;

    /// <summary>The settings in the form; a typed API key is encrypted, an empty field keeps the previous key.</summary>
    public ModelSettings Read() => _original with
    {
        Name = _showName ? (_name.Text ?? "").Trim() : _original.Name,
        Preset = Preset.Id,
        BaseUrl = (_url.Text ?? "").Trim(),
        Model = (_model.Text ?? "").Trim(),
        ProtectedApiKey = string.IsNullOrEmpty(_key.Text) ? _original.ProtectedApiKey : _secrets.Protect(_key.Text),
        TimeoutSeconds = (int)(_timeout.Value ?? 300),
        ContextTokens = _context.Value is > 0 and var context ? (int)context : null,
        AdultContent = _adult.IsChecked == true,
    };

    private string AutoName()
    {
        var model = (_model.Text ?? "").Trim();
        return model.Length == 0 ? Preset.DisplayName : $"{Preset.DisplayName} — {model}";
    }

    /// <summary>The name follows the type and the model until the player writes another one.</summary>
    private void FollowName()
    {
        if (_loading)
            return;
        var current = (_name.Text ?? "").Trim();
        var next = AutoName();
        if (current.Length == 0 || current == _autoName)
            _name.Text = next;
        _autoName = next;
    }

    private void OnPresetChanged()
    {
        // A preset brings its URL (or command) unless the field already holds another preset's address.
        var current = (_url.Text ?? "").Trim();
        if (current.Length == 0 || _presets.Any(p => string.Equals(p.BaseUrl, current, StringComparison.OrdinalIgnoreCase)))
            _url.Text = Preset.BaseUrl;
        if (_loading)
            return;
        // The model and the models listed belonged to the previous type (no qwen3 for Claude Code).
        ShowChoices([]);
        _model.Text = ""; // the name follows (FollowName) unless the player wrote their own
        Translate();
        StartProbe();
    }

    private void ShowChoices(List<(string Id, bool? Loaded)> choices)
    {
        _choices = choices;
        _models.IsVisible = choices.Count > 0;
        RefreshChoiceLabels();
    }

    private void RefreshChoiceLabels()
    {
        _listing = true;
        try
        {
            _models.ItemsSource = _choices.Select(c => c.Loaded switch
            {
                true => $"{c.Id}  ✔ {_l.T("chargé", "loaded")}",
                false => $"{c.Id}  ({_l.T("téléchargé, pas chargé", "downloaded, not loaded")})",
                null => c.Id,
            }).ToList();
            _models.SelectedIndex = _choices.FindIndex(c => string.Equals(c.Id, (_model.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _listing = false;
        }
    }

    private void StartProbe()
    {
        var probe = ++_probe;
        if (!IsLmStudio)
        {
            _lmStudioMessage = null;
            _lmStudio.IsVisible = false;
            return;
        }
        LastProbe = ProbeAsync(probe);
    }

    /// <summary>Looks for LM Studio at the address of the form and lists its chat models, loaded ones first.</summary>
    private async Task ProbeAsync(int probe)
    {
        var url = (_url.Text ?? "").Trim();
        if (url.Length == 0)
            url = LlmPresets.LmStudio.BaseUrl;
        _probedUrl = url;
        ShowLmStudio(new LocalizedText("Recherche de LM Studio…", "Looking for LM Studio…"), null);
        IReadOnlyList<LmStudioModel> models;
        try
        {
            using var http = _http();
            http.Timeout = TimeSpan.FromSeconds(5);
            models = await ServerTestModelProvider.ChatModelsAsync(http, url);
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            if (probe == _probe)
                ShowLmStudio(new LocalizedText(
                    $"LM Studio ne répond pas à {url} : lancez LM Studio et démarrez son serveur local (onglet « Developer », ou « lms server start »), puis choisissez à nouveau ce type ou corrigez l’adresse.",
                    $"LM Studio does not answer at {url}: start LM Studio and its local server (“Developer” tab, or “lms server start”), then pick this type again or fix the address."),
                    Brushes.IndianRed);
            return;
        }
        if (probe != _probe)
            return;
        int loaded = models.Count(m => m.Loaded);
        if (models.Count == 0)
            ShowLmStudio(new LocalizedText(
                "LM Studio répond, mais n’a aucun modèle : téléchargez-en un dans LM Studio.",
                "LM Studio answers, but has no model: download one in LM Studio."), Brushes.DarkOrange);
        else if (loaded == 0)
            ShowLmStudio(new LocalizedText(
                $"LM Studio répond : {models.Count} modèle(s) téléchargé(s), aucun chargé. Chargez-en un dans LM Studio (ou choisissez-le : LM Studio le chargera à la demande si l’option est active).",
                $"LM Studio answers: {models.Count} downloaded model(s), none loaded. Load one in LM Studio (or pick it: LM Studio loads it on demand when that option is on)."),
                Brushes.DarkOrange);
        else
            ShowLmStudio(new LocalizedText(
                $"LM Studio répond : {loaded} modèle(s) chargé(s) sur {models.Count} téléchargé(s). Choisissez-en un ci-dessous.",
                $"LM Studio answers: {loaded} loaded model(s) out of {models.Count} downloaded. Pick one below."),
                Brushes.SeaGreen);
        ShowChoices([.. models.Select(m => (m.Id, (bool?)m.Loaded))]);
        if ((_model.Text ?? "").Trim().Length == 0 && loaded > 0)
        {
            _model.Text = models.First(m => m.Loaded).Id;
            RefreshChoiceLabels();
        }
    }

    private void ShowLmStudio(LocalizedText message, IBrush? color)
    {
        _lmStudioMessage = message;
        _lmStudio.Text = _l.T(message);
        if (color is null)
            _lmStudio.ClearValue(TextBlock.ForegroundProperty);
        else
            _lmStudio.Foreground = color;
        _lmStudio.Opacity = color is null ? 0.7 : 1;
        _lmStudio.IsVisible = true;
    }

    private void Translate()
    {
        _nameLabel.Text = _l.T("Nom affiché", "Display name");
        _presetLabel.Text = _l.T("Type de modèle", "Model type");
        _urlLabel.Text = Preset.Kind switch
        {
            LlmProviderKind.ClaudeCode => _l.T("Commande (claude, ou le chemin complet de claude.exe)", "Command (claude, or the full path of claude.exe)"),
            LlmProviderKind.Codex => _l.T("Commande (codex, ou le chemin complet de l’exécutable)", "Command (codex, or the full path of the executable)"),
            _ => _l.T("Adresse du serveur (se termine en général par /v1)", "Server address (usually ends with /v1)"),
        };
        _modelLabel.Text = Preset.Kind switch
        {
            LlmProviderKind.ClaudeCode => _l.T("Modèle (sonnet, opus, haiku ou un identifiant)", "Model (sonnet, opus, haiku or an id)"),
            LlmProviderKind.Codex => _l.T("Modèle (vide = celui de Codex par défaut)", "Model (empty = Codex's default)"),
            _ => _l.T("Modèle", "Model"),
        };
        _keyLabel.Text = _original.ProtectedApiKey.Length > 0
            ? _l.T("Clé d’API (enregistrée, chiffrée ; laissez vide pour la garder)", "API key (saved, encrypted; leave empty to keep it)")
            : Preset.RequiresApiKey ? _l.T("Clé d’API (obligatoire)", "API key (required)") : _l.T("Clé d’API (facultative)", "API key (optional)");
        _timeoutLabel.Text = _l.T("Délai maximal d’une réponse (secondes)", "Longest wait for an answer (seconds)");
        _contextLabel.Text = _l.T(
            "Contexte du modèle en tokens (0 = détecté : LM Studio le dit ; Ollama : la valeur d’OLLAMA_CONTEXT_LENGTH)",
            "Model context in tokens (0 = detected: LM Studio tells it; Ollama: the value of OLLAMA_CONTEXT_LENGTH)");
        _adult.Content = _l.T("Ses conditions d’utilisation permettent le contenu adulte (modèle local, ou fournisseur qui l’autorise)", "Its terms of use allow adult content (a local model, or a provider that allows it)");
        _test.Content = _testing ? _l.T("Test en cours…", "Testing…") : _l.T("Tester", "Test");
        if (_lmStudioMessage is not null)
            _lmStudio.Text = _l.T(_lmStudioMessage);
        if (_choices.Count > 0)
            RefreshChoiceLabels();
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
                ShowChoices([.. diagnosis.Models.Select(m => (m, _choices.FirstOrDefault(c => c.Id == m).Loaded))]);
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
