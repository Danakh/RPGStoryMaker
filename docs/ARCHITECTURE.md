# Architecture — refactorings et architectures à venir, par jalon

Ce document accompagne la [feuille de route](ROADMAP.md) : pour chaque jalon, il dit **ce qu'il faut restructurer dans l'existant** et **quelle architecture poser** avant d'écrire les fonctionnalités. Il ne décrit pas ce qui est fait (voir les `CLAUDE.md`) ni le détail fonctionnel (voir la feuille de route). Écrit le 2026-11-11, remis à jour le 2026-11-24 (jalons renumérotés comme la feuille de route) puis le 2026-12-01 (jalon 3 découpé : tester depuis GitHub, puis 3bis).

Comme la feuille de route, il ne garde que ce qui reste : un chantier terminé sort de cette page, son résultat est décrit dans le `CLAUDE.md` du projet concerné.

## 1. État des lieux

### Ce qui tient bien et ne doit pas changer

| Acquis | Pourquoi le garder |
|---|---|
| Couches `Rpg.Localization` ← `Rpg.Core` ← `Rpg.AI` ← `Rpg.Game` ← systèmes ← applications, vérifiées par `IsolationTests` | Aucun cycle, aucun système référencé depuis `src/` ; tout le plan ci-dessous s'y conforme |
| « Le moteur arbitre, le LLM raconte » : réponse JSON contrainte, actions validées sur un monde cloné, hasard par `IRandomSource` | C'est ce qui rend le jeu testable sans modèle et rejouable depuis une graine |
| Effets en données (`Grant`, `SpellEffect`, `ItemUse`), fiche = décisions + état, valeurs dérivées jamais stockées | Seule façon de tenir ≈ 340 sorts, ≈ 330 monstres, 20 niveaux |
| Contenu figé copié dans la sauvegarde, état dynamique à côté | Les parties ne cassent pas quand le contenu change |
| Vues structurées (`CharacterView`, `EncounterView`) et commandes textuelles communes au web, au CLI et au joueur automatique | Une seule voie d'entrée vers le moteur ; le mode grille et le contrôle du groupe passent par là |
| Scénarios scriptés et journal d'événements golden | Filet de sécurité de tous les refactorings ci-dessous |

### Points de tension

Mesures prises sur le code le 2026-11-24 (lignes).

| # | Constat | Mesure | Gêne pour |
|---|---|---|---|
| T1 | **`GameEngine` fait tout** : dialogue avec le MJ et corrections, filets, application des actions, aventure (scènes, récompenses, avancée forcée, enchaînement de campagne), mémoire et résumés, temps, rencontres, groupe — rangé en fichiers partiels, mais **une seule classe** et un seul état partagé | ≈ 2 900 lignes en 10 fichiers | Jalons 3bis (modèle selon le tour, commerce), 5 (oracle, événements, limites, retour arrière) : tous s'insèrent dans ce même tour |
| T3 | **Géométrie du combat dans `Fight`** : positions par créature (ligne de zones, `RangeBetween` entre deux combattants) lues et écrites directement dans `Fight` et `Combatant` | `Range` / `Advance` / `RangeBetween` dans des dizaines de fichiers du SRD | Jalon 4 (grille) |
| T4 | **« Côté du groupe » et « a une fiche »** séparés (`CombatSide.Ally`, `OnPartySide` / `IsEnemy`, `IsPlayer` = a une fiche), mais les règles lisent soit la fiche (`Stats()`), soit le bloc de stats, sans `ICreatureStats` commun | ≈ 200 usages de `IsPlayer` dans le SRD | Invocations en combat, Forme sauvage complète, monstres lanceurs de sorts (jalon 2) |
| T5 | **Aptitudes de classe écrites dans `Fight`** : un fichier par classe (`FightMonk`, `FightPaladin`…) ; le registre d'aptitudes porte les aptitudes activables (commande, boutons et tactique dérivés), mais quatre seulement ont leurs règles hors de `Fight` | `Fight*.cs` ≈ 12 000 lignes, `FightState` ≈ 160 propriétés | Jalon 2 (15 niveaux de plus) |
| T6 | **Une partie = un seul document JSON récrit en entier à chaque étape**, journal compris ; lister les parties les désérialise toutes ; l'annulation garde jusqu'à 10 copies complètes de la partie (collection `undo`) | ≈ 1 Mo par partie après une campagne | Jalons 3 (local, démo), 3bis (SQLite), 5 (embranchements) |
| T7 | **Quatre rôles de modèle** (`ModelRole` : MJ, résumeur, auteur, juge) ; `rpg play` câble encore ses modèles à la main (`--summary-model`) | — | Jalon 3bis (modèle selon le tour, image, voix) |
| T8 | **Options de partie éparpillées** : `GameEngineOptions` (application, dont `GmQuality`), configuration du serveur (`Game:SuggestActions`, `Game:Quality`), drapeaux du CLI ; rien n'est gardé par partie | — | Jalons 4 (mode tactique), 5 (séance zéro, options de campagne, mode de fer) |
| T9 | **Les effets d'un combat ne lui survivent pas** : la fiche SRD n'a qu'une horloge (`CharacterSheet.Effects`), mais tout ce qu'un combat modélise s'éteint avec lui | — | Jalon 2 (effets longs des monstres et des sorts) |
| T10 | **Quatre vocabulaires d'effets** qui disent la même chose (dégâts, JS, état, soin) : `SpellEffect`, `ItemUse`, actions des monstres, `hazard` | — | Jalon 2 (monstres, sorts et objets magiques des hauts niveaux) |
| T11 | **Catalogue dans le schéma et le prompt du MJ** : `start_combat` filtré selon le contexte (`GmContext`), mais `give_item` et le reste du catalogue non | ≈ 250 monstres aujourd'hui, ≈ 330 à terme | Jalon 2, petits modèles sous grammaire |
| T13 | **`GameHost` reste une seule classe** (personnages, contenu, parties, vues ; quatre fichiers partiels) | ≈ 570 lignes en 4 fichiers | Jalons 3 (`Rpg.Hosting` pour la démo), 3bis (journal, carte, commerce) |

