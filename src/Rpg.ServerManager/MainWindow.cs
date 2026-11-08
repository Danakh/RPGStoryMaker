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
/// ORACLE Server's window, in four tabs: the server (port, folders, publication, start / stop, log, firewall), the database
/// (creation, check, dated backups, migrations), the accounts (invitations, disabling, bridge tokens, deletion, older saves)
/// and Server Test Model (the shared model form, on or off for every player).
/// </summary>
public sealed class MainWindow : Window
{
    private readonly ManagerSettings _settings;
    private readonly JsonFile<ManagerSettings> _file;
    private readonly DesktopLanguage _l;
    private readonly ServerProcess _server;
    private readonly SecretProtector _secrets = new(JsonFile<ManagerSettings>.ApplicationFolder("server"));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private ManagerStatusDto? _status;
    private DatabaseReport? _report;
    private int _tab;

    // Server tab
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _saves = new(), _database = new(), _publicAddress = new() { Watermark = "http://oracle.example.com:7019" };
    private readonly NumericUpDown _httpsPort = new() { Minimum = 0, Maximum = 65535, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _certificate = new() { Watermark = @"C:rtificatsoracle.pfx" }, _certificatePassword = new() { PasswordChar = '•' }, _proxies = new() { Watermark = "127.0.0.1" };
    private readonly NumericUpDown _quotaGames = Quota(), _quotaCharacters = Quota(), _quotaContents = Quota();

    private readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, Height = 260 };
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
        Closing += async (_, _) => await _server.StopAsync();
        // Before building the tabs: they show what the database holds (quotas, accounts…).
        CheckDatabase();
        Build();
    }

    private string T(string french, string english) => _l.T(french, english);

    private OracleDatabase Database => new(_settings.DatabasePath);

    private bool DatabaseReady => _report?.IsHealthy == true;

    private void Save() => _file.Save(_settings);

    /// <summary>On opening: checks the database, publishes the server when the sources changed, then starts it.</summary>
    public async Task StartupAsync()
    {
        CheckDatabase();
        if (!DatabaseReady)
        {
            _tab = 1;
            Build();
            return;
        }
        if (await _server.NeedsPublishingAsync() && !await PublishAsync())
            return;
        _server.Start();
    }

    private void Build()
    {
        Title = "ORACLE Server";
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = T("Serveur", "Server"), Content = Scroll(ServerTab()) });
        tabs.Items.Add(new TabItem { Header = T("Base de données", "Database"), Content = Scroll(DatabaseTab()) });
        tabs.Items.Add(new TabItem { Header = T("Comptes", "Accounts"), Content = Scroll(AccountsTab()) });
        tabs.Items.Add(new TabItem { Header = "Server Test Model", Content = Scroll(TestModelTab()) });
        tabs.SelectedIndex = _tab;
        tabs.SelectionChanged += (_, _) => _tab = tabs.SelectedIndex;

        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(8) };
        foreach (var language in Languages.All)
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

    private Control ServerTab()
    {
        var panel = new StackPanel { Spacing = 8 };
        if (DatabaseReady)
        {
            var quotas = new ServerSettingsService(Database).Quotas();
            (_quotaGames.Value, _quotaCharacters.Value, _quotaContents.Value) = (quotas.Games, quotas.Characters, quotas.Contents);
        }
        panel.Children.Add(_serverState);
        panel.Children.Add(Row(
            Button(T("Démarrer", "Start"), () =>
            {
                if (DatabaseReady)
                    _server.Start();
                else
                    AppendLog(T("[ORACLE Server] La base de données n’est pas prête (onglet Base de données).", "[ORACLE Server] The database is not ready (Database tab)."));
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

        panel.Children.Add(Section(T("Réglages", "Settings")));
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
        panel.Children.Add(Row(Button(T("Enregistrer les réglages", "Save the settings"), async () =>
        {
            _settings.Port = (int)(_port.Value ?? 7019);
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
            CheckDatabase();
            AppendLog(T("[ORACLE Server] Réglages enregistrés : redémarrez le serveur pour les appliquer.", "[ORACLE Server] Settings saved: restart the server to apply them."));
            await Task.CompletedTask;
        })));

        panel.Children.Add(Section(T("Pare-feu", "Firewall")));
        panel.Children.Add(Muted(T("Les joueurs doivent pouvoir joindre le port depuis le réseau. Commande à lancer en administrateur :",
            "Players must be able to reach the port from the network. Command to run as administrator:")));
        panel.Children.Add(new TextBox { Text = ServerProcess.FirewallCommand(_settings.Port), IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
        if (OperatingSystem.IsWindows())
            panel.Children.Add(Row(Button(T("Créer la règle (droits d’administrateur)", "Create the rule (administrator rights)"), () =>
            {
                AppendLog(ServerProcess.CreateFirewallRule(_settings.Port)
                    ? T("[ORACLE Server] Règle de pare-feu créée.", "[ORACLE Server] Firewall rule created.")
                    : T("[ORACLE Server] Règle de pare-feu non créée (refusée ou échec).", "[ORACLE Server] Firewall rule not created (refused or failed)."));
                return Task.CompletedTask;
            })));

        panel.Children.Add(Section(T("Journal du serveur", "Server log")));
        _log.Text = string.Join(Environment.NewLine, _server.Log);
        panel.Children.Add(_log);
        return panel;
    }

    private async Task<bool> PublishAsync()
    {
        var published = await _server.PublishAsync();
        if (published)
            Save();
        return published;
    }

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
        else if (_server.IsRunning)
        {
            var details = _status is null ? "" : T(
                $" — {_status.Players} page(s) de jeu ouverte(s), {_status.Bridges.Count} pont(s) connecté(s)",
                $" — {_status.Players} play page(s) open, {_status.Bridges.Count} bridge(s) connected");
            (_serverState.Text, _serverState.Foreground) = (T($"En marche sur http://{Environment.MachineName.ToLowerInvariant()}:{_settings.Port}", $"Running on http://{Environment.MachineName.ToLowerInvariant()}:{_settings.Port}") + details, Brushes.SeaGreen);
        }
        else
            (_serverState.Text, _serverState.Foreground) = (T("Arrêté", "Stopped"), Brushes.IndianRed);
    }

    private async Task PollAsync()
    {
        _status = DatabaseReady ? await _server.StatusAsync(new ServerSettingsService(Database).ManagementKey()) : null;
        RefreshServer();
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
                AppendLog($"[ORACLE Server] Backup: {DatabaseMaintenance.Backup(Database)}");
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
        return panel;
    }

    private async Task MigrateAsync()
    {
        try
        {
            var backup = DatabaseMaintenance.MigrateWithBackup(Database);
            AppendLog(backup is null ? $"[ORACLE Server] Database ready: {Database.Path}" : $"[ORACLE Server] Database updated, copy before: {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            AppendLog($"[ORACLE Server] {ex.Message}");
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
                Message(T($"{attached.Moved.Count} fichier(s) rattaché(s) à {row.Email}, {attached.Skipped.Count} laissé(s) en place (déjà présents).",
                    $"{attached.Moved.Count} file(s) attached to {row.Email}, {attached.Skipped.Count} left in place (already there)."));
            }) : null)),
            Button(T("Supprimer le compte…", "Delete the account…"), DeleteSelectedAsync)));
        panel.Children.Add(_accountMessage);
        var legacy = SafeLegacyCount();
        if (legacy > 0)
            panel.Children.Add(Muted(T($"{legacy} fichier(s) de sauvegarde d’avant les comptes ne sont rattachés à aucun compte : choisissez un compte puis « Rattacher les anciennes sauvegardes ».",
                $"{legacy} save file(s) from before accounts are not attached to any account: pick an account, then \"Attach the older saves\".")));
        return panel;
    }

    private int SafeLegacyCount()
    {
        try
        {
            return AccountSaves.Legacy(_settings.SavesPath).Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
