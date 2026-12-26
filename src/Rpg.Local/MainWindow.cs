using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Desktop;
using Rpg.Localization;
using Rpg.Server;

namespace Rpg.Local;

/// <summary>
/// The window of Soroto on this machine: the server's state and address (open in the browser), the models of this computer
/// (add, detect, edit, remove; tested in the background), start with the session, language. Closed or minimized, it hides in
/// the notification area: Soroto keeps running until "Quit".
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly AutoStart SessionStart = new("Soroto", "soroto");

    private readonly DesktopLanguage _l;
    private readonly ListBox _models = new() { MinHeight = 120 };
    private LocalServer? _server;
    private string? _error;
    private bool _detecting;
    private bool _settingImages;
    private string? _imageError;

    public MainWindow(DesktopLanguage language)
    {
        _l = language;
        Width = 560;
        Height = 620;
        MinWidth = 420;
        language.Changed += Render;
        TrayMinimize.Install(this);
        Render();
    }

    /// <summary>Quitting: the window really closes.</summary>
    public bool Stopping { get; private set; }

    public void ShowFromTray() => TrayMinimize.ShowBack(this);

    /// <summary>Starts the server, then opens the browser.</summary>
    public async Task StartAsync(string[] args, bool openBrowser)
    {
        try
        {
            _server = await Task.Run(() => LocalServer.StartAsync(args));
            _server.Models.Changed += _ => Dispatcher.UIThread.Post(Render);
            _server.Images.Changed += () => Dispatcher.UIThread.Post(Render);
            if (_server.Updates is { } updates)
                updates.Changed += () => Dispatcher.UIThread.Post(Render);
            if (openBrowser)
                LocalServer.OpenBrowser(_server.Address);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Record("local", ex, "start");
            _error = ex.Message;
            ShowFromTray();
        }
        Render();
    }

    public void OpenBrowser()
    {
        if (_server is not null)
            LocalServer.OpenBrowser(_server.Address);
        else
            ShowFromTray();
    }

    public async Task StopAsync()
    {
        Stopping = true;
        if (_server is not null)
            await _server.DisposeAsync();
        Close();
    }

    private string T(string french, string english) => _l.T(french, english);

    private void Render()
    {
        ControlReuse.DetachFields(this);
        Title = "Soroto";
        var root = new StackPanel { Spacing = 12, Margin = new(16) };

        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var language in Languages.InMenuOrder)
        {
            var button = new Button { Content = language.Code().ToUpperInvariant(), IsEnabled = language != _l.Current };
            button.Click += (_, _) => _l.Set(language);
            languages.Children.Add(button);
        }
        DockPanel.SetDock(languages, Dock.Right);
        root.Children.Add(new DockPanel
        {
            Children = { languages, new TextBlock { Text = "Soroto", FontSize = 22, FontWeight = FontWeight.Bold } },
        });
        root.Children.Add(Muted(T(
            $"Jeu de rôle solo sur cet ordinateur (version {SorotoVersion.Current}). La partie se joue dans le navigateur ; cette fenêtre règle les modèles d’IA. Fermée, elle se range dans la zone de notification.",
            $"Solo roleplaying game on this computer (version {SorotoVersion.Current}). The game is played in the browser; this window sets up the AI models. Closed, it goes to the notification area.")));

        if (_error is not null)
            root.Children.Add(new TextBlock { Text = T($"Soroto n’a pas pu démarrer : {_error}", $"Soroto could not start: {_error}"), Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap });
        else if (_server is null)
            root.Children.Add(new TextBlock { Text = T("Démarrage…", "Starting…"), Foreground = Brushes.Goldenrod });
        else
        {
            var open = new Button { Content = T("Ouvrir Soroto dans le navigateur", "Open Soroto in the browser") };
            open.Click += (_, _) => OpenBrowser();
            root.Children.Add(new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = T("Soroto est prêt", "Soroto is ready"), Foreground = Brushes.SeaGreen, FontWeight = FontWeight.SemiBold },
                    new SelectableTextBlock { Text = _server.Address },
                    open,
                },
            });
        }

        root.Children.Add(Section(T("Modèles d’IA de cet ordinateur", "This computer's AI models")));
        root.Children.Add(Muted(T(
            "Le maître du jeu est un modèle d’IA : LM Studio ou Ollama sur cette machine, Claude Code, Codex, ou une API (Anthropic, OpenAI, OpenRouter…). Dans le navigateur (page LLM), choisissez lequel sert de MJ, pour les résumés et pour l’écriture.",
            "The game master is an AI model: LM Studio or Ollama on this machine, Claude Code, Codex, or an API (Anthropic, OpenAI, OpenRouter…). In the browser (LLM page), choose which one is the GM, the summarizer and the author.")));
        var modules = _server?.Models.Settings ?? [];
        var selected = _models.SelectedIndex;
        _models.ItemsSource = modules.Select(m => _server!.Models.Readiness(m.Id) switch
        {
            { Ready: true } => $"✔ {m.DisplayName}",
            { Ready: false, Problem: var problem } => $"✖ {m.DisplayName} — {problem}",
            null => $"… {m.DisplayName}",
        }).ToList();
        _models.SelectedIndex = selected < modules.Count ? selected : -1;
        root.Children.Add(_models);
        if (_server is not null && modules.Count == 0)
            root.Children.Add(Muted(T("Aucun modèle : « Détecter » cherche Claude Code, Codex, LM Studio et Ollama ; « Ajouter » pour une clé d’API.",
                "No model: \"Detect\" looks for Claude Code, Codex, LM Studio and Ollama; \"Add\" for an API key.")));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsEnabled = _server is not null };
        var add = new Button { Content = T("Ajouter", "Add") };
        add.Click += async (_, _) => await EditAsync(null);
        var detect = new Button { Content = _detecting ? T("Recherche…", "Searching…") : T("Détecter", "Detect"), IsEnabled = !_detecting };
        detect.Click += async (_, _) => await DetectAsync();
        var edit = new Button { Content = T("Modifier", "Edit") };
        edit.Click += async (_, _) =>
        {
            if (_models.SelectedIndex >= 0 && _models.SelectedIndex < modules.Count)
                await EditAsync(modules[_models.SelectedIndex]);
        };
        var remove = new Button { Content = T("Supprimer", "Remove") };
        remove.Click += async (_, _) =>
        {
            if (_server is not null && _models.SelectedIndex >= 0 && _models.SelectedIndex < modules.Count)
                await _server.Models.SaveAsync([.. modules.Where((_, i) => i != _models.SelectedIndex)]);
        };
        var test = new Button { Content = T("Tester à nouveau", "Test again") };
        test.Click += async (_, _) =>
        {
            if (_server is not null)
                await _server.Models.CheckAsync();
        };
        buttons.Children.AddRange([add, detect, edit, remove, test]);
        root.Children.Add(buttons);

        if (_server is not null)
            AddImageServer(root, _server.Images);

        if (AutoStart.IsSupported)
        {
            root.Children.Add(Section(T("Démarrage", "Start-up")));
            var autoStart = new CheckBox
            {
                Content = T("Lancer Soroto à l’ouverture de la session (dans la zone de notification, sans ouvrir le navigateur)",
                    "Start Soroto when the session opens (in the notification area, without opening the browser)"),
                IsChecked = SessionStart.IsEnabled,
                IsEnabled = AutoStart.CanEnable || SessionStart.IsEnabled,
            };
            if (!AutoStart.CanEnable)
                autoStart.Content += T(" (pas dans une version de développement)", " (not in a development build)");
            autoStart.IsCheckedChanged += (_, _) => SessionStart.Set(autoStart.IsChecked == true);
            root.Children.Add(autoStart);
        }
        if (_server?.Updates is { } check)
        {
            root.Children.Add(Section(T("Mises à jour", "Updates")));
            root.Children.Add(UpdateNotice.Build(check, _l));
        }
        root.Children.Add(Muted(T($"Données (parties, personnages, réglages) : {LocalServer.DataFolder}", $"Data (games, characters, settings): {LocalServer.DataFolder}")));

        Content = new ScrollViewer { Content = root };
    }

    private async Task EditAsync(ModelSettings? module)
    {
        if (_server is null)
            return;
        var dialog = new ModuleWindow(_l, _server.Models.Secrets, module ?? new ModelSettings()) { Icon = Icon };
        if (await dialog.ShowDialog<ModelSettings?>(this) is not { } saved)
            return;
        var modules = _server.Models.Settings.ToList();
        var index = modules.FindIndex(m => m.Id == saved.Id);
        if (index >= 0)
            modules[index] = saved;
        else
            modules.Add(saved);
        await _server.Models.SaveAsync(modules);
    }

    /// <summary>The image server (portraits): the folder of stable-diffusion.cpp, which Soroto starts and stops with itself.</summary>
    private void AddImageServer(StackPanel root, LocalImages images)
    {
        root.Children.Add(Section(T("Images (portraits, illustrations)", "Pictures (portraits, illustrations)")));
        root.Children.Add(Muted(T(
            "Facultatif. Indiquez le dossier de stable-diffusion.cpp : Soroto lance son serveur (sd-server) et l’arrête en quittant. Le modèle se charge au premier dessin, puis libère la carte graphique. Installation et choix du modèle : dans le navigateur, page LLM.",
            "Optional. Give the folder of stable-diffusion.cpp: Soroto starts its server (sd-server) and stops it when quitting. The model is loaded at the first drawing, then leaves the graphics card. Installing it and choosing the model: in the browser, LLM page.")));
        var model = images.Images.View(_l.Current);
        if (images.ServerFolder is { } folder)
            root.Children.Add(new SelectableTextBlock { Text = folder, TextWrapping = TextWrapping.Wrap });
        if (_settingImages)
            root.Children.Add(new TextBlock { Text = T("Démarrage du serveur d’images…", "Starting the image server…"), Foreground = Brushes.Goldenrod });
        else if (_imageError is not null || model is { Problem: not null })
            root.Children.Add(new TextBlock { Text = $"✖ {_imageError ?? model!.Problem}", Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap });
        else if (model is not null)
            root.Children.Add(new TextBlock
            {
                Text = $"✔ {model.ModelName ?? T("modèle du serveur", "the server's model")}"
                    + (images.ServerRunning ? T(" (serveur lancé par Soroto)", " (server started by Soroto)") : ""),
                Foreground = Brushes.SeaGreen, TextWrapping = TextWrapping.Wrap,
            });
        var choose = new Button { Content = T("Choisir le dossier…", "Choose the folder…") };
        choose.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("Dossier de stable-diffusion.cpp", "Folder of stable-diffusion.cpp") });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
                await SetImageFolderAsync(images, path);
        };
        var stop = new Button { Content = T("Ne plus le lancer", "Stop starting it"), IsEnabled = images.ServerFolder is not null };
        stop.Click += async (_, _) => await SetImageFolderAsync(images, null);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsEnabled = !_settingImages, Children = { choose, stop } });
    }

    private async Task SetImageFolderAsync(LocalImages images, string? folder)
    {
        (_settingImages, _imageError) = (true, null);
        Render();
        try
        {
            await Task.Run(() => images.SetServerFolderAsync(folder));
        }
        catch (LocalizedException ex)
        {
            _imageError = ex.Text[_l.Current];
        }
        finally
        {
            _settingImages = false;
            Render();
        }
    }

    private async Task DetectAsync()
    {
        if (_server is null)
            return;
        _detecting = true;
        Render();
        try
        {
            var found = await ModelDetection.DetectAsync(() => new HttpClient());
            var known = _server.Models.Settings;
            var added = found.Where(f => !known.Any(k => k.Preset == f.Preset && string.Equals(k.Model, f.Model, StringComparison.OrdinalIgnoreCase))).ToList();
            if (added.Count > 0)
                await _server.Models.SaveAsync([.. known, .. added]);
        }
        finally
        {
            _detecting = false;
            Render();
        }
    }

    private static TextBlock Section(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 0) };

    private static TextBlock Muted(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
}