### Du fichier partiel à la classe (T1, T13)

Les fichiers partiels de `GameEngine` partagent tous les champs de la classe. Chacun devient une vraie classe **quand un jalon doit s'y brancher**, pas avant : c'est ce besoin qui dit quel état lui appartient. L'extraction est rangée dans le jalon qui la déclenche (classes visées : `GmDialogue`, `IAnswerCheck`, `AnswerApplier`, `AdventureDirector`, `StoryKeeper`, `EncounterRunner`). Ne pas chercher un pipeline générique de « modules de tour » : des classes nommées suffisent. Même démarche pour `GameHost` (`.Characters`, `.Content`, `.Views`).

### Carte des dépendances entre chantiers

```
J1  scènes générées
J2  effets communs (T10), horloge après combat (T9), aptitudes hors de Fight (T5), ICreatureStats (T4) ─▶ niveaux 6 à 20
J3  Rpg.AI.Configuration ─▶ mode local du serveur + lanceur ; Rpg.Hosting + services typés de Rpg.Web ─▶ démo GitHub Pages
    version dans le build ─▶ release.yml, avis de mise à jour ; GmPrompts en sections ─▶ budget du prompt
J3b GmDialogue + IModelRouter ─▶ modèle selon le tour        SQLite (Rpg.Storage) ─▶ J5 embranchements
    PlayerKnowledge ─▶ journal, carte, MCP du monde ─▶ J5 mémoire corrigeable
J4  IBattlefield (LineField puis GridField), Rpg.Tactics ─▶ J6 donjons, régions
J5  GameOptions (T8), consignes imposées (Directive + IAnswerCheck) ─▶ oracle, événements, menaces, limites
```

## 2. Jalon 1 — Clore la v1

### Scènes générées

`AdventureScene` n'a pas de marque propre (les ids `generated-N` en tiennent lieu) ; les PNJ qu'une scène générée introduit sont créés par le MJ, pas définis dans la scène. `rpg play` passe encore l'auteur des scènes générées comme étant le MJ (voir « Modèle selon le tour » au jalon 3bis).

## 3. Jalon 2 — Contenu et niveaux 6 à 20

Aucune architecture nouvelle si les refactorings ci-dessous sont faits : c'est le test des choix des jalons précédents. Budget de complexité : avant chaque tranche, vérifier que `Fight` (hors aptitudes migrées) ne grossit plus — si une tranche demande d'y ajouter du code par classe, c'est que le registre d'aptitudes a une lacune à combler d'abord.

### Vocabulaire d'effets commun (T10)

Les actions de monstre sont déjà en données (`MonsterSaveAttackDefinition` : zone, portée, recharge, utilisations par jour, moitié des dégâts, état et JS répété, `ConditionEnd`, `Worsens`, `MonsterHitSave`, traits dans `Combat/FightMonsterTraits.cs`). Reste la famille commune : une petite famille de primitives SRD — `Damage`, `Save` (réussite / échec → effets), `ApplyCondition` (durée, JS répété, fin), `Heal`, `TemporaryHitPoints`, `Push`, `Recharge` — que référencent les effets de sort, les usages d'objet (potions et objets dont l'effet n'est qu'une primitive), les actions de monstre et `hazard`. Le neuf utilise les primitives, l'ancien migre quand on y touche.

### Horloge d'effets : ce qui survit au combat (T9)

`ActiveSpells`, `ItemEffects` et `ActiveConditions` restent les listes de ce qui est actif ; `Effects` ne porte que la durée et la fin. Un combat éteint tout ce qu'il modélise : quand un monstre ou un sort infligera un effet plus long (poison d'une heure), `AfterFight` devra le **verser** dans `Effects` (`WithLastingCondition(état, fin, minutes, source)` existe pour cela) au lieu de l'éteindre. `EffectEnd.Dawn` est lu par les repos mais rien ne le pose encore.

### Aptitudes activables : poursuivre la migration (T5)

Le registre porte les aptitudes de classe ; la commande de combat, les boutons (`UsableAbilities`, `UsableAbilitiesOn`) et la tactique automatique (`Tactic`, `TacticPhase`, `Fight.UseTacticalAbilities`) en sont dérivés. Quatre ont leurs règles écrites contre `IRulesContext` (Second souffle, Imposition des mains, Survivance, Étincelle divine) ; les autres désignent encore la méthode de `Fight` qui les exécute (`FightCheck` / `FightRun`, `EnemyCheck` / `EnemyRun`).

