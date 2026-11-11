# Serveur public, comptes et pont ORACLE

Un serveur ORACLE accessible à distance, où chaque joueur a un compte et apporte son propre modèle par le **pont ORACLE** (`oracle-bridge`), une petite application installée sur sa machine. Côté serveur, l'application **ORACLE Server** (`oracle-server`) gère la base de données, les comptes, Server Test Model, la publication et le lancement du serveur ; `updateLaunch.bat` se contente de mettre le dépôt à jour et de lancer ORACLE Server.

Le CLI n'est pas concerné : il garde tous les fournisseurs en local (LM Studio, Ollama, Claude Code, Anthropic…), sans compte.

Mise en place : [DEPLOYMENT.md](DEPLOYMENT.md). Réalisé en phases S0 à S8 le 2026-11-08 (détail dans l'historique git de `docs/SERVER_ROADMAP.md`) ; ce qui reste est dans [ROADMAP.md](ROADMAP.md), jalon 6.

## Décisions (validées le 2026-11-08)

1. **Aucun modèle ne tourne sur le serveur, sauf « Server Test Model »** (le modèle chargé dans le LM Studio de la machine du serveur, `ServerTestModelProvider`). Le serveur n'exécute plus jamais `claude`, n'appelle plus d'URL donnée par un utilisateur et ne stocke plus aucune clé API d'utilisateur. Les fournisseurs `OpenAiCompatible`, `Anthropic` et `ClaudeCode` restent dans `Rpg.AI`, mais seuls le CLI et le pont les utilisent.
2. **Le pont se connecte au serveur, jamais l'inverse.** Le pont ouvre une connexion SignalR sortante vers le hub `/hubs/bridge`, et le serveur lui envoie les appels de modèle (client results SignalR). On évite ainsi la redirection de port chez le joueur, le CORS, l'accès au réseau local depuis une page HTTPS et l'onglet à garder ouvert. Le navigateur ne relaie rien.
3. **Applications à fenêtre en Avalonia** (Windows, macOS et Linux avec le même code C#) : le pont chez le joueur et ORACLE Server sur la machine du serveur. Elles partagent une bibliothèque de composants (`Rpg.Desktop`), notamment la configuration d'un modèle.
4. **Le pont déclare des modules.** Un module est un modèle utilisable, configuré dans le pont : Claude Code, Codex (abonnement ChatGPT), LM Studio, Ollama, llama.cpp, API Anthropic, OpenAI-compatible (OpenAI, OpenRouter…). La page web ne propose plus que **Server Test Model** (s'il est chargé) et **les modules déclarés par le pont du compte**. Le joueur choisit un module pour chaque rôle (MJ, résumés, auteur).
5. **Toute la configuration des modèles et ses instructions passent dans le pont.** Cela comprend les presets, la détection (Claude Code installé ? LM Studio lancé ? modèle chargé ?), le test de connexion et les étapes de résolution par serveur (les `Steps` actuels de `LlmStatus`). **Les clés API et les URL locales restent sur la machine du joueur** : elles ne transitent jamais par le serveur.
6. **Connexion du pont** : le joueur saisit son e-mail et son mot de passe, que le pont échange contre un **jeton de pont** révocable. Une option **« Se souvenir de moi »** garde l'e-mail et le mot de passe **chiffrés sur la machine du joueur** (DPAPI sous Windows, trousseau du système ailleurs ; rien n'est envoyé ailleurs qu'au serveur à la connexion). Au lancement suivant, le pont se reconnecte seul avec le jeton, ou avec les identifiants mémorisés si le jeton a été révoqué ou a expiré. Sans l'option, seul le jeton est gardé pour la session.
7. **Comptes créés uniquement par l'administrateur, sur invitation.** L'administrateur saisit seulement l'e-mail du joueur. Une invitation (lien à usage unique, avec une date d'expiration) est créée, et le joueur choisit lui-même son mot de passe en ouvrant le lien. L'identifiant du compte est l'e-mail. Il n'y a pas d'inscription libre. Les comptes sont supprimés à la main par l'administrateur, à la demande du joueur ; la suppression depuis la page web viendra plus tard.
8. **Comptes joueurs dans une base SQLite** (EF Core, fichier unique à côté du serveur, partagé par `Rpg.Server` et ORACLE Server). Les parties, personnages et contenus du joueur deviennent propres à chaque compte. Les sauvegardes restent en fichiers JSON dans un dossier par compte, et leur migration vers SQLite reste une étape à part (voir [ROADMAP.md](ROADMAP.md), jalon 6).
9. **Le serveur est blindé.** Toute API qui n'a plus d'usage est supprimée (pas seulement masquée), toute API restante exige un compte et ne touche qu'aux données de ce compte, et l'administration (comptes, base, Server Test Model) passe dans ORACLE Server, sur la machine du serveur.


## Architecture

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
- **Modèles par compte** (`IAccountModels.For(compte)` → `IModelSet` de `Rpg.AI`, un fournisseur par rôle) : les modèles d'une partie sont ceux du compte propriétaire (module du pont par rôle, ou Server Test Model). `LlmSettingsStore` disparaît du serveur : la configuration de Server Test Model est dans la base, écrite par ORACLE Server.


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
