# Feuille de route — Serveur public, comptes et pont ORACLE

Mise en place d'un serveur ORACLE accessible à distance, où chaque joueur a un compte et apporte son propre modèle par le **pont ORACLE** (`oracle-bridge`), une petite application installée sur sa machine. Côté serveur, l'application **ORACLE Server** (`oracle-server`) gère la base de données, les comptes, Server Test Model, la publication et le lancement du serveur ; `updateLaunch.bat` se contente de mettre le dépôt à jour et de lancer ORACLE Server. Cette feuille de route remplace la « Conception : serveur distant et modèles fournis par les joueurs » de la phase 8 de [ROADMAP.md](ROADMAP.md) (2026-11-03) : le pont devient une application à fenêtre plutôt qu'une commande du CLI, et le fournisseur dans le navigateur est abandonné.

Le CLI n'est pas concerné : il garde tous les fournisseurs en local (LM Studio, Ollama, Claude Code, Anthropic…), sans compte.

## Décisions (validées le 2026-11-08)

1. **Aucun modèle ne tourne sur le serveur, sauf « Server Test Model »** (le modèle chargé dans le LM Studio de la machine du serveur, `ServerTestModelProvider`). Le serveur n'exécute plus jamais `claude`, n'appelle plus d'URL donnée par un utilisateur et ne stocke plus aucune clé API d'utilisateur. Les fournisseurs `OpenAiCompatible`, `Anthropic` et `ClaudeCode` restent dans `Rpg.AI`, mais seuls le CLI et le pont les utilisent.
2. **Le pont se connecte au serveur, jamais l'inverse.** Le pont ouvre une connexion SignalR sortante vers le hub `/hubs/bridge`, et le serveur lui envoie les appels de modèle (client results SignalR). On évite ainsi la redirection de port chez le joueur, le CORS, l'accès au réseau local depuis une page HTTPS et l'onglet à garder ouvert. Le navigateur ne relaie rien.
3. **Applications à fenêtre en Avalonia** (Windows, macOS et Linux avec le même code C#) : le pont chez le joueur et ORACLE Server sur la machine du serveur. Elles partagent une bibliothèque de composants (`Rpg.Desktop`), notamment la configuration d'un modèle.
4. **Le pont déclare des modules.** Un module est un modèle utilisable, configuré dans le pont : Claude Code, LM Studio, Ollama, llama.cpp, API Anthropic, OpenAI-compatible (OpenAI, OpenRouter…). La page web ne propose plus que **Server Test Model** (s'il est chargé) et **les modules déclarés par le pont du compte**. Le joueur choisit un module pour chaque rôle (MJ, résumés, auteur).
5. **Toute la configuration des modèles et ses instructions passent dans le pont.** Cela comprend les presets, la détection (Claude Code installé ? LM Studio lancé ? modèle chargé ?), le test de connexion et les étapes de résolution par serveur (les `Steps` actuels de `LlmStatus`). **Les clés API et les URL locales restent sur la machine du joueur** : elles ne transitent jamais par le serveur.
6. **Connexion du pont** : le joueur saisit son e-mail et son mot de passe, que le pont échange contre un **jeton de pont** révocable. Une option **« Se souvenir de moi »** garde l'e-mail et le mot de passe **chiffrés sur la machine du joueur** (DPAPI sous Windows, trousseau du système ailleurs ; rien n'est envoyé ailleurs qu'au serveur à la connexion). Au lancement suivant, le pont se reconnecte seul avec le jeton, ou avec les identifiants mémorisés si le jeton a été révoqué ou a expiré. Sans l'option, seul le jeton est gardé pour la session.
7. **Comptes créés uniquement par l'administrateur, sur invitation.** L'administrateur saisit seulement l'e-mail du joueur. Une invitation (lien à usage unique, avec une date d'expiration) est créée, et le joueur choisit lui-même son mot de passe en ouvrant le lien. L'identifiant du compte est l'e-mail. Il n'y a pas d'inscription libre. Les comptes sont supprimés à la main par l'administrateur, à la demande du joueur ; la suppression depuis la page web viendra plus tard.
8. **Comptes joueurs dans une base SQLite** (EF Core, fichier unique à côté du serveur, partagé par `Rpg.Server` et ORACLE Server). Les parties, personnages et contenus du joueur deviennent propres à chaque compte. Les sauvegardes restent en fichiers JSON dans un dossier par compte, et leur migration vers SQLite reste une étape à part (voir [ROADMAP.md](ROADMAP.md)).
9. **Le serveur est blindé.** Toute API qui n'a plus d'usage est supprimée (pas seulement masquée), toute API restante exige un compte et ne touche qu'aux données de ce compte, et l'administration (comptes, base, Server Test Model) passe dans ORACLE Server, sur la machine du serveur.

### À décider plus tard

- **Envoi des invitations** : au départ, ORACLE Server affiche le lien à copier et à envoyer soi-même. Un envoi par e-mail (SMTP configuré dans ORACLE Server) pourra venir ensuite.
- **Avenir de la page web `/admin`** : la trace des appels au LLM (`ShowLlmTrace`) y reste tant qu'ORACLE Server ne sait pas l'afficher.

## Architecture cible

```
Navigateur (Rpg.Web) ──cookie──▶ Rpg.Server ◀──jeton de pont── oracle-bridge (machine du joueur)
                                   │  /api/*  (compte requis)          │ modules : Claude Code, LM Studio,
                                   │  /hubs/game  (compte requis)      │ Ollama, Anthropic, OpenAI-compatible…
                                   │  /hubs/bridge ◀── connexion sortante du pont
                                   │  BridgeProvider : ILlmProvider ──▶ appel envoyé au pont du compte
                                   │  ServerTestModelProvider ──▶ LM Studio local du serveur (seul modèle serveur)
                                   │
updateLaunch.bat ─ git pull ─▶ oracle-server (même machine) ──publie / lance / arrête──┘
         └──────────────── SQLite : comptes, invitations, jetons de pont, choix de modules, réglages du serveur
```

- **`src/Rpg.Server.Data`** (EF Core SQLite) : modèle de la base, migrations, services de comptes et d'invitations. Utilisé par `Rpg.Server` et ORACLE Server.
- **`src/Rpg.Desktop`** (Avalonia, générique) : localisation des fenêtres (`Rpg.Localization`), stockage chiffré local, composant de configuration d'un modèle (preset, URL, modèle, clé, détection, test, étapes de résolution) partagé par le pont et ORACLE Server.
- **`src/Rpg.Bridge`** (application `oracle-bridge`, générique : ne référence aucun système de règles) : fenêtre, configuration locale des modules, client SignalR, exécution des appels avec les providers de `Rpg.AI`. Publié en exécutable autonome, téléchargeable depuis la page web.
- **`src/Rpg.ServerManager`** (application `oracle-server`) : base de données, comptes, Server Test Model, publication et lancement du serveur. Lancée par `updateLaunch.bat` après le `git pull`. Ne référence aucun système de règles : il lance `Rpg.Server`, qui les embarque.
- **Protocole du pont** (DTO dans `Rpg.Contracts`, versionné) : `BridgeHello` (version du protocole, version du pont, modules), `BridgeModule` (id, nom, type, modèle, capacités : streaming, schéma JSON, état), `BridgeCall` (identifiant d'appel, module, `LlmRequest` sérialisée), réponse complète ou fragments de streaming avec l'identifiant d'appel, erreur (`LlmFailure` + message). Une version incompatible est refusée avec un message clair (« mettez le pont à jour »).
- **`BridgeProvider : ILlmProvider`** (serveur) : il appelle la connexion du pont du compte pour le module choisi. Le streaming remonte par une méthode du hub, puis il est relayé au joueur par `GameHub` comme aujourd'hui. Pont absent → `LlmException` (`Unreachable`) avec un message qui pointe vers le pont ; déconnexion en plein tour → tour annulé, sauvegarde intacte (comportement actuel d'un échec de modèle).
- **`IGameMasterModels` par compte** : les modèles d'une partie sont ceux du compte propriétaire (module du pont par rôle, ou Server Test Model). `LlmSettingsStore` disparaît du serveur : la configuration de Server Test Model est dans la base, écrite par ORACLE Server.

## Phases

### S0 — Avant le premier test public (immédiat)
- [x] Réglages LLM (`GET|POST /api/llm/settings`), test de réglages non enregistrés (`POST /api/llm/status`), `ping` et `chat` réservés à la machine du serveur (même filtre `LocalOnly` que `/api/admin` : ailleurs, route inconnue) ; panneaux masqués sur `/tools` pour les visiteurs distants, bandeau sans étapes de configuration ni lien vers les Outils (« prévenez l'administrateur ») ; `GET /api/llm/status` et `/api/llm/presets` restent ouverts
- [x] `updateLaunch.bat` (pull, publication Release dans `publish/`, lancement sur `0.0.0.0:<port>`, 7019 par défaut) ; règle de pare-feu : TCP entrant sur le port. En S5, il ne fera plus que le `git pull` et le lancement d'ORACLE Server
- [x] Client web publiable en Release : `index.html` sans marqueurs d'empreinte (`OverrideHtmlAssetPlaceholders` n'était pas appliqué par `dotnet publish` côté serveur)

### S1 — Base de données et comptes (fait le 2026-11-08)
- [x] `Rpg.Server.Data` (EF Core SQLite) : `Accounts` (id, e-mail unique, hash du mot de passe, langue, dates, désactivé, échecs/verrouillage, `SecurityStamp`), `Invitations` (e-mail, hash du code, expiration, utilisée, annulée), `BridgeTokens` (hash, compte, nom de la machine, création, dernière utilisation, expiration, révoqué), `ModelChoices` (compte, rôle → module du pont ou Server Test Model), `ServerSettings` (clé/valeur). Migrations (`dotnet tool run dotnet-ef migrations add <Nom> --project src/Rpg.Server.Data`) ; chemin configurable (`Database`, défaut `data/oracle.db` sous la racine du serveur, ignoré par git). Le serveur refuse de démarrer sur une base absente ou pas à jour, avec un message qui renvoie à ORACLE Server ou à `db migrate`
- [x] **En attendant ORACLE Server (S5)** : commandes de l'exécutable du serveur `Rpg.Server db status|migrate`, `invite <email> [--BaseUrl …] [--Days 7]` (affiche le lien), `accounts` ; `updateLaunch.bat` lance `db migrate` avant le serveur
- [x] Mots de passe hachés (`PasswordHasher` d'ASP.NET Core Identity), 8 caractères au moins et différent de l'e-mail, verrouillage 15 min après 5 échecs (le pont passe par le même verrou), e-mail inconnu aussi lent qu'un e-mail connu
- [x] Authentification par cookie pour le web (même origine, `HttpOnly`, `Secure` en HTTPS, `SameSite=Strict`, fin des sessions quand le mot de passe change ou que le compte est désactivé) et par jeton porteur pour le pont (`POST /api/auth/bridge-token`, n'ouvre que les routes de la politique `Bridge` : `GET /api/bridge/session` pour l'instant) ; `/hubs/game` authentifié ; `/hubs/bridge` (S3) acceptera le jeton aussi en `access_token` dans l'URL. Politique de repli : toute route exige un compte sauf `/api/health`, `/api/systems`, `/api/auth/*` (session, connexion, invitation) et le client web ; `/api/admin` et les réglages LLM exigent compte **et** machine du serveur (ailleurs 404, connecté ou non)
- [x] Pages web : connexion (`/login`, retour à la page demandée), déconnexion et changement de mot de passe (`/account`), **page d'invitation** (`/invite#<code>` : le code reste dans le fragment, jamais envoyé dans une URL ; lien expiré, remplacé ou déjà utilisé → message clair) ; tout le reste du site exige un compte (sauf `/about`) ; un 401 renvoie à la connexion
- [x] Tests : `WebApplicationFactory` avec une base temporaire (`AccountTests`, `TestAccounts`), accès refusé sans compte, cookie et jeton, invitation utilisée une seule fois, expirée ou remplacée, verrouillage, changement de mot de passe, compte désactivé, hub, serveur refusant de démarrer sans base

### S2 — Données par compte (fait le 2026-11-08)
- [x] Parties, personnages, contenus du joueur et traces LLM rangés par compte (`<saves>/<système>/accounts/<id>/…`, `AccountSaves` dans `Rpg.Server.Data`) ; `GameHost` est créé par compte (`GameHostFactory.For`, enregistré en scoped pour le compte de la requête ; le hub le demande à la fabrique), `ICharacterStore` et `SettingLibrary` reçoivent le dossier du compte ; verrous par fichier de partie, traces par compte
- [x] Chaque endpoint et chaque méthode du hub ne voient que le dossier du compte : la ressource d'un autre compte est inconnue (même réponse qu'une ressource inconnue, 400 comme aujourd'hui)
- [x] Reprise de l'existant : `Rpg.Server attach-saves <email>` déplace les sauvegardes d'avant les comptes vers le compte (fichier déjà présent : gardé, l'ancien laissé en place) ; `accounts` signale celles qui restent. ORACLE Server reprendra la commande (S5)
- [x] Le CLI garde son dossier actuel (sans compte)
- [x] Tests (`AccountIsolationTests`) : deux comptes ne voient ni ne modifient les données l'un de l'autre (REST et hub), contenus par compte, rattachement des anciennes sauvegardes

### S3 — Protocole du pont et fournisseur côté serveur (fait le 2026-11-08)
- [x] DTO du protocole dans `Rpg.Contracts` (`BridgeProtocol` : version 1, version minimale, chemin du hub, noms des messages ; `BridgeHelloDto` avec la langue du pont, `BridgeModuleDto`, `BridgeCallDto`, `BridgeRequestDto`, `BridgeResultDto`), conversion `LlmRequest` ↔ DTO et résultat/erreur ↔ `LlmResponse`/`LlmException` dans `Rpg.AI` (`BridgeConversion`, partagée avec le pont) ; les serveurs MCP ne sont pas transmis
- [x] `BridgeHub` (`/hubs/bridge`, jeton de pont obligatoire) : `Hello` (version refusée avec un message clair dans la langue du pont), registre en mémoire `BridgeRegistry` (un pont par compte ; le dernier connecté remplace l'autre, prévenu par `Replaced`), `UpdateModules` à chaud, `StreamChunk` accepté seulement de la connexion à qui l'appel a été envoyé, événement `Changed` (pour S6)
- [x] `BridgeProvider : ILlmProvider` : appel par résultat client SignalR (`Complete`), `StreamAsync` relaie les fragments (réponse entière à la fin si le module ne diffuse pas), `ListModelsAsync` = modèle du module ; délai (`Bridge:CallTimeout`, 10 min), annulation, déconnexion, pont absent, module disparu → `LlmException` localisée
- [x] Modèles par compte (`IAccountModels` → `AccountModels`) : choix par rôle en base (`AccountService.ModelChoices`/`SetModelChoice` : module du pont ou Server Test Model) ; sans choix, le premier module prêt du pont connecté ; sans pont, les réglages LLM du serveur (jusqu'à S6)
- [x] Tests (`BridgeTests`) : faux pont connecté au hub qui répond à la place du modèle, streaming relayé jusqu'au joueur, erreur du modèle du pont, module choisi, pont absent, pont déconnecté en plein tour (sauvegarde intacte), un pont ne reçoit que les appels de son compte, versions de protocole refusées, cookie refusé sur le hub du pont, le dernier pont connecté gagne

### S4 — Application `oracle-bridge` (Avalonia) (fait le 2026-11-08)
- [x] `Rpg.Desktop` (Avalonia 11.3, interfaces écrites en C# sans AXAML) : `DesktopLanguage` (FR / EN, retraduction à chaud), `SecretProtector` (DPAPI sous Windows ; ailleurs AES-GCM avec une clé dans un fichier lisible par l'utilisateur seul — **le trousseau de macOS / Linux reste à brancher**), `JsonFile<T>` (écriture atomique, `%APPDATA%\ORACLE\<application>`), `ModelSettings`, `ModelDetection`, composant `ModelConfigView` (type, adresse ou commande, modèle avec la liste trouvée par le test, clé jamais réaffichée, délai, bouton « Tester » avec l'erreur et les étapes)
- [x] Diagnostic générique `LlmDiagnostics` dans `Rpg.AI` (repris de `LlmStatus` : réglage manquant, test de connexion, étapes par serveur), utilisé par le pont et bientôt par ORACLE Server
- [x] Fenêtre principale (`Rpg.Bridge`, exécutable `oracle-bridge`) : adresse du serveur, e-mail et mot de passe, **« Se souvenir de moi »**, état (déconnecté / connexion / connecté / appel en cours, durée du dernier appel), message d'erreur, « Se reconnecter », « Se déconnecter » (efface jeton et identifiants), choix de la langue ; réduite, elle se cache dans la zone de notification (menu Afficher / Quitter)
- [x] `BridgeClient` : vérifie la version du serveur (`GET /api/bridge/version`, anonyme), échange e-mail + mot de passe contre un jeton chiffré localement ; mot de passe mémorisé (chiffré) seulement avec « Se souvenir de moi » **et** une fois accepté ; jeton refusé au lancement → nouveau jeton avec les identifiants mémorisés, sinon demande à l'écran ; mot de passe refusé → identifiants effacés ; reconnexion automatique sans fin (0, 2, 5, 10 s puis toutes les 30 s), `Hello` renvoyé à chaque reconnexion ; « remplacé par un autre pont » affiché
- [x] Modules : ajout / modification / suppression (presets de `LlmPresets` sauf Server Test Model), **Détecter** (Claude Code qui répond, modèles chargés dans LM Studio, modèles d'Ollama) ; chaque module est testé après la connexion et son état (prêt / problème) envoyé au serveur (`UpdateModules`) et affiché
- [x] Configuration locale dans le dossier de l'utilisateur ; clés API chiffrées comme les identifiants ; adresses et clés ne quittent jamais la machine
- [x] Exécution des appels avec les providers de `Rpg.AI` (streaming relayé par `StreamChunk`) ; jamais d'affichage ni de trace des prompts
- [x] Publication : `publishBridge.bat [plateformes]` → exécutable autonome en un fichier par plateforme dans `publish/bridge/<rid>` (win-x64, linux-x64, osx-x64, osx-arm64) ; le serveur indique la version de protocole minimale (`GET /api/bridge/version`, refus clair au `Hello`). Le téléchargement depuis la page web vient avec S6
- [x] Tests (`tests/Rpg.Bridge.Tests`) : le vrai `BridgeClient` contre un serveur de test — connexion, secrets chiffrés, partie jouée par le pont, erreurs du modèle, modules à chaud, jeton révoqué avec et sans « Se souvenir de moi », mauvais mot de passe, serveur injoignable
- [ ] Plus tard : outils du monde (MCP) pour Claude Code via le pont, ce qui suppose le serveur MCP en HTTP sur le serveur (phase 7)

### S5 — Application `oracle-server` (Avalonia) (fait le 2026-11-08)
- [x] Les commandes `Rpg.Server db|invite|accounts|attach-saves` (S1, S2) sont **gardées pour le développement et les scripts** (`dotnet run --project src/Rpg.Server -- db migrate`) ; en exploitation, ORACLE Server fait la même chose dans sa fenêtre et `updateLaunch.bat` ne les appelle plus
- [x] `updateLaunch.bat` réduit à : arrêt d'ORACLE Server et du serveur en cours, `git pull --ff-only`, compilation d'ORACLE Server dans `publish\manager` (son propre dossier), lancement (`--port N` facultatif, gardé dans ses réglages). Les données restent où elles étaient (`publish\data\oracle.db`, réglages LLM et admin, `saves\`) ; le serveur est désormais publié dans `publish\server` (`.gitattributes` : fichiers `.bat` en CRLF)
- [x] **Base de données** (`DatabaseMaintenance` dans `Rpg.Server.Data`) : vérification à chaque ouverture (fichier présent et lisible, migrations en retard, `PRAGMA integrity_check`) ; base absente → bouton « Créer la base » ; migrations en retard → « Mettre à jour » avec une **copie datée** avant (`backups/oracle-AAAA-MM-JJ-HHMMSS.db`, API de sauvegarde SQLite, sûre serveur en marche) ; copie à la demande. L'emplacement se change dans l'onglet Serveur
- [x] **Comptes** (`AccountList`) : comptes et invitations en attente (e-mail, état invité / invitation expirée / actif / désactivé, création, dernière connexion, pont connecté avec sa machine et son nombre de modèles) ; **invitation** par e-mail seul → lien `…/invite#code` à copier (adresse publique réglable), renvoi (annule l'ancienne), annulation ; désactivation / réactivation ; révocation des jetons du pont ; rattachement des anciennes sauvegardes à un compte ; **suppression** confirmée (`AccountService.DeleteAccount` : compte, jetons, choix de modèles, invitations ; `AccountSaves.DeleteAccount` : parties, personnages, contenus)
- [x] **Server Test Model** : le formulaire partagé `ModelConfigView` (URL de LM Studio, modèle facultatif, bouton « Tester » avec les étapes) et « Proposer aux joueurs » ; enregistré en base (`ServerSettingsService`), relu par le serveur à chaque appel : désactivé → retiré des presets et refusé avec un message clair, sans redémarrage
- [x] **Serveur** : port, adresse publique, dossiers (sauvegardes, base) ; **publication** Release de `Rpg.Server` quand le commit a changé depuis la dernière publication (mémorisé) ou à la demande, avec son journal ; lancement automatique à l'ouverture si la base est prête ; démarrer / arrêter / redémarrer en processus enfant (arrêté à la fermeture de la fenêtre), journal affiché ; état (en marche, adresse, pages de jeu ouvertes, ponts connectés) via `GET /api/manager/status` (machine du serveur + en-tête `X-Oracle-Manager` = clé gardée en base ; ailleurs 404) ; règle de pare-feu (commande affichée, ou créée avec l'élévation des droits sous Windows)
- [x] Essai réel : avec des réglages isolés (`ORACLE_SERVER_SETTINGS`), ORACLE Server a publié le serveur, l'a démarré (santé OK en 40 s) puis l'a arrêté à la fermeture. Tests : `ServerManagementTests` (base, copie, fichier abîmé, suppression de compte, Server Test Model désactivé à chaud, route d'état et sa clé), `tests/Rpg.ServerManager.Tests` (liste des comptes, emplacements, ligne de commande du serveur)
- [ ] Plus tard : suppression du compte par le joueur depuis la page web (demande confirmée par mot de passe), envoi des invitations par e-mail (SMTP), ORACLE Server sur macOS / Linux (publication et lancement testés sous Windows seulement)

### S6 — Page web : modèles du joueur (fait le 2026-11-08)
- [x] Le panneau des réglages LLM disparaît de `/tools` (`LlmSettingsPanel` supprimé) ; à la place `ModelsPanel` : état du pont du compte (machine), ses modules (prêt / problème) et Server Test Model s'il est proposé et chargé, choix d'un modèle par rôle (MJ, résumés, auteur ; « par défaut » / « comme le MJ »), téléchargements du pont publiés (`GET /api/bridge/downloads`, `GET /downloads/bridge/{plateforme}`, compte requis ; dossier `BridgeDownloads`, sinon `publish\bridge` à côté du serveur publié) et instructions d'installation. API : `GET /api/models` → `ModelsDto`, `POST /api/models/choice`
- [x] Bandeau dans `MainLayout` quand aucun modèle n'est disponible (`ModelsDto.Available` : ni pont avec un module, ni Server Test Model chargé) : explication et lien « Installer le pont » ; mis à jour en direct : le serveur envoie « ModelsChanged » sur le hub de jeu aux pages du compte quand son pont se connecte, se déconnecte ou change ses modules (`AccountUserIdProvider`, `BridgeRegistry.Changed`)
- [x] `LlmStatusService` remplacé par `ModelsService` (plus de vérification de réglages côté serveur) ; page Présentation réécrite autour du pont
- [x] Modèles par compte : choix, sinon premier module prêt du pont, sinon Server Test Model s'il est proposé ; **plus de repli sur les réglages LLM du serveur**. Les modèles sont résolus au premier appel (`DeferredProvider`) : créer ou ouvrir une partie ne demande pas de modèle ; partie lancée sans modèle → message clair (« Aucun modèle d'IA n'est disponible pour votre compte… »), aucun appel
- [x] Tests (`PlayerModelsTests`) : rien de disponible et message de la partie, modules proposés, choix par rôle, notification en direct, téléchargements avec compte

### S7 — Blindage du serveur
- [ ] Suppression des API sans usage : `GET|POST /api/llm/settings`, `POST /api/llm/ping`, `POST /api/llm/chat`, `POST /api/llm/status` (réglages non enregistrés), presets autres que Server Test Model dans `GET /api/llm/presets` ; `LlmProviderFactory` du serveur limité à Server Test Model et au pont
- [ ] Vérification qu'aucune route ne reste anonyme sauf `/api/health`, `/api/systems`, la connexion, la page d'invitation et les fichiers du client (test qui parcourt toutes les routes de l'application)
- [ ] Limitation de débit (`AddRateLimiter`) : connexion, invitation, tours de jeu, génération de contenu, par compte et par adresse
- [ ] Limites de taille : corps des requêtes, messages du hub, longueur des saisies du joueur, taille des contenus importés
- [ ] Nombre de parties, de personnages et de contenus par compte (configurable dans ORACLE Server)
- [ ] HTTPS : certificat sur Kestrel ou proxy inverse (IIS, Caddy) ; HSTS ; si un proxy est utilisé, `ForwardedHeaders` limité au proxy connu (l'administration locale refuse toujours les en-têtes transférés)
- [ ] En-têtes de sécurité (CSP adaptée à Blazor WebAssembly, `X-Content-Type-Options`, `Referrer-Policy`), pages d'erreur sans détails en Production
- [ ] Journal des connexions et des erreurs (sans contenu de partie ni secret)

### S8 — Exploitation
- [ ] Lancement automatique au démarrage de la machine (ORACLE Server dans la zone de notification, ou service Windows pour `Rpg.Server` piloté par ORACLE Server)
- [ ] Sauvegarde de la base SQLite et des dossiers de parties (copie datée avant chaque mise à jour, restauration depuis ORACLE Server)
- [ ] Dans ORACLE Server : ponts connectés, appels en cours, dernières erreurs, trace des appels au LLM (reprise de la page web `/admin`)
- [ ] Documentation de déploiement (`docs/DEPLOYMENT.md`) : prérequis (.NET 10, git, LM Studio pour Server Test Model), pare-feu, HTTPS, mise à jour, sauvegardes

## Risques

| Risque | Parade |
|---|---|
| Le prompt (secrets d'aventure compris) transite par la machine du joueur | Accepté : c'est sa partie. Le pont n'affiche rien, `ClaudeCodeProvider` ne garde aucune trace |
| Identifiants mémorisés volés sur la machine du joueur | Chiffrés par le système pour la session Windows de l'utilisateur (DPAPI) ; option désactivée par défaut ; jetons révocables dans ORACLE Server |
| Lien d'invitation intercepté | Usage unique, expiration courte, code stocké haché, renvoi possible qui annule l'ancien |
| Pont fermé ou machine en veille en plein tour | Tour annulé, sauvegarde intacte, bandeau « pont déconnecté » ; reconnexion automatique du pont |
| Un compte fait tourner Server Test Model en continu | Limitation de débit et quotas par compte (S7) ; Server Test Model désactivable dans ORACLE Server |
| Versions du pont et du serveur désynchronisées | Version de protocole annoncée, version minimale du pont publiée par le serveur |
| Base de données corrompue ou migration ratée | Copie datée avant chaque migration et chaque mise à jour, contrôle d'intégrité à l'ouverture d'ORACLE Server |
| Données de tous les joueurs exposées par une route oubliée | Test qui parcourt toutes les routes (S7) et tests d'isolement entre comptes (S2) |
