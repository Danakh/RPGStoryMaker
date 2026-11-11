# Architecture — refactorings et architectures à venir, par jalon

Ce document accompagne la [feuille de route](ROADMAP.md) : pour chaque jalon, il dit **ce qu'il faut restructurer dans l'existant** et **quelle architecture poser** avant d'écrire les fonctionnalités. Il ne décrit pas ce qui est fait (voir `CLAUDE.md`) ni le détail fonctionnel (voir la feuille de route). Écrit le 2026-11-11 d'après le code du commit `3d6b823`.

Comme la feuille de route, il ne garde que ce qui reste : un chantier terminé sort de cette page, son résultat est décrit dans `CLAUDE.md`.

Les choix structurants ont été validés le 2026-11-11 ; ils sont rassemblés à la fin avec l'alternative écartée.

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

Mesures prises sur le code (lignes ; plusieurs fichiers ont des lignes très longues, d'où les tailles en Ko).

| # | Constat | Mesure | Gêne pour |
|---|---|---|---|
| T1 | **`GameEngine` fait tout** : dialogue avec le MJ et corrections, filets, application des actions, aventure (scènes, récompenses, enchaînement de campagne), mémoire et résumés, temps, rencontres, compagnons | 1 927 lignes, 116 Ko, `GmStepAsync` ≈ 280 lignes, `AskGmAsync` ≈ 150 | Jalons 1 (banc, scènes générées), 6 (modèle selon le tour), 8 (oracle, événements, limites, retour arrière) : tous s'insèrent dans ce même tour |
| T2 | **Le groupe existe en trois morceaux** (moteur : `_companions` / `ActorOf` ; SRD : `_party` ; monde : `Npc.Companion` / `Following`) et `IPlayerCharacter` (≈ 30 membres) ne parle que du héros | déjà décrit dans la feuille de route, jalon 3 | Jalons 3, 5, 7 |
| T3 | **Géométrie du combat = « distance au groupe »** : `Combatant.Range`, lue partout | ≈ 200 usages de `Range` / `CombatRange` dans 28 fichiers du SRD | Jalons 3 (positions par créature), 7 (grille) |
| T4 | **« Côté du groupe » = « a une fiche »** : `Combatant.IsPlayer` sert aux deux, les règles lisent soit la fiche (`Stats()`), soit le bloc de stats | 161 usages de `IsPlayer` | Alliés à bloc de stats, invocations (3), Forme sauvage complète, monstres lanceurs de sorts (5) |
| T5 | **Aptitudes de classe et sorts spéciaux écrits dans `Fight`** : une classe partielle en 12 fichiers, un fichier par classe (`FightMonk`, `FightPaladin`…), sorts `special` reconnus par leur id (`"haste"`, `"hex"`…) à plusieurs endroits ; rien n'est utilisable hors combat | `Fight*.cs` ≈ 5 000 lignes, `FightState` 105 propriétés, `Combatant` 40 | Jalons 2 (aptitudes hors combat), 4, 5 (15 niveaux de plus) |
| T6 | **Persistance en fichiers, sans abstraction ni version** : `GameRepository`, `SettingLibrary`, `CharacterRepository` (dans le SRD), `AccountSaves` touchent le disque ; le contrat `IGameRules.Characters(string dossier)` porte un chemin ; `GameSession` n'a pas de numéro de format ; une partie = un JSON récrit en entier à chaque étape, journal compris ; `GameRepository.List()` désérialise toutes les parties | ≈ 1 Mo par partie après une campagne | Jalons 3 (le format de sauvegarde change), 6 (SQLite, local), 8 (retour arrière, embranchements) |
| T7 | **Rôles de modèle figés et côté serveur** : `IGameMasterModels` (MJ, résumeur, auteur) est dans `Rpg.Server` ; le moteur reçoit deux `ILlmProvider` ; le CLI a son propre câblage | — | Jalons 1 (juge, auteur appelé par le moteur), 6 (modèle selon le tour, image, voix) |
| T8 | **Options de partie éparpillées** : `GameEngineOptions` (application), configuration du serveur (`Game:SuggestActions`), drapeaux du CLI ; rien n'est gardé par partie | — | Jalons 7 (mode tactique), 8 (séance zéro, options de campagne, mode de fer) |
| T9 | **Trois horloges d'effets** sur la fiche SRD : `EffectMinutes`, `LastingCondition.Minutes`, effets de combat (≤ 1 minute, finis avec lui) | — | Jalons 2 (torches), 4 (poison d'une heure d'un monstre), 5 (effets longs) |
| T10 | **Quatre vocabulaires d'effets** qui disent la même chose (dégâts, JS, état, soin) : `SpellEffect`, `ItemUse`, attaques des monstres, `hazard` | — | Jalons 4 et 5 (monstres et objets magiques en données) |
| T11 | **Schéma et prompt du MJ proportionnels au catalogue** : `start_combat.monster` énumère tous les monstres, les consignes les listent avec leurs PX | 30 monstres aujourd'hui, ≈ 330 à terme | Jalons 4 et 5, petits modèles sous grammaire |
| T12 | **Gros fichiers de contenu** édités à la main | `spells.json` 177 Ko, `classes.json` 164 Ko, à multiplier par 3 ou 4 | Jalons 4 et 5 |
| T13 | **Gros fichiers fourre-tout** : `IGameRules.cs` (tous les contrats du système), `Contracts.cs` (tous les DTO), `GameHost` (personnages, contenu, parties, vues) | 474, 470 et 473 lignes | Lisibilité ; chaque jalon y ajoute |

### Carte des dépendances entre chantiers

```
J0  moteur en étapes ─┬─▶ J1 banc, scènes générées ──▶ J8 oracle, événements, limites
    rôles de modèle ──┘                            └─▶ J6 modèle selon le tour
    format versionné, stockage abstrait ─▶ J3 Party (sauvegarde) ─▶ J6 SQLite ─▶ J8 retour arrière
J2  horloge d'effets unique, tables aléatoires, aptitudes activables ─▶ J4, J5, J8, J9
J3  Party ─▶ champ de bataille abstrait (IBattlefield) ─▶ stats de créature communes ─▶ J5 (invocations, monstres lanceurs), J7 (grille)
J4  effets communs, classes multiples, contenu découpé ─▶ J5
J7  Rpg.Tactics (grille) ─▶ J9 (donjons, régions)
```

## 2. Jalon 0 — Préalables

Refactorings **sans changement de comportement**, gardés par les tests existants (les scénarios golden ne doivent pas bouger d'une ligne). Ils sont classés : 0.1 et 0.2 conditionnent le jalon 1, 0.3 et 0.4 le jalon 3 (et se font dans la foulée), 0.5 se fait au fil de l'eau.

### 0.1 — Découper le tour du moteur en étapes (T1) — avant le jalon 1

`GameEngine` reste la façade publique (`StartAsync`, `PlayAsync`, `RollAsync`, `ActAsync`, `Choose`, `CharacterCommand`) et l'ordonnanceur du tour ; le reste sort dans des classes internes de `Rpg.Game` qui partagent un `TurnContext` (session, règles, groupe, sorties, hasard, options).

| Classe | Reprend | Sert ensuite à |
|---|---|---|
| `GmDialogue` | `AskGmAsync`, `CompleteGmAsync`, `BuildMessages`, `CurrentSchema`, boucle de correction, streaming | Modèle selon le tour (J6), consignes imposées (J8) |
| `AnswerChecks` | Les filets à un coup, aujourd'hui des méthodes privées et des classes statiques (`MissedIntent`, `ContinuityChecks`, `MissedSceneChange`, `MissedRewards`, `RepeatsPlannedReward`, `ItemAlreadyHeld`, `RepeatedFight`) derrière une interface `IAnswerCheck { string Name; string? Check(AnswerContext) }`, enregistrés dans une liste ordonnée ; le nom est celui de `GmAnswerRejected.Nets` | Mesures par filet du banc (J1), filets de l'oracle et des limites de contenu (J8) |
| `AnswerApplier` | Le cœur de `GmStepAsync` : actions prévues, actions différées avant les dés, décisions du système, récompenses, application sur le monde et le personnage | Scènes générées (J1), commerce (J6) |
| `AdventureDirector` | Changement de scène, récompenses prévues, conclusion, enchaînement de campagne (`NextAdventureSceneAsync`, `ConcludeAdventureAsync`, `ContinueCampaignAsync`…) | Scènes générées (J1), options de campagne (J8) |
| `StoryKeeper` | Fin de scène et de chapitre, résumés, condensation, `PassTime` | Horloges des menaces (J8 : `PassTime` reste le point de passage unique du temps) |
| `EncounterRunner` | `ActAsync`, moments décisifs, fin de rencontre, survivants, morts enregistrées | Mode tactique (J7.6) |

Méthode : d'abord des fichiers partiels (déplacement pur, un commit par classe), puis de vraies classes une fois les dépendances entre elles visibles. Ne pas chercher un pipeline générique de « modules de tour » : six classes nommées suffisent.

### 0.2 — Rôles de modèle dans le cœur (T7) — avant le jalon 1

- `ModelRole` (enum ouvert par la suite : `GameMaster`, `Summarizer`, `Author`, puis `Judge` au jalon 1, `FastGameMaster`, `Image`, `Speech`, `Transcription` au jalon 6) et `IModelSet { ILlmProvider For(ModelRole role); }` dans `Rpg.AI`, avec les replis actuels (résumeur → MJ, auteur → MJ).
- `GameEngine(session, rules, IModelSet, options)` remplace les deux `ILlmProvider`. `IGameMasterModels` du serveur devient une implémentation d'`IModelSet` ; le CLI construit la sienne (`--summary-model`, etc.).
- Les tests gardent leur `ScriptedProvider` par un `IModelSet` trivial.

### 0.3 — Sauvegardes versionnées (T6) — avant le jalon 3, à faire tout de suite car peu coûteux

- `GameSession.Format` (entier, absent = 1) et une chaîne de migrations `SaveMigrations` dans `Rpg.Game` qui travaillent sur le `JsonNode` avant désérialisation (une fonction par pas de version). Les lectures tolérantes actuelles (`FactJsonConverter`, valeurs par défaut de `Met` / `Visited`) y sont déplacées à mesure qu'on y touche.
- Côté système : `IGameRules.LoadCharacter` reste responsable de ses propres versions (le SRD a déjà `EquipmentVersion` ; le renommer `SheetVersion` et en faire le seul compteur de la fiche).
- Test : un dossier `tests/…/Saves/` de sauvegardes de chaque format, chargées et jouées un tour.

### 0.4 — Stockage derrière une interface (T6) — dès le jalon 0, avant tout nouvel accès disque

Une seule abstraction basse dans `Rpg.Game` (ou un petit projet `Rpg.Storage.Abstractions` si `Rpg.Mcp` et les systèmes ne doivent pas tirer le reste) :

```csharp
public interface IDocumentStore            // un espace = un compte + un système
{
    IReadOnlyList<DocumentHeader> List(string collection);          // id, titre, date, en-tête léger
    string? Read(string collection, string id);
    void Write(string collection, string id, string json, DocumentHeader header);
    void Delete(string collection, string id);
}
```

- `FileDocumentStore` reproduit exactement l'arborescence actuelle (`games/`, `characters/`, `worlds/`…) ; `GameRepository`, `SettingLibrary` et le `CharacterRepository` du SRD le reçoivent au lieu d'un dossier.
- `IGameRules.Characters(string systemSavesDirectory)` devient `Characters(IDocumentStore)` : plus aucun chemin dans les contrats.
- L'en-tête (`DocumentHeader`) porte ce que les listes affichent (titre, personnage, aventure, date) : `GameHost.List` et `rpg play list` ne chargent plus toutes les parties.
- Test d'architecture ajouté à `IsolationTests` : hors des implémentations de stockage, des applications et des outils de bureau, pas de `File.` / `Directory.` dans `Rpg.Game` ni dans `systems/`.

### 0.5 — Ranger les fourre-tout (T13) — au fil de l'eau

- `Rules/IGameRules.cs` → un fichier par contrat (`IGameRules`, `IPlayerCharacter`, `IEncounter`, `ICharacterStore`, `GmAction*`).
- `Rpg.Contracts/Contracts.cs` → un fichier par domaine (parties, personnages, contenu, bibliothèque, modèles, pont, administration).
- `GameHost` → `GameHost` (parties et tours), `CharacterHost`, `ContentHost`, et `GameViews` (les conversions vers les DTO, à côté de `ContentViews`).
- Dossiers du prototype encore présents sur le disque mais hors du dépôt (`StoryMaker`, `backend`, `frontend`, `LlamaConsole`) : à supprimer localement.

## 3. Jalon 1 — Clore la v1

Pas de refactoring au-delà du jalon 0 ; deux architectures nouvelles.

### Banc d'évaluation du MJ

Tout dans `Rpg.Game/Evaluation/`, bâti sur le joueur automatique (ne rien dupliquer de `AutoPlayer` / `AutoPlayRecorder`).

- **Cas** (`BenchCase`, JSON dans `systems/<Nom>/bench/`) : personnage prétiré, campagne ou aventure, graine, **suite fixe d'entrées du joueur**, nombre de tours. `ReplayPolicy : IAutoPlayerPolicy` rejoue ces entrées (les jets et les combats restent automatiques).
- **Mesures du moteur** : `AutoPlaySummary` est déjà la bonne base ; y ajouter le décompte par filet (noms d'`AnswerChecks`, 0.1), les scènes franchies et les récompenses perdues. Aucune mesure ne doit dépendre du texte.
- **Juge** : `ModelRole.Judge` (0.2), une grille `JudgeRubric` (scénario suivi, règles inventées, continuité, PNJ cohérents ; note bornée + citation de la transcription), réponse contrainte par schéma comme le reste. Le juge lit `GameHistory.Replay` et le contenu avec spoilers, jamais le prompt du MJ.
- **Version du prompt** : `GmPrompts.Fingerprint` = empreinte des textes fixes du prompt (règles, catalogue d'actions, consignes du système) calculée sur une session de référence ; elle étiquette chaque exécution sans numéro à tenir à la main.
- **Résultats** : `bench/<empreinte>/<modèle>/<cas>.json` + tableau comparatif Markdown ; commandes `rpg bench run|compare`. Hors de `dotnet test` (un modèle est requis) ; un test sans modèle rejoue un cas avec `ScriptedProvider` pour garder le banc lui-même en état.

### Scènes générées quand le joueur sort du cadre

- L'aventure jouée est déjà une **copie propre à la partie** (`GameSession.Setting`) : une scène générée s'y ajoute sans toucher au contenu d'origine. `AdventureScene.Generated = true`, sorties obligatoires vers la scène quittée ou une de ses suites (le graphe reste valide : `Adventure.Validate` est rejoué sur la copie).
- Déclencheur : une valeur de plus dans le champ obligatoire `scene` (« hors du cadre »), jamais une détection par mots.
- `SceneGenerator` (à côté de `ContentGenerator`) : consigne = l'aventure, la scène quittée, l'intention du joueur ; modèle `Author` ; mêmes validations et corrections que l'import de contenu.
- Récompenses bonus bornées par le système : `IGameRules.BonusRewardBudget(niveau)` et `ValidateReward` ; les adversaires par `ValidateFoe` et le budget de rencontre.
- Sans modèle auteur disponible ou après échec : repli sur le comportement actuel (le MJ improvise dans la scène courante).

### Équilibre

La simulation existe (`CombatTactics.AutoResolve`). L'exposer en commande `rpg simulate <aventure> --classes … --seeds N` (module CLI du SRD) plutôt qu'en test seulement : elle resservira aux jalons 3 (accompagnants), 4 (monstres) et 7.4 (grille contre zones).

## 4. Jalon 2 — Règles transverses

### Refactoring : une seule horloge d'effets (T9)

Sur la fiche SRD, remplacer `EffectMinutes` + `LastingCondition.Minutes` par une liste `TimedEffect { Id, Source, Minutes?, EndsWith (repos court / long / guérison / aube) }`, décomptée par `TimePasses` et par les repos. Les premiers utilisateurs nouveaux sont la torche et l'huile (« light:<objet> »), puis les effets des monstres qui survivent au combat (J4) : un combat qui se termine **verse** dans cette liste ce qui dure plus que lui, au lieu de tout éteindre. Migration par `SheetVersion` (0.3).

### Refactoring : aptitudes activables, en combat et hors combat (T5)

C'est le chantier de fond des jalons 2 à 5. Aujourd'hui chaque aptitude est une méthode de `Fight` ; les dettes du jalon (Imposition des mains, Survivance, Forme sauvage, Rage, Métamagie hors combat) demanderaient de tout écrire une seconde fois.

- Un registre `Abilities` dans le SRD : une entrée par aptitude activable (`AbilityDefinition` : id, coût — action, action Bonus, Réaction, utilisation limitée, points —, cibles, où elle s'emploie : combat / hors combat / les deux) et son exécution contre une interface `IRulesContext` (qui agit, cibles possibles, dépenser, infliger, soigner, poser un état, journaliser).
- Deux contextes : `FightContext` (enveloppe `Fight`) et `FieldContext` (hors combat : le groupe, le temps, les jets en attente).
- En découlent sans code par aptitude : la commande de combat, le bouton de la vue, l'action du MJ hors combat (`use_ability`, `Declared`, `CompanionsMayAct`), la tactique automatique (score par défaut).
- Migration **progressive** : les nouvelles aptitudes passent par le registre ; une ancienne y est déplacée quand on y touche. Les fichiers `FightMonk`, `FightPaladin`… se vident peu à peu ; `Fight` garde la résolution (attaque, dégâts, JS, initiative, tours).
- Les sorts `special` suivent la même voie : un gestionnaire par id enregistré, au lieu de `case "haste":` répartis dans `Fight`, `FightSpells` et `CharacterEvaluator`.

### Architecture : tables aléatoires génériques

`Rpg.Core/Tables` : `RandomTable<T>` (entrées pondérées ou par tranche de dé, sous-tables, texte bilingue), tirée par `IRandomSource`, chargée depuis le contenu. Posée ici pour les rencontres en route ; réutilisée telle quelle par le butin et les PNJ (J6), les événements aléatoires (J8) et les rencontres errantes (J9). La définir une fois, dans le cœur, évite trois formats.

### Architecture : voyage, suite

- `Journey` produit des **étapes** que le système peuple : `IGameRules.TravelEvents(étape, milieu, random)` → rencontre (une action `start_combat` engine-only avec distance de rencontre), découverte, rien. Le milieu vient du contenu : `SettingLocation.Terrain` et terrain par lien.
- Heure et lumière : `Location.Outdoors` + `IGameRules.AmbientLight(time)` ; le moteur recalcule la lumière du lieu dans `PassTime` et appelle `Perceive` comme pour un déplacement.
- Montures et véhicules : des `TravelPace` supplémentaires fournis par le personnage (`IPartyRules` au jalon 3 ; en attendant `IPlayerCharacter.TravelPaces`).

### Choix du joueur pendant une résolution (Inspiration héroïque « au choix »)

Ne **pas** suspendre une résolution en plein combat pour poser une question (cela demanderait de rendre `Fight` réentrant). Deux mécanismes, tous deux déjà en germe :
- hors combat : un jet raté relançable devient un **choix en attente** (même canal que `PendingChoices`) avant que le résultat parte au MJ ;
- en combat : des **préférences par personnage** sur la fiche (« Inspiration : automatique / jamais », plus tard Bouclier, Esquive instinctive), réglables par des boutons de la fiche.

## 5. Jalon 3 — Groupe du héros et alliés en combat

Le plus gros changement de structure du plan. Ordre imposé : `Party` → stats de créature communes → champ de bataille abstrait → alliés.

### 3.1 — `Party` dans le cœur (T2)

```csharp
public sealed class Party                    // construit par le moteur à chaque chargement
{
    public PartyMember Hero { get; }
    public IReadOnlyList<PartyMember> Members { get; }      // héros d'abord ; fiche complète
    public IReadOnlyList<Follower> Followers { get; }       // PNJ du monde qui suivent, au plus une créature
    public IEnumerable<PartyMember> Living { get; }
    public PartyMember? Named(string text);                 // qui est nommé dans une proposition du joueur
    public PartyMember ActorOf(GmAction action);            // paramètre « by »
}
public sealed record PartyMember(string Id, IPlayerCharacter Character, string? NpcId, string? Tactics, bool IsHero);
public sealed record Follower(Npc Npc, string? Creature);
```

**Contrats** : `IPlayerCharacter` est scindé.

| Contrat | Portée | Membres |
|---|---|---|
| `IPlayerCharacter` | une fiche | `Name`, `Save`, `Describe`, `Summary`, `View`, `Validate` / `Apply` / `Roll`, `Command`, objets (`CarriedItems`, `CanRelease`, `Release`, `Receive`), `PendingChoices`, `IsDead`, `Level` |
| `IPartyRules` (nouveau, obtenu par `IGameRules.Party(Party)`) | le groupe | `Perceive`, `Situation`, `SuggestedInputs`, `MissedIntent`, `Describe` (fiches compactes, vision de chacun, budget), `Downtime`, `Travel`, `TimePasses`, `StartEncounter` / `LoadEncounter`, qui fait un test non attribué, sur qui tombe un danger non attribué, partage des PX |

- `SoloPartyRules` (cœur) renvoie tout au héros : un système simple n'implémente rien de plus qu'aujourd'hui. `JoinCompanions` disparaît.
- Côté SRD, `Srd521PlayerCharacter._party` et les partiels `Companions` / `Light` / `Time` se regroupent dans `Srd521Party : IPartyRules` ; `Srd521PlayerCharacter` redevient l'enveloppe d'**une** fiche.
- Les filets de continuité du cœur (`ContinuityChecks`, `ItemAlreadyHeld`) interrogent `Party` (objets de tous les membres) ; `leave_item` / `pick_up_item` / `give_item` reçoivent l'acteur comme les autres actions (`by`).

**Sauvegarde** : `GameSession.Character` + `Companions` → `GameSession.Party` (liste de membres, le héros en tête). Migration de format (0.3). `Npc.Companion` reste dans le monde comme reflet du membre (c'est par le PNJ que le MJ le voit), tenu à jour par `Party`.

**Web et API** : `GameStateDto.Sheet` → `Sheets` (une par membre, la première = le héros) ; le panneau Compagnons devient le sélecteur de fiche. Ce changement prépare 7.5 (la fiche montrée est celle du membre actif).

### 3.2 — Stats de créature communes, côtés explicites (T4)

- `ICreatureStats` (SRD) : CA, PV max, Vitesse, JS, résistances, sens, attaques, DD et bonus d'attaque des sorts — implémentée par un adaptateur sur `CharacterStats` et un sur `MonsterDefinition`. `Combatant.Stats` remplace les branches « fiche ou bloc de stats ».
- `Combatant.Side` (`Party` / `Enemies`) et `Combatant.Control` (`Player`, `Tactics`) remplacent les sens mêlés de `IsPlayer` / `IsHero` / `IsCompanion`. `IsPlayer` devient `Sheet is not null` et ne décide plus du côté.
- Défaite = membres seulement ; un accompagnant ou une invocation qui tombe ne compte pas.
- C'est ce qui permet : accompagnants avec créature, invocations (bloc de stats du côté du groupe, `SummonedBy`, fin avec la concentration), Forme sauvage qui remplace vraiment les valeurs physiques, et au jalon 5 les monstres qui lancent des sorts par le même `CastSpell`.

### 3.3 — Champ de bataille abstrait (T3) — préalable commun aux positions par créature et à la grille

En deux temps, le premier purement mécanique.

1. **Passer par une interface** : toute lecture ou écriture de `Combatant.Range` passe par `IBattlefield`, détenu par `Fight`.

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

   Première implémentation : `PartyRelativeField`, le comportement actuel à l'identique (tests de combat inchangés).

2. **Positions par créature** : `LineField` — chaque combattant a une position sur un axe, par pas de 1,50 m ; distance = écart des positions ; le groupe part de 0, les adversaires à 9 m ou 18 m selon `distance`, une embuscade peut en placer des deux côtés. Cela donne, sans géométrie 2D : positions séparées dans le groupe, allonge de 3 m, poussée réelle, zones d'effet par intervalle, Briseur de hordes, plusieurs mêlées. Les mots « au contact / proche / loin » restent, calculés **par rapport au combattant actif**, donc commandes, vues et narration ne changent pas de vocabulaire. Alternative écartée : un graphe de zones nommées, plus riche mais qui demande au MJ ou au contenu de décrire les zones — c'est le rôle de la grille.
3. Au jalon 7, `GridField` est la troisième implémentation ; `Fight` ne change plus.

`FightState.Field` est polymorphe (`"kind"`) ; un combat en cours garde son champ (un combat ne change pas de mode).

### 3.4 — Cibles alliées et alliés ponctuels

- Ciblage en données : `TargetSpec` sur les effets de sort et d'aptitude (soi, allié, adversaire, créature ; nombre ; portée). Les commandes acceptent une cible par numéro quel que soit le côté ; `FightCommands.TrailingAlly` disparaît. Bénédiction, Aide, Inspiration bardique, Lien de protection n'ont alors pas de code de ciblage propre.
- Accompagnants : `Follower.Creature` → `Combatant` du côté du groupe, `Control.Tactics`, hors de la défaite ; lumière portée : `Npc.Light` (générique : niveau + rayon fournis par le système).
- Moral : donnée du bloc de stats (`morale`) lue par `CombatTactics`, issue « fuite » déjà prévue par `OutOfFightName`.

## 6. Jalon 4 — Contenu SRD complet, niveaux 1 à 5

### Refactoring : vocabulaire d'effets commun (T10)

Une petite famille de primitives SRD — `Damage`, `Save` (réussite / échec → effets), `ApplyCondition` (durée, JS répété, fin), `Heal`, `TemporaryHitPoints`, `Push`, `Recharge` — que référencent les effets de sort, les usages d'objet, les **actions de monstre** et `hazard`. Les monstres sont le premier client complet : `MonsterAction` polymorphe (attaque avec effet au toucher, zone avec JS et recharge, attaques multiples, empoignade au toucher). Les capacités « texte seulement » (paralysie, absorption de vie, souffles) deviennent des données. Comme pour les aptitudes : le neuf utilise les primitives, l'ancien migre quand on y touche.

### Refactoring : la fiche porte des classes, pas une classe (multiclassage)

À faire **avant** le jalon 5, pour écrire les niveaux 6 à 20 directement contre le niveau de classe.
- `CharacterSheet.Classes` (liste ordonnée classe + niveau) ; niveau de personnage = somme ; `SheetVersion` migre les fiches.
- Revue de tout ce qui lit « le niveau » : bonus de maîtrise et PX → niveau de personnage ; `usesByLevel`, tables d'aptitudes, dés de vie → niveau de classe ; emplacements → table combinée des lanceurs (la magie de pacte reste à part).
- Les ids de choix sont déjà préfixés par la classe (`class.<classe>.…`) : pas de collision.

### Architecture : objets magiques

- `MagicItemDefinition` (rareté, harmonisation, charges) dont les effets sont des **`Grant`** appliqués quand l'objet est équipé et, s'il le demande, harmonisé (`CharacterSheet.Attuned`, 3 au plus) : une arme +1 n'est qu'un grant de bonus. `GrantWalker` parcourt les objets après les classes.
- Charges = `LimitedUse` avec une récupération « à l'aube » : `TimedEffect.EndsWith = aube` (J2) et un événement d'aube émis par `PassTime` quand l'horloge franchit le matin.
- Parchemin = `ItemUse` « lancer un sort » ; potions = primitives d'effet.

### Architecture : catalogue par contexte dans le schéma et le prompt (T11)

Le schéma de `start_combat` et les consignes ne listent plus tout le bestiaire : `IGameRules.Actions(language, context)` reçoit de quoi restreindre (créatures du monde et de l'aventure, FP compatibles avec le budget du groupe, milieu du lieu). Le reste s'obtient par un outil de recherche (MCP du monde) pour les modèles qui savent s'en servir, ou par une correction qui propose les noms proches. Même principe pour les objets (`give_item`) quand le catalogue grossit.

### Contenu : découpage et vérification (T12)

- `Content/Data/classes/<classe>.json`, `spells/level-<n>.json`, `monsters/cr-<n>.json`, `magic-items/<rareté>.json` ; `ContentLoader` fusionne un dossier ; ids uniques vérifiés sur l'ensemble.
- Texte extrait des deux PDF versionné à côté d'eux (`pdftotext -raw -enc UTF-8`) et **test de terminologie** : chaque nom FR / EN du catalogue se retrouve dans le texte de son document. Indispensable à ≈ 300 monstres et ≈ 250 objets saisis à la main.

## 7. Jalon 5 — Niveaux 6 à 20

Aucune architecture nouvelle si les jalons 2 à 4 sont faits : c'est le test de ces choix. Trois ajouts au moteur de combat :

- **Ordre des tours enrichi** : `TurnOrder` fait de créneaux (`TurnSlot` : tour d'un combattant, action d'antre à l'initiative 20, action légendaire après le tour d'un autre) au lieu d'une liste de combattants ; sauvegardé dans `FightState`.
- **Monstres lanceurs de sorts** : par `ICreatureStats` (3.2), un monstre lance un `SpellDefinition` par le même chemin qu'un personnage ; Contresort devient une Réaction ordinaire.
- **Mort réversible** : la mort d'un membre n'est plus définitive (résurrection) ; la partie ne se termine que sur la mort du héros sans recours — `GameEngine.IsOver` interroge `IPartyRules`.

Outillage de test : `Pregenerated.AtLevel(n)` (choix automatiques par `AutoChoices`) pour lancer scénarios et simulations à tout niveau ; une passe du joueur automatique par tranche.

Budget de complexité : avant chaque tranche, vérifier que `Fight` (hors aptitudes migrées) ne grossit plus — si une tranche demande d'y ajouter du code par classe, c'est que le registre d'aptitudes (J2) a une lacune à combler d'abord.

## 8. Jalon 6 — Application complète

### Persistance SQLite (T6)

Stockage **documentaire** : la sauvegarde reste un document JSON (sa forme change à chaque jalon), SQLite apporte l'index, la transaction et l'ajout incrémental.

- Nouveau projet générique `Rpg.Storage` (`Microsoft.Data.Sqlite`, pas d'EF : peu de tables, pas de modèle objet), implémentation `SqliteDocumentStore` de `IDocumentStore` (0.4). `Rpg.Server.Data` garde les comptes.
- Base **distincte** de celle des comptes (`saves.db` à côté d'`oracle.db`) : sauvegardes et restaurations indépendantes, et la même base sert au CLI et à l'installation locale sans notion de compte obligatoire.

| Table | Contenu |
|---|---|
| `documents(space, collection, id, title, updated, header, json)` | parties (état sans journal), personnages, mondes, campagnes, aventures |
| `game_events(space, game, seq, turn, json)` | journal en ajout seul — sort du document de la partie |
| `game_snapshots(space, game, turn, json)` | instantanés bornés pour le retour arrière (J8) |
| `assets(space, game, id, kind, bytes)` | images et sons générés |
| `usage(space, game, day, role, prompt_tokens, completion_tokens)` | suivi des jetons et du coût |

- `GameSession.Log` reste une liste en mémoire pendant un tour (le moteur la relit à une dizaine d'endroits) ; le dépôt ne **récrit** que l'état et **ajoute** les événements nouveaux. L'écriture d'une étape passe de ≈ 1 Mo à quelques Ko.
- Le format fichier reste un format d'**échange** : `rpg saves export|import`, export d'une partie, tests. Migration : outil qui parcourt l'arborescence par compte et remplit la base, les fichiers renommés et gardés.

### ORACLE en local

Un **mode du serveur existant**, pas une seconde application de jeu.

- `Rpg.Server` en `Mode: local` : écoute sur la boucle locale uniquement, schéma d'authentification `LocalAccount` qui connecte toute requête locale au compte unique, pas d'invitation ; `IAccountModels` → `LocalModels`, qui crée les fournisseurs par `LlmProviderFactory` directement. La décision « le serveur ne fait tourner aucun modèle » ne vaut que pour le mode public ; un test de sécurité vérifie que `LocalModels` et `LocalAccount` ne sont jamais enregistrés hors du mode local.
- Refactoring préalable : sortir `ModelSettings`, `ModelDetection` et `SecretProtector` de `Rpg.Desktop` (Avalonia) vers un projet sans interface graphique (`Rpg.AI.Configuration`), que le serveur local, le pont et ORACLE Server partagent. `ModelConfigView` reste dans `Rpg.Desktop`.
- Lanceur `oracle` (Avalonia, réutilise `Rpg.Desktop` : icône de zone de notification, réglage des modèles, mise à jour) qui démarre le serveur et ouvre le navigateur. Il embarque des systèmes : à ajouter à la liste des applications d'`IsolationTests`.
- Services du système derrière une interface `IPlatformServices` (démarrage automatique, pare-feu, trousseau) : même travail que le portage macOS / Linux d'ORACLE Server et du pont.

### MCP

- Serveur MCP de création en HTTP : les outils de `Rpg.Mcp` sont déjà indépendants du transport ; `MapMcp` dans `Rpg.Server` sous une politique à jeton (même mécanisme que les jetons de pont, type « mcp »), `ContentTools` construit sur le `IDocumentStore` du compte. Route à ajouter exprès au test `NoRoute_IsAnonymous_ButThePublicOnes`.
- Outils du monde par le pont : le pont lance `claude` chez le joueur, la sauvegarde est sur le serveur. Le pont fournit donc un **relais MCP local** (`oracle-bridge mcp-world`, stdio) qui transmet les requêtes au serveur par le hub (`WorldQuery`) ; `BridgeCallDto` porte « outils du monde demandés », le pont y substitue sa propre commande. Version du protocole à incrémenter.

### Vues du joueur : journal, carte, compendium

- `PlayerKnowledge` (cœur) : **le** filtre de ce que le joueur sait (PNJ rencontrés, lieux connus, faits non secrets, résumés). Aujourd'hui c'est « contexte null » dans `GmPrompts.DescribeWorld` ; l'extraire en classe, utilisée par le journal, les outils MCP du monde, la mémoire corrigeable (J8) et l'export d'une partie. Un test vérifie qu'aucun secret ni objet caché n'en sort.
- `PlayerViews` (serveur, à côté de `ContentViews`) : `JournalDto`, `MapDto` (nœuds = lieux connus, arêtes = liens avec leur durée, emboîtement) ; disposition calculée côté client, avec `SettingLocation.MapPosition` facultatif dans le contenu.
- Compendium : `IGameRules.Compendium` → `ICompendium` (catégories, recherche, fiche d'une entrée rendue avec le même modèle de vue que la fiche de personnage : sections libellé / valeur). Références `compendium:<catégorie>/<id>` portées par `SheetEntry`, les lignes de combat et le journal des jets.

### Commerce

Les prix sont au système, la boutique est au monde.
- Générique : `SettingNpc.Shop` / `Npc.Shop` (stock par référence d'objet, bourse), `ShopView` pour le web.
- Système : actions `buy_item` / `sell_item` validées (objet au catalogue, prix, fonds, stock), `IGameRules.PriceOf`. Le marchandage est un test ordinaire qui modifie le prix. `give_item` + `take_money` à la main deviennent un filet (« passe par `buy_item` »).

### Image et son

- Ce ne sont pas des `ILlmProvider` : `IImageProvider`, `ISpeechProvider`, `ITranscriptionProvider` dans `Rpg.AI`, rôles `ModelRole` correspondants (0.2).
- Protocole du pont : capacités par module (`chat`, `image`, `tts`, `stt`), nouveaux appels ; version incrémentée.
- Les fichiers vont dans `assets` (jamais dans le JSON de la partie), référencés par id depuis `Npc.ImageId` / `Location.ImageId`.
- Génération **après** le tour, sans le bloquer : file de tâches par partie (`IBackgroundTasks`), événement de hub `AssetReady`. Un échec ne casse jamais un tour.

### Modèle selon le tour, budget

- `IModelRouter.Choose(TurnKind)` consulté par `GmDialogue` (0.1) ; `TurnKind` calculé par le moteur (ouverture, début de scène, conclusion, combat narré, tour simple). Réglage par compte : un module par niveau, repli sur le MJ.
- `LlmUsage` existe déjà dans les réponses : le cumuler dans `usage` ; budgets vérifiés par `GameHost` avec les quotas existants.

### Web

Accessibilité, mobile et PWA ne touchent que `Rpg.Web` : conventions de composants (rôles ARIA, zone `aria-live` pour la narration en streaming), panneaux repliables de `Play.razor`. Le service worker ne met en cache que la coquille, jamais `/api` ; la CSP reçoit `worker-src 'self'`. `Play.razor` (532 lignes) est à découper en composants avant d'y ajouter journal, carte et grille.

## 9. Jalon 7 — Mode tactique sur grille

La feuille de route en fixe déjà les étapes ; voici comment elles s'accrochent au reste.

- **`src/Rpg.Tactics`** (7.1) : projet générique qui ne dépend que de `Rpg.Core` et `Rpg.Localization`. Topologie abstraite dès le départ (`IGridTopology` : cases carrées, puis hexagones pour le jalon 9) ; `TacticalMap`, occupation, chemins (A* avec coût fourni), ligne de vue, gabarits. Ajouté aux tests d'isolement.
- **Contrat du système** : `IGridRules` (coût d'entrée d'une case, espace occupé selon la taille, traversée, abri d'un occupant) passé aux algorithmes ; implémenté dans le SRD.
- **Branchement sur le combat** : `GridField : IBattlefield` (3.3). Attaques, sorts, états, aptitudes ne voient que l'interface ; les zones d'effet passent par `InArea` avec les gabarits de `Rpg.Tactics`. Si une règle du mode grille demande de modifier `Fight` ailleurs que dans le champ de bataille, l'interface est à compléter plutôt qu'à contourner.
- **Contenu** (7.2) : `TacticalMapDefinition` dans `Rpg.Game/Settings`, porté par `SettingLocation.Map` et `AdventureEncounter.Map` ; passe par l'import, le schéma d'auteur et l'éditeur comme le reste.
- **Vues** : `EncounterView.Map` (`TacticalMapView` : cases, jetons, cases atteignables, visibles, gabarit en aperçu) → `EncounterDto.Map` ; l'événement de hub `EncounterUpdated` suffit. Les commandes restent du texte (`move e5`) : CLI, web et joueur automatique gardent la même voie.
- **Contrôle du groupe** (7.5) : repose sur `Combatant.Control` (3.2) et sur `GameStateDto.Sheets` (3.1) ; la délégation d'un compagnon est une option de partie (voir `GameOptions`, jalon 8).
- **Mode de la partie** (7.6) : première option gardée par partie — c'est le moment d'introduire `GameOptions` s'il ne l'est pas encore.

## 10. Jalon 8 — Outils du jeu solo

### Refactoring : options de partie (T8)

`GameSession.Options` : un objet `GameOptions` typé (ton, lignes et voiles, létalité, difficulté, rythme, mode de fer, combat tactique, délégation des compagnons, options de campagne) choisi à la création, modifiable en jeu, journalisé quand il change. `GameEngineOptions` ne garde que ce qui relève de l'application (jetons, températures, outils). Les réglages propres au système (létalité → règle de mort, difficulté → budget de rencontre) sont lus par `IGameRules` / `IPartyRules`, qui reçoivent les options.

### Architecture : consignes imposées au MJ

L'oracle, les événements aléatoires, les étapes de menace, la « carte X » et les intentions restantes ont la même forme : **le moteur a décidé quelque chose, le MJ doit raconter avec**. Un seul mécanisme au lieu de retouches de `GmPrompts` par fonctionnalité :

- `GameSession.Directives` : liste de `Directive { Kind, Text, Until (prochaine réponse / fin de scène), Check? }`, rendue dans le rappel de fin de prompt par `GmDialogue`, retirée une fois servie.
- Un filet optionnel par consigne (`IAnswerCheck`, 0.1). Pour ce qui ne se vérifie pas par règles (la narration contredit-elle l'oracle ? un sujet interdit est-il abordé ?), un appel court au rôle `Judge` (J1), activable par option — jamais de liste de mots comme seule garde.

### Oracle, événements, menaces

- Oracle : entrée du moteur `AskOracleAsync(question, probabilité)` ; tirage par `IRandomSource` ; réponse = consigne + fait du monde ; événement `OracleAnswered`.
- Événements aléatoires et facteur de tension : `RandomTable` (J2), état dans `StoryState` (`Tension`), tirage aux points fixes du tour (début de scène, double de l'oracle).
- Menaces : `WorldState.Threats` (`Threat` : faction, étapes, progression, vitesse), avancées par `StoryKeeper.PassTime` et par les échecs ; une étape franchie = fait + consigne. Réputation : `Faction.Reputation`, action générique bornée `faction_reputation`, lue pour l'attitude de départ des PNJ de la faction. Contenu : `SettingFaction.Goals`.

### Retour arrière et embranchements

- Instantané de l'état **avant chaque entrée du joueur** (commandes de combat comprises), borné, dans `game_snapshots` (J6). L'état contient déjà tout ce qu'il faut : monde, fiche, rencontre, `RandomState`.
- Annuler = restaurer l'instantané et tronquer le journal ; régénérer une narration = rejouer le dernier appel en « narration seule » (`GmResponse.NarrationSchema` existe) avec les mêmes actions appliquées ; embranchement = nouvelle partie créée depuis un instantané (`ParentGame`, `ParentTurn`).
- Mode de fer : aucune écriture d'instantané.

### Mémoire corrigeable

Lecture par `PlayerKnowledge` (J6) étendue à ce que le MJ sait de la partie (résumés, chronique) ; écriture par des commandes du moteur (`CorrectFact`, `RemoveNote`, `RewriteSummary`) journalisées (`MemoryCorrected`) ; une correction est montrée au MJ comme vérité (marque dans `Fact`).

### Options de campagne

- Isekai : pur contenu de prompt et de création (consigne du MJ, ouverture, consigne des auteurs) — une `CampaignOption` du cœur, sans code système.
- Contenu adulte : la vérification se fait **en un point** (`AdultGate`, serveur) à la création de la partie et à chaque tour : réglage du serveur, drapeau du compte (`Rpg.Server.Data`), module du pont déclaré compatible (`BridgeModuleDto`, protocole), jamais Server Test Model. Contenu marqué `Adult` filtré par `SettingLibrary` et par l'export. Les interdits absolus sont dans le prompt de base du moteur, hors de toute option, avec leur filet.

## 11. Jalon 9 — Exploration structurée

Réutilise `Rpg.Tactics` (J7) et le monde existant plutôt que d'ajouter un troisième modèle d'espace.

- Donjon : chaque salle est une **région nommée du plan** et un **`Location` enfant** du lieu — visité, objets, lumière, faits, PNJ fonctionnent déjà. Refactoring : `LocationLink` gagne un état (`ouverte / fermée / verrouillée / coincée`, secrète) ; `travel` et `Route` le respectent.
- Tour d'exploration de 10 minutes = `PassTime` ; sources de lumière par `TimedEffect` (J2) ; rencontres errantes par `RandomTable` (J2) et horloges (J8).
- Région : `IGridTopology` hexagonale (J7.1), terrain par case → allure (`TravelPace`) et milieu des rencontres ; un lieu découvert est un `create_location` fait par le moteur.

## 12. Invariants à garder dans tous les jalons

1. `src/` ne connaît aucun système ; tout nouveau projet générique entre dans `IsolationTests`.
2. Le MJ ne calcule rien : toute nouveauté qui change l'état est une action validée ou une décision du moteur.
3. Tout hasard passe par `IRandomSource`, y compris oracle, tables, événements, placement sur la grille.
4. Une seule voie d'entrée pour le joueur : commandes textuelles et vues structurées, identiques pour le web, le CLI et le joueur automatique.
5. Le contenu décrit, le code interprète : aptitudes, effets, monstres, objets en données ; du code par élément seulement quand les primitives ne suffisent pas, et alors derrière un id enregistré.
6. Tout changement de forme d'une sauvegarde incrémente `GameSession.Format` (ou `SheetVersion`) et ajoute une sauvegarde de test de l'ancien format.
7. Ce que le joueur voit passe par `PlayerKnowledge` ; ce que le MJ voit passe par `GmPrompts` : aucun secret ne prend un autre chemin.
8. Les refactorings se font sous tests golden inchangés, séparés des changements de comportement (commits distincts).

## 13. Décisions validées (2026-11-11)

| # | Décision | Choix retenu | Alternative écartée |
|---|---|---|---|
| D1 | Positions par créature (J3) | Axe à une dimension (`LineField`) entre le mode actuel et la grille | Graphe de zones nommées : plus expressif, mais demande au contenu ou au MJ de décrire les zones |
| D2 | Contrats du groupe (J3) | Deux contrats, `IPlayerCharacter` (une fiche) et `IPartyRules` (le groupe), `SoloPartyRules` par défaut | Tout garder sur `IPlayerCharacter` avec un paramètre `Party` |
| D3 | Registre d'aptitudes (J2) | Migration progressive dès le jalon 2, deux contextes (combat, hors combat) | Continuer dans `Fight` et migrer d'un bloc avant le jalon 5 |
| D4 | SQLite (J6) | Documents JSON + tables d'index, journal en ajout seul, base séparée des comptes | Modèle relationnel du monde |
| D5 | Local (J6) | Mode de `Rpg.Server` + lanceur | Application de bureau complète (Blazor Hybrid) |
| D6 | Stockage abstrait (0.4) | Dès le jalon 0 | Au début du jalon 6 |
