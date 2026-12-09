using Rpg.AI.Configuration;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Desktop;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.ServerManager;

/// <summary>
/// Soroto Server's window, in tabs: the server (state, start / stop / restart / publish, log), the settings (bridge downloads,
/// port, folders, HTTPS, quotas, start-up, firewall), the database (creation, check, dated backups, migrations), the accounts
/// (invitations, disabling, bridge tokens, deletion, older saves), Server Test Model (the shared model form, on or off for every
/// player) and the activity.
/// </summary>
public sealed class MainWindow : Window
{
    /// <summary>Soroto Server started with the session (minimized; it then starts the game server).</summary>
    private static readonly AutoStart ManagerAutoStart = new("Soroto Server", "soroto-server");

    private readonly ManagerSettings _settings;
    private readonly JsonFile<ManagerSettings> _file;
    private readonly DesktopLanguage _l;
    private readonly ServerProcess _server;
    private readonly SecretProtector _secrets = new(JsonFile<ManagerSettings>.ApplicationFolder("server"), SystemKeychain.ForThisSystem());
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private ManagerStatusDto? _status;
    private DatabaseReport? _report;
    private int _tab;

    // Server tab
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _saves = new(), _database = new(), _publicAddress = new() { Watermark = "http://soroto.example.com:7019" };
    private readonly NumericUpDown _httpsPort = new() { Minimum = 0, Maximum = 65535, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _certificate = new() { Watermark = @"C:\Certificats\soroto.pfx" }, _certificatePassword = new() { PasswordChar = '•' }, _proxies = new() { Watermark = "127.0.0.1" };
    private readonly NumericUpDown _quotaGames = Quota(), _quotaCharacters = Quota(), _quotaContents = Quota();

    private readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, Height = 520 };
    private readonly TextBlock _serverState = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };

    // Accounts tab
    private readonly ListBox _accounts = new() { MinHeight = 200 };
    private readonly TextBox _inviteEmail = new() { Watermark = "joueur@example.com" };
    private readonly TextBox _inviteLink = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _accountMessage = new() { TextWrapping = TextWrapping.Wrap };
    private IReadOnlyList<AccountRow> _rows = [];

    // Server Test Model tab
    private readonly CheckBox _testEnabled = new();
    private ModelConfigView? _testForm;

    public MainWindow(ManagerSettings settings, JsonFile<ManagerSettings> file, DesktopLanguage language)
    {
        (_settings, _file, _l) = (settings, file, language);
        _server = new ServerProcess(settings, _secrets);
        Width = 900;
        Height = 780;
        _port.Value = settings.Port;
        _saves.Text = settings.SavesPath;
        _database.Text = settings.DatabasePath;
        _publicAddress.Text = settings.PublicAddress;
        _httpsPort.Value = settings.HttpsPort;
        _certificate.Text = settings.CertificatePath;
        _proxies.Text = settings.KnownProxies;
        _log.Text = "";
        _server.Logged += line => Dispatcher.UIThread.Post(() => AppendLog(line));
        _server.Changed += () => Dispatcher.UIThread.Post(RefreshServer);
        _l.Changed += Build;
        _timer.Tick += async (_, _) => await PollAsync();
        _timer.Start();
        bool closing = false;
        Closing += async (_, e) =>
        {
            if (closing)
                return; // the application's shutdown closes the window a second time
            closing = true;
            // Why Soroto Server closes, in the server log (window closed, "Quit", Windows session ending…).
            _server.Note($"[Soroto Server] Closing ({e.CloseReason}{(e.IsProgrammatic ? ", programmatic" : "")}): the server stops.");
            SaveFields();
            await _server.StopAsync();
        };
        TrayMinimize.Install(this); // minimized: only the icon in the notification area stays
        // Before building the tabs: they show what the database holds (quotas, accounts…).
        CheckDatabase();
        Build();
    }

    private string T(string french, string english) => _l.T(french, english);

    private SorotoDatabase Database => new(_settings.DatabasePath);

    private bool DatabaseReady => _report?.IsHealthy == true;

    private void Save() => _file.Save(_settings);

    /// <summary>On opening: checks the database, publishes the server when the sources changed, then starts it.</summary>
    public async Task StartupAsync()
    {
        CheckDatabase();
        if (!DatabaseReady)
        {
            _tab = 2; // Database
            Build();
            return;
        }
        if (await _server.NeedsPublishingAsync())
        {
            // An update arrived: a full dated backup first (database and saves), unless nothing was ever published.
            if (_settings.LastPublishedCommit.Length > 0)
                Backup("update");
            if (!await PublishAsync())
                return;
        }
        _server.Start();
        // The bridge after the server (both builds share the libraries): players then download a bridge matching it.
        if (_settings.PublishBridgeOnUpdate && await _server.BridgeNeedsPublishingAsync())
            await PublishBridgeAsync();
    }

    private void Build()
    {
        // The controls kept in fields (log, lists, form fields) leave the previous tabs first.
        ControlReuse.DetachFields(this);
        Title = "Soroto Server";
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = T("Serveur", "Server"), Content = Scroll(ServerTab()) });
        tabs.Items.Add(new TabItem { Header = T("Réglages", "Settings"), Content = Scroll(SettingsTab()) });
        tabs.Items.Add(new TabItem { Header = T("Base de données", "Database"), Content = Scroll(DatabaseTab()) });
        tabs.Items.Add(new TabItem { Header = T("Comptes", "Accounts"), Content = Scroll(AccountsTab()) });
        tabs.Items.Add(new TabItem { Header = "Server Test Model", Content = Scroll(TestModelTab()) });
        tabs.Items.Add(new TabItem { Header = T("Activité", "Activity"), Content = Scroll(ActivityTab()) });
        tabs.SelectedIndex = _tab;
        tabs.SelectionChanged += (_, _) => _tab = tabs.SelectedIndex;

        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(8) };
        foreach (var language in Languages.InMenuOrder)
        {
            var button = new Button { Content = language.Code().ToUpperInvariant(), IsEnabled = language != _l.Current };
            button.Click += (_, _) =>
            {
                _settings.Language = language.Code();
                Save();
                _l.Set(language);
            };
            languages.Children.Add(button);
        }
        var dock = new DockPanel();
        DockPanel.SetDock(languages, Dock.Top);
        dock.Children.Add(languages);
        dock.Children.Add(tabs);
        Content = dock;
        RefreshServer();
        RefreshActivity();
        RefreshAccounts();
    }

    private static ScrollViewer Scroll(Control content) => new() { Content = new Border { Padding = new(16), Child = content } };

    private static TextBlock Section(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 0) };

    private static TextBlock Muted(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

    private static StackPanel Field(string label, Control input) => new()
    {
        Spacing = 2,
        Children = { new TextBlock { Text = label, FontSize = 12, Opacity = 0.8 }, input },
    };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    private Button Button(string text, Func<Task> action)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try
            {
                await action();
            }
            finally
            {
                button.IsEnabled = true;
            }
        };
        return button;
    }

    // ---- Server ----

    private static NumericUpDown Quota() => new() { Minimum = 1, Maximum = 100000, FormatString = "0", Width = 140 };

    /// <summary>The server's state, start / stop / restart / publish, and its log.</summary>
    private Control ServerTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(_serverState);
        panel.Children.Add(Row(
            Button(T("Démarrer", "Start"), () =>
            {
                if (DatabaseReady)
                    _server.Start();
                else
                    AppendLog(T("[Soroto Server] La base de données n’est pas prête (onglet Base de données).", "[Soroto Server] The database is not ready (Database tab)."));
                return Task.CompletedTask;
            }),
            Button(T("Arrêter", "Stop"), _server.StopAsync),
            Button(T("Redémarrer", "Restart"), async () =>
            {
                await _server.StopAsync();
                if (DatabaseReady)
                    _server.Start();
            }),
            Button(T("Publier", "Publish"), async () =>
            {
                bool wasRunning = _server.IsRunning;
                await _server.StopAsync();
                if (await PublishAsync() && wasRunning)
                    _server.Start();
            })));
        panel.Children.Add(Muted(T(
            "« Publier » compile le serveur (Release) depuis les sources du dépôt ; c’est fait tout seul à l’ouverture quand un nouveau commit est arrivé.",
            "\"Publish\" builds the server (Release) from the repository's sources; it is done on its own at opening when a new commit arrived.")));

        panel.Children.Add(Section(T("Journal du serveur", "Server log")));
        _log.Text = string.Join(Environment.NewLine, _server.Log);
        panel.Children.Add(_log);
        return panel;
    }

    // Messages of the Settings tab, each under its button (the log is in the Server tab).
    private readonly TextBlock _settingsMessage = Message(), _bridgeMessage = Message(), _firewallMessage = Message();

    private static TextBlock Message() => new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };

    /// <summary>A line in the Server tab's log, also shown under its button in the Settings tab.</summary>
    private void SettingsMessage(TextBlock target, string line)
    {
        target.Text = line.Replace("[Soroto Server] ", "", StringComparison.Ordinal);
        AppendLog(line);
    }

    /// <summary>Everything that is set rather than run: bridge downloads, port, folders, HTTPS, quotas, start-up, firewall.</summary>
    private Control SettingsTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        if (DatabaseReady)
        {
            var quotas = new ServerSettingsService(Database).Quotas();
            (_quotaGames.Value, _quotaCharacters.Value, _quotaContents.Value) = (quotas.Games, quotas.Characters, quotas.Contents);
        }
        _settingsMessage.Text = _bridgeMessage.Text = _firewallMessage.Text = "";
        panel.Children.Add(BridgeSection());

        panel.Children.Add(Section(T("Serveur", "Server")));
        panel.Children.Add(Field(T("Port d’écoute (toutes les interfaces réseau)", "Port (every network interface)"), _port));
        panel.Children.Add(Field(T("Adresse publique (pour les liens d’invitation)", "Public address (for invitation links)"), _publicAddress));
        panel.Children.Add(Field(T("Dossier des sauvegardes (parties, personnages, contenus)", "Saves folder (games, characters, content)"), _saves));
        panel.Children.Add(Field(T("Base de données (fichier SQLite)", "Database (SQLite file)"), _database));
        panel.Children.Add(Section("HTTPS"));
        panel.Children.Add(Muted(T("Facultatif : un certificat .pfx (par exemple obtenu avec win-acme / Let’s Encrypt) sert le site en HTTPS ; le HTTP redirige alors vers le HTTPS. Derrière un proxy inverse (IIS, Caddy) qui gère lui-même le HTTPS, laissez le port à 0 et indiquez l’adresse du proxy.",
            "Optional: a .pfx certificate (for example from win-acme / Let's Encrypt) serves the site over HTTPS; HTTP then redirects to HTTPS. Behind a reverse proxy (IIS, Caddy) handling HTTPS itself, leave the port at 0 and give the proxy's address.")));
        panel.Children.Add(Field(T("Port HTTPS (0 = pas de HTTPS)", "HTTPS port (0 = no HTTPS)"), _httpsPort));
        panel.Children.Add(Field(T("Certificat (.pfx)", "Certificate (.pfx)"), _certificate));
        panel.Children.Add(Field(_settings.ProtectedCertificatePassword.Length > 0 ? T("Mot de passe du certificat (enregistré ; vide = le garder)", "Certificate password (saved; empty = keep it)") : T("Mot de passe du certificat", "Certificate password"), _certificatePassword));
        panel.Children.Add(Field(T("Adresses du proxy inverse (séparées par des virgules ; vide = aucun)", "Reverse proxy addresses (comma-separated; empty = none)"), _proxies));
        panel.Children.Add(Section(T("Limites par compte (et par système de règles)", "Limits per account (and rule system)")));
        panel.Children.Add(Row(Field(T("Parties", "Games"), _quotaGames), Field(T("Personnages", "Characters"), _quotaCharacters), Field(T("Mondes, campagnes, aventures", "Worlds, campaigns, adventures"), _quotaContents)));
        panel.Children.Add(Row(Button(T("Enregistrer les réglages", "Save the settings"), () =>
        {
            SaveFields();
            CheckDatabase();
            SettingsMessage(_settingsMessage, T($"[Soroto Server] Réglages enregistrés dans {_file.Path} : redémarrez le serveur pour les appliquer.", $"[Soroto Server] Settings saved to {_file.Path}: restart the server to apply them."));
            return Task.CompletedTask;
        })));
        panel.Children.Add(_settingsMessage);

        if (AutoStart.IsSupported)
        {
            panel.Children.Add(Section(T("Démarrage", "Start-up")));
            var autoStart = new CheckBox
            {
                Content = T("Lancer Soroto Server à l’ouverture de la session (dans la zone de notification ; il démarre le serveur)",
                    "Start Soroto Server when the session opens (in the notification area; it starts the server)"),
                IsChecked = ManagerAutoStart.IsEnabled,
                IsEnabled = AutoStart.CanEnable || ManagerAutoStart.IsEnabled,
            };
            if (!AutoStart.CanEnable)
                autoStart.Content += T(" (pas dans une version de développement)", " (not in a development build)");
            autoStart.IsCheckedChanged += (_, _) => ManagerAutoStart.Set(autoStart.IsChecked == true);
            panel.Children.Add(autoStart);
        }
        panel.Children.Add(Section(T("Pare-feu", "Firewall")));
        panel.Children.Add(Muted(T("Les joueurs doivent pouvoir joindre le port depuis le réseau. Commande à lancer en administrateur :",
            "Players must be able to reach the port from the network. Command to run as administrator:")));
        panel.Children.Add(new TextBox { Text = ServerProcess.FirewallCommand(_settings.Port), IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
        if (OperatingSystem.IsWindows())
            panel.Children.Add(Row(Button(T("Créer la règle (droits d’administrateur)", "Create the rule (administrator rights)"), () =>
            {
                SettingsMessage(_firewallMessage, ServerProcess.CreateFirewallRule(_settings.Port)
                    ? T("[Soroto Server] Règle de pare-feu créée.", "[Soroto Server] Firewall rule created.")
                    : T("[Soroto Server] Règle de pare-feu non créée (refusée ou échec).", "[Soroto Server] Firewall rule not created (refused or failed)."));
                return Task.CompletedTask;
            })));
        panel.Children.Add(_firewallMessage);
        return panel;
    }

    /// <summary>The Server tab's fields into the settings file (also when the window closes: nothing typed is lost).</summary>
    private void SaveFields()
    {
        _settings.Port = (int)(_port.Value ?? _settings.Port);
        _settings.PublicAddress = (_publicAddress.Text ?? "").Trim();
        _settings.SavesPath = (_saves.Text ?? "").Trim();
        _settings.DatabasePath = (_database.Text ?? "").Trim();
        _settings.HttpsPort = (int)(_httpsPort.Value ?? 0);
        _settings.CertificatePath = (_certificate.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(_certificatePassword.Text))
            _settings.ProtectedCertificatePassword = _secrets.Protect(_certificatePassword.Text);
        _certificatePassword.Text = "";
        _settings.KnownProxies = (_proxies.Text ?? "").Trim();
        if (DatabaseReady)
            new ServerSettingsService(Database).SetQuotas(new AccountQuotas((int)(_quotaGames.Value ?? 100), (int)(_quotaCharacters.Value ?? 50), (int)(_quotaContents.Value ?? 200)));
        Save();
    }

    private readonly TextBlock _bridgeBuilds = new() { TextWrapping = TextWrapping.Wrap };

    /// <summary>The bridge's builds the site offers for download, and their publication.</summary>
    private Control BridgeSection()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Section(T("Pont Soroto (téléchargement)", "Soroto bridge (download)")));
        panel.Children.Add(Muted(T(
            "La page Outils du site propose aux joueurs le pont compilé pour Windows, Linux et macOS. « Publier le pont » le recompile depuis les sources du dépôt ; le serveur le trouve aussitôt, sans redémarrage.",
            "The site's Tools page offers players the bridge built for Windows, Linux and macOS. \"Publish the bridge\" builds it again from the repository's sources; the server finds it at once, no restart.")));
        panel.Children.Add(_bridgeBuilds);
        var onUpdate = new CheckBox
        {
            Content = T("Republier aussi le pont quand une mise à jour arrive (à l’ouverture)", "Publish the bridge again when an update arrives (at opening)"),
            IsChecked = _settings.PublishBridgeOnUpdate,
        };
        onUpdate.IsCheckedChanged += (_, _) =>
        {
            _settings.PublishBridgeOnUpdate = onUpdate.IsChecked == true;
            Save();
        };
        panel.Children.Add(Row(Button(T("Publier le pont", "Publish the bridge"), PublishBridgeAsync), onUpdate));
        panel.Children.Add(_bridgeMessage);
        RefreshBridgeBuilds();
        return panel;
    }

    private void RefreshBridgeBuilds()
    {
        var builds = ServerProcess.BridgeBuilds(_settings);
        var lines = new List<string>();
        lines.Add(builds.Count == 0
            ? T("Aucun pont publié : la page Outils n’en propose pas.", "No bridge published: the Tools page offers none.")
            : string.Join(Environment.NewLine, builds.Select(b => $"{b.Platform} — {b.File.Length / (1024.0 * 1024.0):0.#} Mo, {b.File.LastWriteTime:g}")));
        if (_settings.LastBridgeCommit.Length > 0 && _settings.LastPublishedCommit.Length > 0 && _settings.LastBridgeCommit != _settings.LastPublishedCommit)
            lines.Add(T("Publié depuis une autre version des sources que le serveur.", "Published from another version of the sources than the server."));
        _bridgeBuilds.Text = string.Join(Environment.NewLine, lines);
    }

    private async Task PublishBridgeAsync()
    {
        _bridgeMessage.Text = T("Publication du pont en cours (détails dans le journal de l’onglet Serveur)…", "Publishing the bridge (details in the Server tab's log)…");
        // The commit is recorded only when every platform succeeded; the builds that did are served anyway.
        bool ok = await _server.PublishBridgeAsync();
        Save();
        _bridgeMessage.Text = ok
            ? T("Pont publié pour toutes les plateformes.", "Bridge published for every platform.")
            : T("Le pont n’a pas été publié pour toutes les plateformes : voir le journal de l’onglet Serveur.", "The bridge was not published for every platform: see the Server tab's log.");
        RefreshBridgeBuilds();
    }

    private async Task<bool> PublishAsync()
    {
        var published = await _server.PublishAsync();
        if (published)
            Save();
        return published;
    }

    /// <summary>Adds a line to the log shown in the Server tab (from any thread).</summary>
    /// <summary>Adds a line to the log, on screen and on disk (any thread).</summary>
    public void Log(string line) => _server.Note(line);

    private void AppendLog(string line)
    {
        var text = _log.Text ?? "";
        _log.Text = text.Length > 200_000 ? text[^150_000..] + Environment.NewLine + line : (text.Length == 0 ? line : text + Environment.NewLine + line);
        _log.CaretIndex = _log.Text.Length;
    }

    private void RefreshServer()
    {
        if (_server.IsPublishing)
            (_serverState.Text, _serverState.Foreground) = (T("Publication en cours…", "Publishing…"), Brushes.Goldenrod);
        else if (_server.IsPublishingBridge && !_server.IsRunning)
            (_serverState.Text, _serverState.Foreground) = (T("Publication du pont en cours…", "Publishing the bridge…"), Brushes.Goldenrod);
        else if (_server.IsRunning)
        {
            var details = _status is null ? "" : T(
                $" — {_status.Players} page(s) de jeu ouverte(s), {_status.Bridges.Count} pont(s) connecté(s)",
                $" — {_status.Players} play page(s) open, {_status.Bridges.Count} bridge(s) connected");
            (_serverState.Text, _serverState.Foreground) = (T($"En marche sur http://{Environment.MachineName.ToLowerInvariant()}:{_settings.Port}", $"Running on http://{Environment.MachineName.ToLowerInvariant()}:{_settings.Port}") + details
                + (_server.IsPublishingBridge ? T(" — publication du pont…", " — publishing the bridge…") : ""), Brushes.SeaGreen);
        }
        else
            (_serverState.Text, _serverState.Foreground) = (T("Arrêté", "Stopped"), Brushes.IndianRed);
    }

    private async Task PollAsync()
    {
        _status = DatabaseReady ? await _server.StatusAsync(new ServerSettingsService(Database).ManagementKey()) : null;
        RefreshServer();
        RefreshActivity();
        RefreshAccounts();
    }

    // ---- Database ----

    private void CheckDatabase() => _report = DatabaseMaintenance.Check(Database);

    private Control DatabaseTab()
    {
        CheckDatabase();
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = _settings.DatabasePath, TextWrapping = TextWrapping.Wrap });
        var report = _report!;
        var (text, color) = report switch
        {
            { Error: { } error } => (T($"Fichier illisible : {error}", $"Unreadable file: {error}"), Brushes.IndianRed),
            { State: DatabaseState.Missing } => (T("La base n’existe pas encore : créez-la.", "The database does not exist yet: create it."), Brushes.Goldenrod),
            { State: DatabaseState.Outdated } => (T($"Mises à jour à appliquer : {string.Join(", ", report.PendingMigrations)}. Une copie datée est faite avant.",
                $"Updates to apply: {string.Join(", ", report.PendingMigrations)}. A dated copy is made first."), Brushes.Goldenrod),
            { Integrity: not "ok" } => (T($"Contrôle d’intégrité : {report.Integrity}", $"Integrity check: {report.Integrity}"), Brushes.IndianRed),
            _ => (T("Base prête (à jour, intégrité vérifiée).", "Database ready (up to date, integrity checked)."), Brushes.SeaGreen),
        };
        panel.Children.Add(new TextBlock { Text = text, Foreground = color, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        var buttons = Row();
        if (report.State == DatabaseState.Missing && report.Error is null)
            buttons.Children.Add(Button(T("Créer la base", "Create the database"), () => MigrateAsync()));
        if (report.State == DatabaseState.Outdated)
            buttons.Children.Add(Button(T("Mettre à jour (copie datée avant)", "Update (dated copy first)"), () => MigrateAsync()));
        if (report.State != DatabaseState.Missing)
            buttons.Children.Add(Button(T("Faire une copie de sauvegarde", "Make a backup copy"), () =>
            {
                AppendLog($"[Soroto Server] Backup: {DatabaseMaintenance.Backup(Database)}");
                return Task.CompletedTask;
            }));
        buttons.Children.Add(Button(T("Vérifier", "Check"), () =>
        {
            Build();
            return Task.CompletedTask;
        }));
        panel.Children.Add(buttons);
        panel.Children.Add(Muted(T("Les copies datées sont rangées dans le dossier « backups » à côté de la base. Le chemin se change dans l’onglet Serveur.",
            "Dated copies go to the \"backups\" folder next to the database. The path is changed in the Server tab.")));
        panel.Children.Add(BackupsSection());
        return panel;
    }

    private async Task MigrateAsync()
    {
        try
        {
            var backup = DatabaseMaintenance.MigrateWithBackup(Database);
            AppendLog(backup is null ? $"[Soroto Server] Database ready: {Database.Path}" : $"[Soroto Server] Database updated, copy before: {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            AppendLog($"[Soroto Server] {ex.Message}");
        }
        Build();
        if (DatabaseReady && !_server.IsRunning)
            await StartupAsync();
    }

    // ---- Accounts ----

    private Control AccountsTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Section(T("Inviter un joueur", "Invite a player")));
        panel.Children.Add(Muted(T("Saisissez son e-mail : un lien à usage unique (7 jours) est créé. Envoyez-le-lui ; il y choisira son mot de passe.",
            "Type their e-mail: a single-use link (7 days) is created. Send it to them; they will choose their password there.")));
        panel.Children.Add(Field(T("Adresse e-mail", "E-mail address"), _inviteEmail));
        panel.Children.Add(Row(
            Button(T("Créer l’invitation", "Create the invitation"), () => InviteAsync(_inviteEmail.Text ?? "")),
            Button(T("Copier le lien", "Copy the link"), async () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && !string.IsNullOrEmpty(_inviteLink.Text))
                    await clipboard.SetTextAsync(_inviteLink.Text);
            })));
        panel.Children.Add(_inviteLink);

        panel.Children.Add(Section(T("Comptes", "Accounts")));
        panel.Children.Add(_accounts);
        panel.Children.Add(Row(
            Button(T("Renvoyer l’invitation", "Send the invitation again"), () => Selected() is { AccountId: null } row ? InviteAsync(row.Email) : Task.CompletedTask),
            Button(T("Annuler l’invitation", "Cancel the invitation"), () => OnSelected(row => row.InvitationId is { } id ? Do(() => Accounts().CancelInvitation(id)) : null)),
            Button(T("Désactiver / réactiver", "Disable / enable"), () => OnSelected(row => row.AccountId is { } id
                ? Do(() => Accounts().SetDisabled(id, row.State != AccountRowState.Disabled)) : null)),
            Button(T("Révoquer les jetons du pont", "Revoke the bridge tokens"), () => OnSelected(row => row.AccountId is { } id
                ? Do(() =>
                {
                    var revoked = Accounts().RevokeBridgeTokens(id);
                    Message(T($"{revoked} jeton(s) révoqué(s).", $"{revoked} token(s) revoked."));
                }) : null))));
        panel.Children.Add(Row(
            Button(T("Rattacher les anciennes sauvegardes", "Attach the older saves"), () => OnSelected(row => row.AccountId is { } id ? Do(() =>
            {
                var attached = AccountSaves.AttachLegacy(_settings.SavesPath, id);
                Message(T($"{attached.Moved.Count} document(s) rattaché(s) à {row.Email}, {attached.Skipped.Count} laissé(s) en place (déjà présents).",
                    $"{attached.Moved.Count} document(s) attached to {row.Email}, {attached.Skipped.Count} left in place (already there)."));
            }) : null)),
            Button(T("Supprimer le compte…", "Delete the account…"), DeleteSelectedAsync)));
        panel.Children.Add(_accountMessage);
        var legacy = SafeLegacyCount();
        if (legacy > 0)
            panel.Children.Add(Muted(T($"{legacy} sauvegarde(s) de la ligne de commande ne sont rattachées à aucun compte : choisissez un compte puis « Rattacher les anciennes sauvegardes ».",
                $"{legacy} save(s) of the command line are not attached to any account: pick an account, then \"Attach the older saves\".")));
        return panel;
    }

    private int SafeLegacyCount()
    {
        try
        {
            return AccountSaves.Legacy(_settings.SavesPath).Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return 0;
        }
    }

    private AccountService Accounts() => new(Database);

    private AccountRow? Selected() => _accounts.SelectedIndex is var i && i >= 0 && i < _rows.Count ? _rows[i] : null;

    private Task OnSelected(Func<AccountRow, Task?> action)
    {
        if (Selected() is not { } row)
        {
            Message(T("Choisissez d’abord une ligne de la liste.", "Pick a line of the list first."));
            return Task.CompletedTask;
        }
        return action(row) ?? Task.CompletedTask;
    }

    private Task Do(Action action)
    {
        try
        {
            action();
        }
        catch (LocalizedException ex)
        {
            Message(ex.Text[_l.Current]);
        }
        RefreshAccounts();
        return Task.CompletedTask;
    }

    private void Message(string text) => _accountMessage.Text = text;

    private Task InviteAsync(string email)
    {
        if (!DatabaseReady)
        {
            Message(T("La base de données n’est pas prête.", "The database is not ready."));
            return Task.CompletedTask;
        }
        try
        {
            var invitation = Accounts().Invite(email);
            _inviteLink.Text = $"{_settings.InvitationBase}/invite#{invitation.Code}";
            Message(T($"Invitation de {invitation.Invitation.Email} valable jusqu’au {invitation.Invitation.ExpiresAt.ToLocalTime():g} : copiez le lien et envoyez-le-lui.",
                $"Invitation for {invitation.Invitation.Email} valid until {invitation.Invitation.ExpiresAt.ToLocalTime():g}: copy the link and send it to them."));
        }
        catch (LocalizedException ex)
        {
            _inviteLink.Text = "";
            Message(ex.Text[_l.Current]);
        }
        RefreshAccounts();
        return Task.CompletedTask;
    }

    private async Task DeleteSelectedAsync()
    {
        if (Selected() is not { AccountId: { } id } row)
        {
            Message(T("Choisissez d’abord un compte.", "Pick an account first."));
            return;
        }
        var confirm = new ConfirmWindow(T("Supprimer le compte", "Delete the account"),
            T($"Supprimer définitivement le compte {row.Email}, ses parties, ses personnages et ses contenus, et révoquer ses jetons de pont ? Ce n’est pas réversible.",
                $"Permanently delete the account {row.Email}, its games, characters and content, and revoke its bridge tokens? This cannot be undone."),
            T("Supprimer", "Delete"), T("Annuler", "Cancel")) { Icon = Icon };
        if (await confirm.ShowDialog<bool>(this))
            await Do(() =>
            {
                Accounts().DeleteAccount(id);
                AccountSaves.DeleteAccount(_settings.SavesPath, id);
                Message(T($"Compte {row.Email} supprimé.", $"Account {row.Email} deleted."));
            });
    }

    private void RefreshAccounts()
    {
        if (!DatabaseReady)
        {
            _accounts.ItemsSource = new[] { T("La base de données n’est pas prête (onglet Base de données).", "The database is not ready (Database tab).") };
            _rows = [];
            return;
        }
        var service = Accounts();
        var selected = Selected()?.Email;
        _rows = AccountList.Build(service.Accounts(), service.Invitations(), _status, DateTime.UtcNow);
        _accounts.ItemsSource = _rows.Select(Describe).ToList();
        _accounts.SelectedIndex = _rows.ToList().FindIndex(r => r.Email == selected);
    }

    private string Describe(AccountRow row)
    {
        var state = row.State switch
        {
            AccountRowState.Invited => T($"invité (lien valable jusqu’au {row.InvitationExpires!.Value.ToLocalTime():g})", $"invited (link valid until {row.InvitationExpires!.Value.ToLocalTime():g})"),
            AccountRowState.InvitationExpired => T("invitation expirée", "invitation expired"),
            AccountRowState.Disabled => T("désactivé", "disabled"),
            _ => T("actif", "active"),
        };
        var details = row.AccountId is null ? "" : T(
            $" — créé le {row.Created.ToLocalTime():d}, dernière connexion {(row.LastLogin is { } last ? last.ToLocalTime().ToString("g") : "jamais")}",
            $" — created {row.Created.ToLocalTime():d}, last sign-in {(row.LastLogin is { } last2 ? last2.ToLocalTime().ToString("g") : "never")}");
        var bridge = row.Bridge is { } b ? T($" — pont connecté ({b.MachineName}, {b.Modules} modèle(s))", $" — bridge connected ({b.MachineName}, {b.Modules} model(s))") : "";
        return $"{row.Email} — {state}{details}{bridge}";
    }

    // ---- Notification area ----

    public void ShowFromTray() => TrayMinimize.ShowBack(this);

    // ---- Backups ----

    private string BackupFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_settings.DatabasePath))!, "backups");

    private readonly ListBox _backups = new() { MinHeight = 120 };
    private IReadOnlyList<BackupInfo> _backupList = [];

    private void Backup(string reason)
    {
        try
        {
            var backup = ServerBackups.Create(Database, _settings.SavesPath, BackupFolder, reason);
            AppendLog($"[Soroto Server] Backup: {backup.Path} ({backup.Size / 1024} KB)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppendLog($"[Soroto Server] Backup failed: {ex.Message}");
        }
        RefreshBackups();
    }

    private void RefreshBackups()
    {
        _backupList = ServerBackups.List(BackupFolder);
        _backups.ItemsSource = _backupList.Select(b => $"{b.CreatedAt:g} — {ReasonName(b.Reason)} — {b.Size / 1024:N0} Ko").ToList();
    }

    private string ReasonName(string reason) => reason switch
    {
        "update" => T("avant une mise à jour", "before an update"),
        "manual" => T("à la demande", "on demand"),
        "before-restore" => T("avant une restauration", "before a restore"),
        _ => reason,
    };

    private Control BackupsSection()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Section(T("Sauvegardes complètes", "Full backups")));
        panel.Children.Add(Muted(T(
            $"La base et le dossier des sauvegardes (parties, personnages, contenus de tous les comptes) dans une archive datée. Une est faite avant chaque mise à jour (les {ServerBackups.KeptAutomatic} dernières sont gardées).",
            $"The database and the saves folder (games, characters, content of every account) in a dated archive. One is made before each update (the last {ServerBackups.KeptAutomatic} are kept).")));
        RefreshBackups();
        panel.Children.Add(_backups);
        panel.Children.Add(Row(
            Button(T("Sauvegarder maintenant", "Back up now"), () =>
            {
                Backup("manual");
                return Task.CompletedTask;
            }),
            Button(T("Restaurer la sauvegarde choisie…", "Restore the chosen backup…"), RestoreAsync)));
        return panel;
    }

    private async Task RestoreAsync()
    {
        int index = _backups.SelectedIndex;
        if (index < 0 || index >= _backupList.Count)
            return;
        var backup = _backupList[index];
        var confirm = new ConfirmWindow(T("Restaurer une sauvegarde", "Restore a backup"),
            T($"Remplacer la base et toutes les sauvegardes des joueurs par celles du {backup.CreatedAt:g} ? Le serveur est arrêté pendant la restauration ; l’état actuel est d’abord sauvegardé.",
                $"Replace the database and every player's saves with those of {backup.CreatedAt:g}? The server is stopped during the restore; the current state is backed up first."),
            T("Restaurer", "Restore"), T("Annuler", "Cancel")) { Icon = Icon };
        if (!await confirm.ShowDialog<bool>(this))
            return;
        bool wasRunning = _server.IsRunning;
        await _server.StopAsync();
        try
        {
            var safety = ServerBackups.Restore(backup, Database, _settings.SavesPath, BackupFolder);
            AppendLog($"[Soroto Server] Restored {backup.FileName} (current state saved first: {safety.FileName}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppendLog($"[Soroto Server] Restore failed: {ex.Message}");
        }
        Build();
        if (wasRunning && DatabaseReady)
            _server.Start();
    }

    // ---- Activity ----

    private readonly TextBlock _activity = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _trace = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, MinHeight = 300 };
    private readonly CheckBox _traceOn = new();

    private Control ActivityTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(_activity);
        panel.Children.Add(Section(T("Trace des appels au modèle", "Model call trace")));
        panel.Children.Add(Muted(T("Enregistre les prompts et les réponses brutes des 100 derniers tours de chaque partie, en mémoire seulement. À n’activer que pour un diagnostic : les prompts contiennent les parties des joueurs.",
            "Records the prompts and raw answers of each game's last 100 turns, in memory only. Turn it on only to diagnose: prompts hold the players' games.")));
        _traceOn.Content = T("Enregistrer les appels", "Record the calls");
        _traceOn.IsChecked = _status?.ShowLlmTrace == true;
        _traceOn.IsCheckedChanged += async (_, _) =>
        {
            if (DatabaseReady && !await _server.SetTraceAsync(new ServerSettingsService(Database).ManagementKey(), _traceOn.IsChecked == true))
                AppendLog(T("[Soroto Server] Le serveur ne répond pas : trace non modifiée.", "[Soroto Server] The server does not answer: trace unchanged."));
        };
        panel.Children.Add(Row(_traceOn, Button(T("Afficher les derniers appels", "Show the last calls"), ShowTraceAsync)));
        panel.Children.Add(_trace);
        RefreshActivity();
        return panel;
    }

    private void RefreshActivity()
    {
        if (_status is not { } status)
        {
            _activity.Text = _server.IsRunning ? T("En attente de l’état du serveur…", "Waiting for the server's state…") : T("Le serveur est arrêté.", "The server is stopped.");
            return;
        }
        var emails = DatabaseReady ? Accounts().Accounts().ToDictionary(a => a.Id, a => a.Email) : [];
        string Who(int id) => emails.GetValueOrDefault(id) ?? (id == 0 ? "—" : $"#{id}");
        var lines = new List<string>
        {
            T($"En marche depuis {status.StartedAt.ToLocalTime():g} — {status.Players} page(s) de jeu ouverte(s) — {status.PendingCalls} appel(s) au modèle en cours",
                $"Running since {status.StartedAt.ToLocalTime():g} — {status.Players} play page(s) open — {status.PendingCalls} model call(s) in progress"),
            "",
            T($"Ponts connectés ({status.Bridges.Count}) :", $"Connected bridges ({status.Bridges.Count}):"),
        };
        lines.AddRange(status.Bridges.Select(b => $"  {Who(b.AccountId)} — {b.MachineName}, {T("pont", "bridge")} {b.BridgeVersion}, {b.Modules} {T("modèle(s)", "model(s)")}, {T("depuis", "since")} {b.ConnectedAt.ToLocalTime():t}"));
        lines.Add("");
        lines.Add(T("Dernières erreurs :", "Last errors:"));
        var errors = status.RecentErrors ?? [];
        lines.AddRange(errors.Count == 0 ? [T("  aucune", "  none")] : errors.Take(20).Select(e => $"  {e.Time.ToLocalTime():g} — {Who(e.AccountId)} — {e.Message}"));
        _activity.Text = string.Join(Environment.NewLine, lines);
    }

    private async Task ShowTraceAsync()
    {
        if (!DatabaseReady || await _server.TraceAsync(new ServerSettingsService(Database).ManagementKey()) is not { } turns)
        {
            _trace.Text = T("Le serveur ne répond pas.", "The server does not answer.");
            return;
        }
        if (turns.Count == 0)
        {
            _trace.Text = T("Aucun appel enregistré (la trace est-elle activée ?).", "No call recorded (is the trace on?).");
            return;
        }
        var emails = Accounts().Accounts().ToDictionary(a => a.Id, a => a.Email);
        var text = new System.Text.StringBuilder();
        foreach (var entry in turns)
        {
            var turn = entry.Turn;
            text.AppendLine($"=== {turn.Time.ToLocalTime():g} — {emails.GetValueOrDefault(entry.AccountId, $"#{entry.AccountId}")} — {entry.Game} — {turn.Kind}{(turn.Input is { } input ? $" : {input}" : "")}");
            if (turn.Error is { } turnError)
                text.AppendLine($"!!! {turnError}");
            foreach (var call in turn.Calls)
            {
                text.AppendLine($"--- {call.Source}{(call.Correction ? " (correction)" : "")}{(call.Schema is { } schema ? $" [{schema}]" : "")} — {call.Seconds} s");
                foreach (var message in call.Messages)
                    text.AppendLine($"[{message.Role}] {Shorten(message.Content)}");
                if (call.Response is { } response)
                    text.AppendLine($"[answer] {Shorten(response)}");
                if (call.Error is { } callError)
                    text.AppendLine($"[error] {callError}");
            }
            text.AppendLine();
        }
        _trace.Text = text.ToString();
    }

    private static string Shorten(string text) => text.Length > 4000 ? text[..4000] + " […]" : text;

    // ---- Server Test Model ----

    private Control TestModelTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Muted(T(
            "Le modèle chargé dans LM Studio sur cette machine, proposé à tous les joueurs. C’est le seul modèle qui tourne sur le serveur : les autres viennent du pont de chaque joueur.",
            "The model loaded in LM Studio on this machine, offered to every player. It is the only model running on the server: the others come from each player's bridge.")));
        if (!DatabaseReady)
        {
            panel.Children.Add(Muted(T("La base de données n’est pas prête.", "The database is not ready.")));
            return panel;
        }
        var saved = new ServerSettingsService(Database).ServerTestModel();
        _testEnabled.Content = T("Proposer Server Test Model aux joueurs", "Offer Server Test Model to the players");
        _testEnabled.IsChecked = saved.Enabled;
        panel.Children.Add(_testEnabled);
        _testForm = new ModelConfigView(_l, _secrets, () => new HttpClient(), [LlmPresets.ServerTestModel], showName: false);
        _testForm.Load(new ModelSettings
        {
            Preset = LlmPresets.ServerTestModel.Id,
            BaseUrl = saved.Url.Length > 0 ? saved.Url : LlmPresets.ServerTestModel.BaseUrl,
            Model = saved.Model,
        });
        panel.Children.Add(_testForm);
        panel.Children.Add(Muted(T("Modèle vide : celui qui est chargé dans LM Studio. Le serveur relit ces réglages à chaque appel : pas besoin de le redémarrer.",
            "Empty model: whichever is loaded in LM Studio. The server reads these settings on every call: no restart needed.")));
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(Row(Button(T("Enregistrer", "Save"), () =>
        {
            var form = _testForm.Read();
            new ServerSettingsService(Database).SetServerTestModel(new ServerTestModelSettings(_testEnabled.IsChecked == true, form.BaseUrl, form.Model));
            message.Text = T("Enregistré.", "Saved.");
            return Task.CompletedTask;
        })));
        panel.Children.Add(message);
        return panel;
    }
}

/// <summary>A yes / no question before an action that cannot be undone.</summary>
public sealed class ConfirmWindow : Window
{
    public ConfirmWindow(string title, string message, string yes, string no)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        var confirm = new Button { Content = yes, Background = Brushes.IndianRed, Foreground = Brushes.White };
        confirm.Click += (_, _) => Close(true);
        var cancel = new Button { Content = no };
        cancel.Click += (_, _) => Close(false);
        Content = new StackPanel
        {
            Margin = new(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, confirm } },
            },
        };
    }
}
