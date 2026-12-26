using Rpg.AI.Configuration;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rpg.Desktop;
using Rpg.Localization;

namespace Rpg.Bridge;

/// <summary>
/// The bridge's window: the web page (local API on or off, its key and port), connection to a server (address, e-mail, password, "Remember me", state, last call), the modules
/// (models of this machine offered to the server: add, detect, edit, remove) and the language. Minimized, it hides in the
/// notification area.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly BridgeClient _client;
    private readonly DesktopLanguage _l;
    private readonly SecretProtector _secrets = BridgeSettings.Secrets();
    private readonly TextBox _server = new() { Watermark = "http://soroto.example.com:7019" };
    private readonly TextBox _email = new();
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly CheckBox _remember = new();
    private readonly ListBox _modules = new() { MinHeight = 120 };
    private bool _busy;
    private readonly UpdateCheck? _updates;
    private readonly PageServer? _page;
    private readonly TextBox _pagePort = new() { Width = 90 };
    private bool _showKey;

    /// <param name="updates">The daily look for a newer release (none in tests).</param>
    /// <param name="page">The local API of Soroto in the browser (none in tests).</param>
    public MainWindow(BridgeClient client, DesktopLanguage language, UpdateCheck? updates = null, PageServer? page = null)
    {
        (_client, _l, _updates, _page) = (client, language, updates, page);
        if (page is not null)
            page.Changed += () => Dispatcher.UIThread.Post(Render);
        _pagePort.Text = client.Settings.PagePort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (updates is not null)
            updates.Changed += () => Dispatcher.UIThread.Post(Render);
        Width = 560;
        Height = 680;
        MinWidth = 420;
        _server.Text = client.Settings.ServerUrl;
        _email.Text = client.Settings.Email;
        _remember.IsChecked = client.Settings.Remember;
        client.Changed += () => Dispatcher.UIThread.Post(Render);
        language.Changed += Render;
        TrayMinimize.Install(this); // minimized: only the icon in the notification area stays
        Render();
    }

    public void ShowFromTray() => TrayMinimize.ShowBack(this);

    /// <summary>At start: serves the web page, tests the modules, reconnects to the server with the saved token (or the remembered credentials).</summary>
    public async Task StartAsync()
    {
        if (_page is not null && _client.Settings.PageEnabled)
            _page.Start(_client.Settings.PagePort, _client.PageKey());
        _ = _client.CheckModulesAsync();
        if (_client.HasToken || _client.Settings.Remember)
            await _client.ConnectAsync();
    }

    private string T(string french, string english) => _l.T(french, english);

    private void Render()
    {
        // The form fields and the modules list (kept in fields) leave the previous content first.
        ControlReuse.DetachFields(this);
        Title = T("Pont Soroto", "Soroto bridge");
        var root = new StackPanel { Spacing = 12, Margin = new(16) };

        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var language in Languages.InMenuOrder)
        {
            var button = new Button { Content = language.Code().ToUpperInvariant(), IsEnabled = language != _l.Current };
            button.Click += (_, _) =>
            {
                _l.Set(language);
                _client.Language = language;
                _client.Settings.Language = language.Code();
                _client.Save();
            };
            languages.Children.Add(button);
        }
        root.Children.Add(new DockPanel
        {
            Children =
            {
                languages.With(d => DockPanel.SetDock(d, Dock.Right)),
                new TextBlock { Text = T("Pont Soroto", "Soroto bridge"), FontSize = 22, FontWeight = FontWeight.Bold },
            },
        });
        root.Children.Add(Muted(T(
            "Le pont prête les modèles d’IA de cet ordinateur (Claude Code, Codex, API Anthropic, LM Studio, Ollama…) à Soroto : la page web dans votre navigateur, ou votre compte sur un serveur Soroto. Vos clés d’API et vos adresses locales restent ici.",
            "The bridge lends this computer's AI models (Claude Code, Codex, Anthropic API, LM Studio, Ollama…) to Soroto: the web page in your browser, or your account on a Soroto server. Your API keys and local addresses stay here.")));

        if (_page is not null)
            AddPageSection(root);

        root.Children.Add(Section(T("Serveur Soroto (facultatif)", "Soroto server (optional)")));
        if (_client.State == BridgeState.SignedOut)
        {
            _remember.Content = T("Se souvenir de moi (identifiants chiffrés sur cet ordinateur)", "Remember me (credentials encrypted on this computer)");
            root.Children.Add(Field(T("Adresse du serveur (avec le port)", "Server address (with the port)"), _server));
            root.Children.Add(Field(T("Adresse e-mail", "E-mail address"), _email));
            root.Children.Add(Field(T("Mot de passe", "Password"), _password));
            root.Children.Add(_remember);
            var signIn = new Button { Content = _busy ? T("Connexion…", "Signing in…") : T("Se connecter", "Sign in"), IsEnabled = !_busy };
            signIn.Click += async (_, _) => await RunAsync(() => _client.SignInAsync(_server.Text ?? "", _email.Text ?? "", _password.Text ?? "", _remember.IsChecked == true));
            root.Children.Add(signIn);
        }
        else
        {
            var (text, color) = _client.State switch
            {
                BridgeState.Connecting => (T("Connexion…", "Connecting…"), Brushes.Goldenrod),
                BridgeState.Connected => (T("Connecté", "Connected"), Brushes.SeaGreen),
                BridgeState.Calling => (T("Connecté — appel au modèle en cours…", "Connected — model call in progress…"), Brushes.SeaGreen),
                _ => (T("Déconnecté", "Disconnected"), Brushes.IndianRed),
            };
            root.Children.Add(new TextBlock { Text = text, Foreground = color, FontWeight = FontWeight.SemiBold });
            root.Children.Add(new TextBlock { Text = $"{_client.Settings.Email} — {_client.Settings.ServerUrl}", TextWrapping = TextWrapping.Wrap });
            if (_client.LastCallDuration is { } duration)
                root.Children.Add(Muted(T($"Dernier appel : {duration.TotalSeconds:0.0} s", $"Last call: {duration.TotalSeconds:0.0} s")));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (_client.State == BridgeState.Disconnected)
            {
                var reconnect = new Button { Content = T("Se reconnecter", "Reconnect"), IsEnabled = !_busy };
                reconnect.Click += async (_, _) => await RunAsync(_client.ConnectAsync);
                buttons.Children.Add(reconnect);
            }
            var signOut = new Button { Content = T("Se déconnecter", "Sign out") };
            ToolTip.SetTip(signOut, T("Efface le jeton et les identifiants mémorisés.", "Clears the token and the remembered credentials."));
            signOut.Click += async (_, _) =>
            {
                _password.Text = "";
                await _client.SignOutAsync();
            };
            buttons.Children.Add(signOut);
            root.Children.Add(buttons);
        }
        if (_client.Error is { } error)
            root.Children.Add(new TextBlock { Text = error[_l.Current], Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap });

        if (_updates is not null)
            root.Children.Add(UpdateNotice.Build(_updates, _l));
        root.Children.Add(Section(T("Modèles de cet ordinateur", "This computer's models")));
        root.Children.Add(Muted(T("Dans la page web (page LLM), choisissez lequel sert de MJ, pour les résumés et pour l’écriture.",
            "In the web page (LLM page), choose which one is the GM, the summarizer and the author.")));
        var selected = _modules.SelectedIndex;
        _modules.ItemsSource = _client.Settings.Modules.Select(m => _client.Readiness(m.Id) switch
        {
            { Ready: true } => $"✔ {m.DisplayName}",
            { Ready: false, Problem: var problem } => $"✖ {m.DisplayName} — {problem}",
            null => $"… {m.DisplayName}",
        }).ToList();
        _modules.SelectedIndex = selected;
        root.Children.Add(_modules);
        var moduleButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = T("Ajouter", "Add") };
        add.Click += async (_, _) => await EditAsync(null);
        var detect = new Button { Content = T("Détecter", "Detect") };
        ToolTip.SetTip(detect, T("Cherche Claude Code, LM Studio et Ollama sur cet ordinateur.", "Looks for Claude Code, LM Studio and Ollama on this computer."));
        detect.Click += async (_, _) => await DetectAsync(detect);
        var edit = new Button { Content = T("Modifier", "Edit") };
        edit.Click += async (_, _) =>
        {
            if (_modules.SelectedIndex >= 0)
                await EditAsync(_client.Settings.Modules[_modules.SelectedIndex]);
        };
        var remove = new Button { Content = T("Supprimer", "Remove") };
        remove.Click += async (_, _) =>
        {
            if (_modules.SelectedIndex >= 0)
                await _client.SaveModulesAsync([.. _client.Settings.Modules.Where((_, i) => i != _modules.SelectedIndex)]);
            Render();
        };
        moduleButtons.Children.AddRange([add, detect, edit, remove]);
        root.Children.Add(moduleButtons);

        Content = new ScrollViewer { Content = root };
    }

    /// <summary>Soroto in the browser: on or off, the address and key to paste in the page's LLM tab, the port.</summary>
    private void AddPageSection(StackPanel root)
    {
        var page = _page!;
        root.Children.Add(Section(T("Page web Soroto", "Soroto web page")));
        root.Children.Add(Muted(T(
            "Dans la page web de Soroto, ouvrez « LLM », section du pont, et collez-y cette clé : la page utilisera les modèles ci-dessous. Seul cet ordinateur peut joindre le pont, et rien ne se fait sans la clé.",
            "In the Soroto web page, open \"LLM\", the bridge's section, and paste this key there: the page will use the models below. Only this computer can reach the bridge, and nothing is done without the key.")));
        var enabled = new CheckBox { Content = T("Servir la page web", "Serve the web page"), IsChecked = _client.Settings.PageEnabled };
        enabled.IsCheckedChanged += (_, _) =>
        {
            _client.Settings.PageEnabled = enabled.IsChecked == true;
            _client.Save();
            if (_client.Settings.PageEnabled)
                page.Start(_client.Settings.PagePort, _client.PageKey());
            else
                page.Stop();
        };
        root.Children.Add(enabled);
        if (!_client.Settings.PageEnabled)
            return;
        if (page.Url is { } url)
        {
            root.Children.Add(new TextBlock { Text = T($"À l’écoute : {url}", $"Listening: {url}"), Foreground = Brushes.SeaGreen, FontWeight = FontWeight.SemiBold });
            if (page.Calls > 0)
                root.Children.Add(Muted(T($"{page.Calls} appel(s) de la page", $"{page.Calls} call(s) from the page")
                    + (_client.LastCallDuration is { } last ? T($" — dernier : {last.TotalSeconds:0.0} s", $" — last: {last.TotalSeconds:0.0} s") : "")));
        }
        if (page.Error is { } error)
            root.Children.Add(new TextBlock { Text = error[_l.Current], Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap });

        var key = _client.PageKey();
        var keyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        keyRow.Children.Add(new SelectableTextBlock
        {
            Text = _showKey ? key : new string('•', 16),
            FontFamily = new FontFamily("Consolas, Menlo, monospace"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var copy = new Button { Content = T("Copier la clé", "Copy the key") };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard)
                await clipboard.SetTextAsync(key);
        };
        var show = new Button { Content = _showKey ? T("Cacher", "Hide") : T("Afficher", "Show") };
        show.Click += (_, _) =>
        {
            _showKey = !_showKey;
            Render();
        };
        var renew = new Button { Content = T("Nouvelle clé", "New key") };
        ToolTip.SetTip(renew, T("L’ancienne clé ne marche plus : collez la nouvelle dans la page.", "The old key stops working: paste the new one in the page."));
        renew.Click += (_, _) => page.Start(_client.Settings.PagePort, _client.PageKey(renew: true));
        keyRow.Children.AddRange([copy, show, renew]);
        root.Children.Add(Field(T("Clé de la page", "The page's key"), keyRow));

        var portRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var apply = new Button { Content = T("Appliquer", "Apply") };
        apply.Click += (_, _) =>
        {
            if (!int.TryParse(_pagePort.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
                return;
            _client.Settings.PagePort = port;
            _client.Save();
            page.Start(port, _client.PageKey());
        };
        portRow.Children.AddRange([_pagePort, apply]);
        root.Children.Add(Field(T("Port (l’adresse dans la page : http://localhost:<port>)", "Port (the address in the page: http://localhost:<port>)"), portRow));
    }

    private async Task RunAsync(Func<Task<LocalizedText?>> action)
    {
        _busy = true;
        Render();
        try
        {
            await action();
        }
        finally
        {
            _busy = false;
            Render();
        }
    }

    private async Task EditAsync(ModelSettings? module)
    {
        var dialog = new ModuleWindow(_l, _secrets, module ?? new ModelSettings()) { Icon = Icon };
        if (await dialog.ShowDialog<ModelSettings?>(this) is not { } saved)
            return;
        var modules = _client.Settings.Modules.ToList();
        var index = modules.FindIndex(m => m.Id == saved.Id);
        if (index >= 0)
            modules[index] = saved;
        else
            modules.Add(saved);
        await _client.SaveModulesAsync(modules);
        Render();
    }

    private async Task DetectAsync(Button button)
    {
        button.IsEnabled = false;
        button.Content = T("Recherche…", "Searching…");
        try
        {
            var found = await ModelDetection.DetectAsync(() => new HttpClient());
            var known = _client.Settings.Modules;
            var added = found.Where(f => !known.Any(k => k.Preset == f.Preset && string.Equals(k.Model, f.Model, StringComparison.OrdinalIgnoreCase))).ToList();
            if (added.Count > 0)
                await _client.SaveModulesAsync([.. known, .. added]);
        }
        finally
        {
            Render();
        }
    }

    private static TextBlock Section(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 0) };

    private static TextBlock Muted(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

    private static StackPanel Field(string label, Control input) => new()
    {
        Spacing = 2,
        Children = { new TextBlock { Text = label, FontSize = 12, Opacity = 0.8 }, input },
    };
}

internal static class ControlExtensions
{
    public static T With<T>(this T control, Action<T> configure)
    {
        configure(control);
        return control;
    }
}