- **Une aptitude quitte `Fight` quand on y touche** : vraie définition (`Feature`, `Cost`, `Run`) contre `IRulesContext`, élargi seulement de ce qu'il lui faut (poser un état, déplacer, Concentration). Forme sauvage et Rage ont leur partie hors combat contre le contexte (`TimedEffect.OfAbility`), leur partie en combat reste dans `Fight` — les réunir quand le combat lira ces états depuis la fiche plutôt que depuis `Combatant`.
- **`CompanionTactics`** appelle encore Second souffle et Imposition des mains par leurs méthodes ; à brancher sur `Tactic` quand ses règles changeront.
- **Sorts `special`** : l'évaluateur de la fiche lit encore quelques ids d'effets durables (Armure du mage, Écorce, Aide) ; à passer par les gestionnaires (`SpecialSpell`) quand un effet nouveau en aura besoin.

### Stats de créature communes (T4)

`ICreatureStats` (CA, PV max, Vitesse, JS, résistances, sens, attaques, DD et bonus d'attaque des sorts — adaptateurs sur `CharacterStats` et `MonsterDefinition`) pour supprimer les branches « fiche ou bloc de stats ». Prérequis des monstres lanceurs de sorts et des invocations des hauts niveaux.

### Ciblage en données

Les sorts durables sur un allié passent par `Spellcasting.AllyEffects` et `Receive`. Avec les sorts des niveaux 4 et plus (nombre de cibles par niveau d'emplacement, cible créature quelconque), passer à un `TargetSpec` sur les effets de sort et d'aptitude (soi, allié, adversaire, créature ; nombre ; portée) ; les commandes accepteront alors une cible par numéro quel que soit le côté et `FightCommands.TrailingAlly` disparaîtra.

### Moteur de combat

- **Ordre des tours enrichi** : **écarté au jalon 2b**, et c'est assumé. Les actions légendaires (`Combat/FightLegendaryActions.cs`) sont résolues comme une Réaction ordinaire juste après le tour d'un autre combattant, sans `TurnSlot` : le SRD 5.2.1 n'a pas d'action d'antre à l'initiative 20 (l'antre ne change que le nombre d'utilisations, la Résistance légendaire et les PX), donc un créneau ne servirait rien aujourd'hui alors qu'il toucherait `_order` / `_turnIndex`, lus par des dizaines de fichiers. À reprendre le jour où un système aura de vraies actions d'antre à une initiative propre — le mode tactique du jalon 4 est le premier candidat.
- **Monstres lanceurs de sorts** : posés pour quelques effets (`MonsterDefinition.Spells`, `Fight.MonsterCastSpell`, Contresort automatique) ; par `ICreatureStats`, un monstre lancera tout `SpellDefinition` par le même chemin qu'un personnage, et Contresort deviendra une Réaction ordinaire.
- **Choix du joueur pendant une résolution** : hors combat, un jet peut attendre un choix (`GmRollResolution.Held` + `PendingChoices`). En combat, ne pas suspendre une résolution (il faudrait rendre `Fight` réentrant) : les réactions au choix (Bouclier, Esquive instinctive) deviennent des préférences sur la fiche, comme l'Inspiration héroïque.
- Moral : règle du moteur (`Fight.HasMorale`, `MoraleDc`) ; une donnée `morale` du bloc de stats seulement si des monstres doivent y déroger (sans peur, lâches).

### Fiche et contenu

- Multiclassage : un pool de dés de vie par type de dé (aujourd'hui ceux de la classe initiale) ; tout nouveau calcul « par niveau » d'une aptitude de classe passe par `ClassLevel`.
- Catalogue par contexte (T11) : le milieu du lieu dans `GmContext` ; le reste s'obtient par un outil de recherche (MCP du monde) pour les modèles qui savent s'en servir, ou par une correction qui propose les noms proches. Même principe pour les objets (`give_item`).
- Montures : une monture possédée reste un objet (galop en voyage) ; en faire une créature du groupe (un accompagnant, comme la monture d'Appel de destrier) quand une aventure en aura besoin.

### Outillage

`Pregenerated.AtLevel(n)` (choix automatiques par `AutoChoices`) pour lancer scénarios et simulations à tout niveau ; une passe du joueur automatique par tranche.

## 4. Jalon 3 — Tester depuis GitHub

Deux façons d'essayer ORACLE sans rien compiler : **chez soi** avec l'installation locale, et **dans le navigateur** avec la démo sur GitHub Pages. Elles partagent un même travail : rendre le cœur du serveur (parties, personnages, contenu, vues) indépendant d'ASP.NET et des comptes.

### ORACLE en local

Un **mode du serveur existant**, pas une seconde application de jeu.

- `Rpg.Server` en `Mode: local` : il écoute sur la boucle locale uniquement. Un schéma d'authentification `LocalAccount` connecte toute requête locale au compte unique, sans invitation. La base des comptes est créée et migrée au démarrage : en local, pas de `db migrate` à la main. `IAccountModels` → `LocalModels`, qui crée les fournisseurs directement par `LlmProviderFactory`. La décision « le serveur ne fait tourner aucun modèle » ne vaut que pour le mode public ; un test de sécurité vérifie que `LocalModels` et `LocalAccount` ne sont jamais enregistrés hors du mode local.
- Refactoring préalable : sortir `ModelSettings`, `ModelDetection` et `SecretProtector` de `Rpg.Desktop` (Avalonia) vers un projet sans interface graphique (`Rpg.AI.Configuration`), que le serveur local, le pont et ORACLE Server partagent. `ModelConfigView` reste dans `Rpg.Desktop`.
- Lanceur `oracle` (Avalonia, réutilise `Rpg.Desktop` : icône de zone de notification, réglage des modèles, mise à jour). Il héberge le serveur **dans son propre processus** (`WebApplication` construite par une méthode partagée avec le `Program` de `Rpg.Server`, pas un `dotnet publish` ni un processus enfant comme ORACLE Server), puis ouvre le navigateur. Les fichiers de `Rpg.Web` publiés sont copiés à côté de l'exécutable. Il embarque des systèmes : à ajouter à la liste des applications d'`IsolationTests`.
- Services du système derrière une interface `IPlatformServices` (démarrage automatique, pare-feu, trousseau, mémoire vidéo pour l'assistant) : même travail que le portage macOS / Linux d'ORACLE Server et du pont.
- Assistant de premier lancement : la page Outils du mode local lit la détection (`ModelDetection`) et une table de recommandations **en données** (tranche de mémoire vidéo → modèles conseillés, commande `ollama pull`, lien LM Studio ; mise à jour à chaque banc), pas codée dans les pages. La mémoire vidéo est détectée au mieux par `IPlatformServices`, sinon le joueur choisit sa tranche.

### Paquets, versions, retours

- **Version** : `Directory.Build.props` porte `Version` (`0.0.0-dev` par défaut), que le workflow remplace par le tag (`-p:Version=`). `/api/health` la rend ; le pont l'envoie dans `Hello` (à côté de la version du protocole).
- **`release.yml`** : une matrice d'exécuteurs (`windows-latest`, `ubuntu-latest`, `macos-latest` pour les deux architectures macOS), un `dotnet publish` autonome par application et plateforme, un zip par paquet, `gh release create`. Le pont et le lanceur ne sont jamais publiés dans un même dossier (ils partagent les binaires des bibliothèques, comme le remarque déjà `ServerProcess`). Les tests de `ci.yml` passent avant toute publication.
- **Avis de mise à jour** : `UpdateCheck` (dans `Rpg.AI.Configuration` ou un petit projet commun) lit `api.github.com/repos/<dépôt>/releases/latest` sans authentification, au plus une fois par jour (limite de 60 appels par heure et par adresse), résultat gardé en cache, désactivable. Le dépôt est un réglage de l'application, jamais codé dans les bibliothèques.
- **Export de diagnostic** : endpoint du mode local seulement (même filtre que `/api/admin`), qui assemble un zip (journal du serveur, trace des appels au modèle de la partie si elle est active, sauvegarde de la partie, versions, modèle employé). Il ne contient ni clé ni URL de module : le zip passe par le même filtre que ce que le pont ne transmet jamais. Le joueur l'ouvre avant de le joindre à une issue.

### Démo en ligne (GitHub Pages)

GitHub Pages ne sert que des fichiers statiques : **le moteur doit tourner dans le navigateur** (Blazor WebAssembly), sans serveur, sans compte et sans modèle.

- **MJ sans modèle** : `WalkthroughGameMaster` existe déjà. Il parcourt n'importe quelle aventure écrite (tests prévus, combats prévus, récompenses, sortie), il est déterministe et ses suggestions nomment l'étape suivante. Ses narrations sont des textes de remplacement : la démo joue une **aventure courte écrite pour elle**, dont le contenu porte des narrations par étape dans les deux langues (champ facultatif des scènes, lu par le walkthrough quand il existe, ignoré par les vrais MJ). Le texte libre du joueur ne change pas ce que fait le walkthrough : la page le dit et met en avant les suggestions et les commandes du moteur.
- **Refactoring 1 — l'hébergement sort de `Rpg.Server`** : `GameHost` (et `.Characters`, `.Content`, `.Views`) et `ContentViews` vont dans un projet générique sans ASP.NET (`Rpg.Hosting` : `Rpg.Game` + `Rpg.Contracts`). Ce qui vient des comptes (`AccountSaves`, quotas de `Rpg.Server.Data`) entre par une interface (`IPlayerSpace` : stockage du joueur, quotas). C'est le découpage de `GameHost` (T13) fait plus tôt, par domaine. `Rpg.Server` ne garde que les endpoints, le hub, les comptes et le pont.
- **Refactoring 2 — le client web ne sait plus qu'il parle HTTP** : aujourd'hui les pages appellent `ApiClient` avec des URL (≈ 60 appels) et `Play.razor` / `ModelsService` ouvrent des `HubConnection`. Introduire des services typés par domaine (`IGamesApi`, `ICharactersApi`, `ILibraryApi`, `IGlossaryApi`…), un `IGameStream` pour les événements d'un tour (narration en streaming, sorties, mises à jour de rencontre) et `IBackendFeatures` (comptes, pont, modèles, administration, génération de contenu : présents ou non). Deux implémentations : HTTP + SignalR (le serveur), et en mémoire (la démo, qui appelle `Rpg.Hosting` et branche un `IGameObserver` à la place du hub). À migrer domaine par domaine, sous les tests existants.
- **Projets** : `Rpg.Web` devient une bibliothèque de composants Razor (pages, composants, services, sans système), hébergée par deux applications WebAssembly. `Rpg.Web.Client` est celle du serveur, celle d'aujourd'hui. `Rpg.Web.Demo` référence `Rpg.Hosting` et les systèmes ; c'est une application, à ajouter à la liste d'`IsolationTests`. Les pages masquent ce que `IBackendFeatures` n'offre pas (connexion, pont, modèles, administration, génération par le modèle auteur).
- **Stockage** : `IDocumentStore` est synchrone. IndexedDB ne l'est pas, localStorage l'est (`IJSInProcessRuntime`) mais plafonne à ≈ 5 Mo. Retenu : un magasin en mémoire chargé au démarrage et recopié dans IndexedDB après chaque écriture (sans attendre), avec un export / import de la partie en fichier. Une partie de démo reste petite ; le contenu du système est dans les ressources embarquées, rien à stocker.
- **Contraintes de WebAssembly** : un seul fil d'exécution (le moteur est déjà asynchrone ; la simulation d'équilibre reste au CLI). Le découpage du code (trimming) casse `System.Text.Json` par réflexion : garder nos assemblies entières (`TrimmerRootAssembly`) ou passer aux générateurs de sources, à mesurer. La taille du téléchargement est à mesurer dès le premier essai : ressources embarquées du SRD, DLL du moteur. Chargement paresseux des assemblies si besoin. Aucun `Process`, `File` ni socket dans le chemin de la démo : un test de la démo le vérifie en exécutant une partie walkthrough par `Rpg.Hosting`, hors navigateur.
- **Hébergement** : workflow `pages.yml` (`actions/deploy-pages`) sur un tag, ou sur `main` si la démo doit suivre le développement. `<base href>` réécrit pour `/<dépôt>/`, `404.html` = copie d'`index.html` pour les liens profonds (`play/srd-5.2.1/…`), `.nojekyll`. Pas d'en-têtes de sécurité sur Pages : CSP en balise `<meta>`.
- **Modèle du visiteur (étape 2)** : `OpenAiCompatibleProvider` passe par `HttpClient`, qui fonctionne dans le navigateur ; le streaming demande `SetBrowserResponseStreamingEnabled` sur la requête. Cibles : OpenRouter (clé du visiteur, gardée dans le navigateur, jamais ailleurs) et Ollama / LM Studio sur la machine du visiteur, qui doivent autoriser l'origine de la page (`OLLAMA_ORIGINS`, réglage CORS de LM Studio). Claude Code et Codex sont impossibles dans le navigateur (processus locaux). `IBackendFeatures` dit alors « modèle du navigateur ».

### Modèles locaux : budget de taille du prompt

Rien n'est posé : le prompt du MJ n'a aucune limite (jusqu'à ≈ 116 000 caractères en fin de campagne, au-delà des 24k de contexte d'un modèle local que LM Studio tronque alors sans erreur). Il faut connaître le contexte du modèle (réglage du préréglage ou du module du pont), construire le prompt en sections nommées et ordonnées par utilité pour couper les moins utiles en premier, et comparer `usage.prompt_tokens` à ce qui a été envoyé pour repérer une troncature. Le banc et le rapport du joueur automatique comptent les sections coupées.

## 5. Jalon 3bis — Application complète

### Persistance SQLite (T6)

Stockage **documentaire** : la sauvegarde reste un document JSON (sa forme change à chaque jalon), SQLite apporte l'index, la transaction et l'ajout incrémental.

- Nouveau projet générique `Rpg.Storage` (`Microsoft.Data.Sqlite`, pas d'EF : peu de tables, pas de modèle objet), implémentation `SqliteDocumentStore` de `IDocumentStore`. `Rpg.Server.Data` garde les comptes.
- **En-tête léger** : `IDocumentStore.List` ne rend que l'id et la date, `GameHost.List` et `rpg play list` désérialisent chaque partie. L'en-tête (titre, personnage, aventure, tour) entre au contrat avec la colonne `header`. `GameHost.Store(systemId)` est le seul endroit du serveur qui choisit le stockage.
- Base **distincte** de celle des comptes (`saves.db` à côté d'`oracle.db`) : sauvegardes et restaurations indépendantes, et la même base sert au CLI et à l'installation locale sans notion de compte obligatoire.

| Table | Contenu |
|---|---|
| `documents(space, collection, id, title, updated, header, json)` | parties (état sans journal), personnages, mondes, campagnes, aventures |
| `game_events(space, game, seq, turn, json)` | journal en ajout seul — sort du document de la partie |
| `game_snapshots(space, game, turn, json)` | points d'annulation (aujourd'hui la collection `undo`, copies complètes) et embranchements (jalon 5) |
| `assets(space, game, id, kind, bytes)` | images et sons générés |
| `usage(space, game, day, role, prompt_tokens, completion_tokens)` | suivi des jetons et du coût |

- `GameSession.Log` reste une liste en mémoire pendant un tour (le moteur la relit à une dizaine d'endroits) ; le dépôt ne **récrit** que l'état et **ajoute** les événements nouveaux. L'écriture d'une étape passe de ≈ 1 Mo à quelques Ko.
- Le format fichier reste un format d'**échange** : `rpg saves export|import`, export d'une partie, tests. Migration : outil qui parcourt l'arborescence par compte et remplit la base, les fichiers renommés et gardés.

### MCP

- Serveur MCP de création en HTTP : les outils de `Rpg.Mcp` sont déjà indépendants du transport ; `MapMcp` dans `Rpg.Server` sous une politique à jeton (même mécanisme que les jetons de pont, type « mcp »), `ContentTools` construit sur le `IDocumentStore` du compte. Route à ajouter exprès au test `NoRoute_IsAnonymous_ButThePublicOnes`.
- Outils du monde par le pont : le pont lance `claude` chez le joueur, la sauvegarde est sur le serveur. Le pont fournit donc un **relais MCP local** (`oracle-bridge mcp-world`, stdio) qui transmet les requêtes au serveur par le hub (`WorldQuery`) ; `BridgeCallDto` porte « outils du monde demandés », le pont y substitue sa propre commande. Version du protocole à incrémenter.

### Vues du joueur : journal et carte

- `PlayerKnowledge` (cœur) : **le** filtre de ce que le joueur sait (PNJ rencontrés, lieux connus, faits non secrets, résumés). Aujourd'hui c'est « contexte null » dans `GmPrompts.DescribeWorld`, et `CampaignGlossary.Of` pour les lieux et PNJ connus (sans secret, factions ni liens) ; l'extraire en classe, utilisée par le journal, les outils MCP du monde, la mémoire corrigeable (jalon 5) et l'export d'une partie. Un test vérifie qu'aucun secret ni objet caché n'en sort.
- `PlayerViews` (serveur, à côté de `ContentViews`) : `JournalDto`, `MapDto` (nœuds = lieux connus, arêtes = liens avec leur durée, emboîtement) ; disposition calculée côté client, avec `SettingLocation.MapPosition` facultatif dans le contenu. C'est le moment de découper `GameHost` (T13).

### Commerce

Les prix sont au système, la boutique est au monde.
- Générique : `SettingNpc.Shop` / `Npc.Shop` (stock par référence d'objet, bourse), `ShopView` pour le web.
- Système : actions `buy_item` / `sell_item` validées (objet au catalogue, prix, fonds, stock), `IGameRules.PriceOf`. Le marchandage est un test ordinaire qui modifie le prix. `give_item` + `take_money` à la main deviennent un filet (« passe par `buy_item` »).
- Refactoring (T1) : `GameEngine.Answer` devient `AnswerApplier` ; découper d'abord `GmStepAsync` en étapes nommées.

### Image et son

- Ce ne sont pas des `ILlmProvider` : `IImageProvider`, `ISpeechProvider`, `ITranscriptionProvider` dans `Rpg.AI`, rôles `ModelRole` correspondants.
- Protocole du pont : capacités par module (`chat`, `image`, `tts`, `stt`), nouveaux appels ; version incrémentée.
- Les fichiers vont dans `assets` (jamais dans le JSON de la partie), référencés par id depuis `Npc.ImageId` / `Location.ImageId`.
- Génération **après** le tour, sans le bloquer : file de tâches par partie (`IBackgroundTasks`), événement de hub `AssetReady`. Un échec ne casse jamais un tour.

### Modèle selon le tour, budget (T7)

- Refactoring (T1) : `GameEngine.Dialogue` devient `GmDialogue` (prompt, schéma, boucle de correction, streaming).
- `IModelRouter.Choose(TurnKind)` consulté par `GmDialogue` ; `TurnKind` calculé par le moteur (ouverture, début de scène, conclusion, combat narré, tour simple). Réglage par compte : un module par niveau, repli sur le MJ.
- Le CLI construit un `IModelSet` depuis ses options (comme le banc) au lieu de la surcharge `GameEngine(session, rules, gm, summarizer)` ; l'auteur des scènes générées y devient un rôle à part.
- `LlmUsage` existe déjà dans les réponses : le cumuler dans `usage` ; budgets vérifiés par `GameHost` avec les quotas existants.

### Web

Accessibilité, mobile et PWA ne touchent que `Rpg.Web` : conventions de composants (rôles ARIA, zone `aria-live` pour la narration en streaming), panneaux repliables de `Play.razor`. Le service worker ne met en cache que la coquille, jamais `/api` ; la CSP reçoit `worker-src 'self'`. `Play.razor` (≈ 600 lignes) est à découper en composants avant d'y ajouter journal, carte et grille.

### Second système de règles (plus tard)

`TravelEncounters` (SRD) tient les tables de rencontres en route et l'ajustement au budget du groupe. Avant un second système, remonter dans le cœur la boucle « un tirage par tranche d'étape » et ne laisser au système que l'interprétation d'une ligne.

## 6. Jalon 4 — Mode tactique sur grille

La feuille de route en fixe les étapes ; voici comment elles s'accrochent au reste.

### Champ de bataille abstrait (T3) — avant tout le reste

Les positions par créature existent à l'échelle des zones : une ligne de zones vue du héros (toujours en 0), les adversaires à leur `Range`, les membres du côté du groupe à leur `Combatant.Advance` ; toute distance passe par `Fight.RangeBetween` / `RangeOf`, les mouvements par `Approach` (le héros mène, le groupe suit), `Step` (chacun pour soi), `Rejoin`, `GatherParty`, `PushAway`. Sortir cette géométrie de `Fight` derrière une interface, la ligne de zones devenant la première implémentation (`LineField`, comportement actuel à l'identique) et la grille la seconde (`GridField`).

```csharp
public interface IBattlefield
{
    int Distance(Combatant a, Combatant b);                    // en pieds
    bool InReach(Combatant attacker, Combatant target, int reach);
    IReadOnlyList<Combatant> InArea(AreaShape shape, Combatant origin, Combatant? target);
    Cover CoverBetween(Combatant attacker, Combatant target);
    LightLevel LightAt(Combatant c);
    MoveResult Move(Combatant mover, MoveIntent intent, int feet);   // vers / à l'écart de / jusqu'à
    IEnumerable<Combatant> LeavesReachOf(Combatant mover, MoveIntent intent);   // attaques d'Opportunité
    JsonElement Save();
}
```

`FightState.Field` sera polymorphe (`"kind"`) ; un combat en cours garde son champ (un combat ne change pas de mode). L'allonge de 3 m et plusieurs mêlées distinctes dans une même zone n'ont de sens qu'à cette échelle. Les alliés, qui ne subissent aujourd'hui ni les zones ni les sorts des monstres (cibles : les personnages du groupe), les subissent par `InArea`.

### Étapes

- **`src/Rpg.Tactics`** (4.1) : projet générique qui ne dépend que de `Rpg.Core` et `Rpg.Localization`. Topologie abstraite dès le départ (`IGridTopology` : cases carrées, puis hexagones pour le jalon 6) ; `TacticalMap`, occupation, chemins (A* avec coût fourni), ligne de vue, gabarits. Ajouté aux tests d'isolement.
- **Contrat du système** : `IGridRules` (coût d'entrée d'une case, espace occupé selon la taille, traversée, abri d'un occupant) passé aux algorithmes ; implémenté dans le SRD.
- **Branchement sur le combat** : `GridField : IBattlefield`. Attaques, sorts, états, aptitudes ne voient que l'interface ; les zones d'effet passent par `InArea` avec les gabarits de `Rpg.Tactics`. Si une règle du mode grille demande de modifier `Fight` ailleurs que dans le champ de bataille, l'interface est à compléter plutôt qu'à contourner.
- **Contenu** (4.2) : `TacticalMapDefinition` dans `Rpg.Game/Settings`, porté par `SettingLocation.Map` et `AdventureEncounter.Map` ; passe par l'import, le schéma d'auteur et l'éditeur comme le reste.
- **Vues** : `EncounterView.Map` (`TacticalMapView` : cases, jetons, cases atteignables, visibles, gabarit en aperçu) → `EncounterDto.Map` ; l'événement de hub `EncounterUpdated` suffit. Les commandes restent du texte (`move e5`) : CLI, web et joueur automatique gardent la même voie.
- **Contrôle du groupe** (4.5) : `Combatant.Control` (`Player`, `Tactics`) et les fiches par membre (`PartySheetsPanel`) ; la délégation d'un compagnon est une option de partie (`GameOptions`).
- **Moteur de partie** (4.6) : `GameEngine.Encounters` devient `EncounterRunner` (T1). Le mode de la partie est la première option gardée par partie : c'est le moment d'introduire `GameOptions` (T8, détail au jalon 5).

## 7. Jalon 5 — Outils du jeu solo

### Options de partie (T8)

`GameSession.Options` : un objet `GameOptions` typé (ton, lignes et voiles, létalité, difficulté, rythme, mode de fer, combat tactique, délégation des compagnons, options de campagne, qualité du MJ) choisi à la création, modifiable en jeu, journalisé quand il change. `GameEngineOptions` ne garde que ce qui relève de l'application (jetons, températures, outils). Les réglages propres au système (létalité → règle de mort, difficulté → budget de rencontre) sont lus par `IGameRules` / `IPartyRules`, qui reçoivent les options.

### Consignes imposées au MJ

L'oracle, les événements aléatoires, les étapes de menace, la « carte X » et les intentions restantes ont la même forme : **le moteur a décidé quelque chose, le MJ doit raconter avec**. Un seul mécanisme au lieu de retouches de `GmPrompts` par fonctionnalité :

- `GameSession.Directives` : liste de `Directive { Kind, Text, Until (prochaine réponse / fin de scène), Check? }`, rendue dans le rappel de fin de prompt par `GmDialogue` (jalon 3bis), retirée une fois servie.
- Filets derrière une interface publique `IAnswerCheck` (T1 : `GameEngine.Checks`, aujourd'hui des enregistrements privés ; le banc les compte déjà par nom, `GmAnswerRejected.AllNets`) ; y ranger `MissedRewards`, qui a sa propre règle (une fois par entrée, à toute tentative). Un filet optionnel par consigne. Pour ce qui ne se vérifie pas par règles (la narration contredit-elle l'oracle ? un sujet interdit est-il abordé ?), un appel court au rôle `Judge`, activable par option — jamais de liste de mots comme seule garde.

### Oracle, événements, menaces

- Oracle : entrée du moteur `AskOracleAsync(question, probabilité)` ; tirage par `IRandomSource` ; réponse = consigne + fait du monde ; événement `OracleAnswered`.
- Événements aléatoires et facteur de tension : `RandomTable` (`Rpg.Core/Tables`), état dans `StoryState` (`Tension`), tirage aux points fixes du tour (début de scène, double de l'oracle).
- Menaces : `GameEngine.Story` devient `StoryKeeper` (T1 ; `PassTime` reste le point de passage unique du temps). `WorldState.Threats` (`Threat` : faction, étapes, progression, vitesse), avancées par `StoryKeeper.PassTime` et par les échecs ; une étape franchie = fait + consigne. Réputation : `Faction.Reputation`, action générique bornée `faction_reputation`, lue pour l'attitude de départ des PNJ de la faction. Contenu : `SettingFaction.Goals`.

### Retour arrière et embranchements

- L'annulation existe (`GameRepository.Undo`, copies complètes avant chaque tour, 10 au plus) ; avec SQLite (jalon 3bis) elles passent dans `game_snapshots`.
- Régénérer une narration = rejouer le dernier appel en « narration seule » (`GmResponse.NarrationSchema` existe) avec les mêmes actions appliquées ; embranchement = nouvelle partie créée depuis un instantané (`ParentGame`, `ParentTurn`).
- Mode de fer : aucune écriture d'instantané.

### Mémoire corrigeable

Lecture par `PlayerKnowledge` (jalon 3bis) étendue à ce que le MJ sait de la partie (résumés, chronique) ; écriture par des commandes du moteur (`CorrectFact`, `RemoveNote`, `RewriteSummary`) journalisées (`MemoryCorrected`) ; une correction est montrée au MJ comme vérité (marque dans `Fact`).

### Options de campagne

- Refactoring (T1) : `GameEngine.Adventure` (avec `.Scenes` et `.Progress`) devient `AdventureDirector`.
- Isekai : pur contenu de prompt et de création (consigne du MJ, ouverture, consigne des auteurs) — une `CampaignOption` du cœur, sans code système.
- Contenu adulte : la vérification se fait **en un point** (`AdultGate`, serveur) à la création de la partie et à chaque tour : réglage du serveur, drapeau du compte (`Rpg.Server.Data`), module du pont déclaré compatible (`BridgeModuleDto`, protocole), jamais Server Test Model. Contenu marqué `Adult` filtré par `SettingLibrary` et par l'export. Les interdits absolus sont dans le prompt de base du moteur, hors de toute option, avec leur filet.

## 8. Jalon 6 — Exploration structurée

Réutilise `Rpg.Tactics` (jalon 4) et le monde existant plutôt que d'ajouter un troisième modèle d'espace.

- Donjon : chaque salle est une **région nommée du plan** et un **`Location` enfant** du lieu — visité, objets, lumière, faits, PNJ fonctionnent déjà. Refactoring : `LocationLink` gagne un état (`ouverte / fermée / verrouillée / coincée`, secrète) ; `travel` et `Route` le respectent.
- Tour d'exploration de 10 minutes = `PassTime` ; sources de lumière par `TimedEffect` ; rencontres errantes par `RandomTable` et horloges (jalon 5).
- Région : `IGridTopology` hexagonale (4.1), terrain par case → allure (`TravelPace`) et milieu des rencontres ; un lieu découvert est un `create_location` fait par le moteur.

## 9. Invariants à garder dans tous les jalons

1. `src/` ne connaît aucun système ; tout nouveau projet générique entre dans `IsolationTests`.
2. Le MJ ne calcule rien : toute nouveauté qui change l'état est une action validée ou une décision du moteur.
3. Tout hasard passe par `IRandomSource`, y compris oracle, tables, événements, placement sur la grille.
4. Une seule voie d'entrée pour le joueur : commandes textuelles et vues structurées, identiques pour le web, le CLI et le joueur automatique.
5. Le contenu décrit, le code interprète : aptitudes, effets, monstres, objets en données ; du code par élément seulement quand les primitives ne suffisent pas, et alors derrière un id enregistré.
6. Tout changement de forme d'une sauvegarde incrémente `GameSession.Format` (ou `SheetVersion`) et ajoute une sauvegarde de test de l'ancien format.
7. Ce que le joueur voit passe par `PlayerKnowledge` ; ce que le MJ voit passe par `GmPrompts` : aucun secret ne prend un autre chemin.
8. Les refactorings se font sous tests golden inchangés, séparés des changements de comportement (commits distincts).

## 10. Décisions validées (2026-11-11) encore à appliquer

| # | Décision | Choix retenu | Alternative écartée |
|---|---|---|---|
| D3 | Registre d'aptitudes | Migration progressive, deux contextes (combat, hors combat) | Continuer dans `Fight` et migrer d'un bloc avant les niveaux 6 à 20 |
| D4 | SQLite (jalon 3bis) | Documents JSON + tables d'index, journal en ajout seul, base séparée des comptes | Modèle relationnel du monde |
| D5 | Local (jalon 3) | Mode de `Rpg.Server` + lanceur | Application de bureau complète (Blazor Hybrid) |
| D6 | Démo en ligne (jalon 3, 2026-12-01) | GitHub Pages : moteur dans le navigateur, MJ sans modèle (`WalkthroughGameMaster`) | Serveur de démo hébergé (coût, modèle à fournir, abus) ; vidéo seule |
| D7 | Paquets (jalon 3, 2026-12-01) | Zips portables attachés aux GitHub Releases ; installateur et signature plus tard | Pont livré avec le serveur local (deux processus, jeton à échanger : en local, le serveur exécute les modèles lui-même) |
