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
| T1 | **`GameEngine` fait tout** : dialogue avec le MJ et corrections, filets, application des actions, aventure (scènes, récompenses, enchaînement de campagne), mémoire et résumés, temps, rencontres, compagnons — rangé en sept fichiers partiels depuis le jalon 0, mais toujours **une seule classe** et un seul état partagé | ≈ 2 000 lignes en 7 fichiers, `GmStepAsync` ≈ 280 lignes, `AskGmAsync` ≈ 120 | Jalons 1 (banc, scènes générées), 6 (modèle selon le tour), 8 (oracle, événements, limites, retour arrière) : tous s'insèrent dans ce même tour |
| T2 | **Le groupe existe en trois morceaux** (moteur : `_companions` / `ActorOf` ; SRD : `_party` ; monde : `Npc.Companion` / `Following`) et `IPlayerCharacter` (≈ 30 membres) ne parle que du héros | déjà décrit dans la feuille de route, jalon 3 | Jalons 3, 5, 7 |
| T3 | **Géométrie du combat = « distance au groupe »** : `Combatant.Range`, lue partout | ≈ 200 usages de `Range` / `CombatRange` dans 28 fichiers du SRD | Jalons 3 (positions par créature), 7 (grille) |
| T4 | **« Côté du groupe » = « a une fiche »** : `Combatant.IsPlayer` sert aux deux, les règles lisent soit la fiche (`Stats()`), soit le bloc de stats | 161 usages de `IsPlayer` | Alliés à bloc de stats, invocations (3), Forme sauvage complète, monstres lanceurs de sorts (5) |
| T5 | **Aptitudes de classe et sorts spéciaux écrits dans `Fight`** : une classe partielle en 12 fichiers, un fichier par classe (`FightMonk`, `FightPaladin`…), sorts `special` reconnus par leur id (`"haste"`, `"hex"`…) à plusieurs endroits ; le registre d'aptitudes (jalon 2) porte les 18 aptitudes employées sur soi (commande et bouton dérivés), dont trois seulement ont leurs règles hors de `Fight` | `Fight*.cs` ≈ 5 000 lignes, `FightState` 105 propriétés, `Combatant` 40 | Jalons 2 (aptitudes hors combat), 4, 5 (15 niveaux de plus) |
| T6 | **Une partie = un seul document JSON récrit en entier à chaque étape**, journal compris ; lister les parties les désérialise toutes (le stockage est abstrait et les sauvegardes versionnées depuis le jalon 0, mais `IDocumentStore` n'a pas encore d'en-tête léger ni d'ajout incrémental) | ≈ 1 Mo par partie après une campagne | Jalons 6 (SQLite, local), 8 (retour arrière, embranchements) |
| T7 | **Trois rôles de modèle seulement** (`ModelRole` : MJ, résumeur, auteur, dans le cœur depuis le jalon 0) ; le CLI câble encore ses modèles à la main (`--summary-model`) | — | Jalons 1 (juge), 6 (modèle selon le tour, image, voix) |
| T8 | **Options de partie éparpillées** : `GameEngineOptions` (application), configuration du serveur (`Game:SuggestActions`), drapeaux du CLI ; rien n'est gardé par partie | — | Jalons 7 (mode tactique), 8 (séance zéro, options de campagne, mode de fer) |
| T9 | **Les effets d'un combat ne lui survivent pas** : la fiche SRD n'a plus qu'une horloge (`CharacterSheet.Effects`, jalon 2), mais tout ce qu'un combat modélise s'éteint avec lui | — | Jalons 4 (poison d'une heure d'un monstre), 5 (effets longs) |
| T10 | **Quatre vocabulaires d'effets** qui disent la même chose (dégâts, JS, état, soin) : `SpellEffect`, `ItemUse`, attaques des monstres, `hazard` | — | Jalons 4 et 5 (monstres et objets magiques en données) |
| T11 | **Schéma et prompt du MJ proportionnels au catalogue** : `start_combat.monster` énumère tous les monstres, les consignes les listent avec leurs PX | 30 monstres aujourd'hui, ≈ 330 à terme | Jalons 4 et 5, petits modèles sous grammaire |
| T12 | **Gros fichiers de contenu** édités à la main | `spells.json` 177 Ko, `classes.json` 164 Ko, à multiplier par 3 ou 4 | Jalons 4 et 5 |
| T13 | **`GameHost` reste une seule classe** (personnages, contenu, parties, vues ; rangée en quatre fichiers partiels au jalon 0) | ≈ 530 lignes en 4 fichiers | Lisibilité ; chaque jalon y ajoute |

### Carte des dépendances entre chantiers

```
J0  moteur en étapes ─┬─▶ J1 banc, scènes générées ──▶ J8 oracle, événements, limites
    rôles de modèle ──┘                            └─▶ J6 modèle selon le tour
    format versionné, stockage abstrait ─▶ J3 Party (sauvegarde) ─▶ J6 SQLite ─▶ J8 retour arrière
J2  horloge d'effets unique (fait), tables aléatoires (fait), aptitudes activables (registre posé, migration en cours) ─▶ J4, J5, J8, J9
J3  Party ─▶ champ de bataille abstrait (IBattlefield) ─▶ stats de créature communes ─▶ J5 (invocations, monstres lanceurs), J7 (grille)
J4  effets communs, classes multiples, contenu découpé ─▶ J5
J7  Rpg.Tactics (grille) ─▶ J9 (donjons, régions)
```

## 2. Jalon 0 — Préalables

Fait le 2026-11-11, sans changement de comportement (détail dans `CLAUDE.md`) : rôles de modèle dans le cœur (`ModelRole`, `IModelSet`), sauvegardes versionnées (`GameSession.Format`, `SaveMigrations`), stockage derrière `IDocumentStore` avec son test d'architecture, `GameEngine` et `GameHost` rangés en fichiers partiels, filets à un coup dans une liste nommée et ordonnée (`GameEngine.FirstAnswerChecks`), `IGameRules.cs` et `Contracts.cs` découpés par contrat et par domaine.

Ce qui en reste, à faire au jalon qui en a besoin :

### 0.1 — Du fichier partiel à la classe (T1) — au fil des jalons 1, 6 et 8

Les sept fichiers de `GameEngine` (`.cs` = façade et ordonnancement du tour, `.Dialogue`, `.Checks`, `.Answer`, `.Adventure`, `.Story`, `.Encounters`) partagent encore tous les champs de la classe. Chacun devient une vraie classe **quand un jalon doit s'y brancher**, pas avant : c'est ce besoin qui dit quel état lui appartient.

| Fichier partiel | Classe visée | Déclencheur |
|---|---|---|
| `.Dialogue` | `GmDialogue` (prompt, schéma, boucle de correction, streaming) | Modèle selon le tour (J6), consignes imposées (J8) |
| `.Checks` | Filets derrière une interface publique `IAnswerCheck` (aujourd'hui des enregistrements privés) ; y ajouter `MissedRewards`, qui a sa propre règle (une fois par entrée, à toute tentative) | Mesures par filet du banc (J1), filets de l'oracle et des limites de contenu (J8) |
| `.Answer` | `AnswerApplier` ; découper d'abord `GmStepAsync` (≈ 280 lignes) en étapes nommées | Scènes générées (J1), commerce (J6) |
| `.Adventure` | `AdventureDirector` | Scènes générées (J1), options de campagne (J8) |
| `.Story` | `StoryKeeper` (`PassTime` reste le point de passage unique du temps) | Horloges des menaces (J8) |
| `.Encounters` | `EncounterRunner` | Mode tactique (J7.6) |

L'état partagé à répartir : `_concluding`, `_pendingScene`, `_remainingChanged`, `_plannedTypes`, `_schema`. Ne pas chercher un pipeline générique de « modules de tour » : six classes nommées suffisent. Même démarche pour `GameHost` (`.Characters`, `.Content`, `.Views`) quand le serveur recevra le journal, la carte ou le commerce (J6).

### 0.2 — Câblage des modèles du CLI

Le CLI construit encore ses modèles un par un et passe par la surcharge `GameEngine(session, rules, gm, summarizer)`. À remplacer par un `IModelSet` construit depuis les options quand un quatrième rôle arrive (`Judge`, J1).

### 0.3 — En-tête léger des documents

`IDocumentStore.List` ne rend que l'id et la date : `GameHost.List` et `rpg play list` désérialisent encore chaque partie. L'en-tête (titre, personnage, aventure, tour) viendra avec `SqliteDocumentStore` (J6), où il a une colonne ; l'ajouter au contrat à ce moment-là. `GameHost.Store(systemId)` est le seul endroit du serveur qui choisit le stockage.

## 3. Jalon 1 — Clore la v1

Pas de refactoring au-delà du jalon 0 ; deux architectures nouvelles.

### Banc d'évaluation du MJ

Tout dans `Rpg.Game/Evaluation/`, bâti sur le joueur automatique (ne rien dupliquer de `AutoPlayer` / `AutoPlayRecorder`).

- **Cas** (`BenchCase`, JSON dans `systems/<Nom>/bench/`) : personnage prétiré, campagne ou aventure, graine, **suite fixe d'entrées du joueur**, nombre de tours. `ReplayPolicy : IAutoPlayerPolicy` rejoue ces entrées (les jets et les combats restent automatiques).
- **Mesures du moteur** : `AutoPlaySummary` est déjà la bonne base ; y ajouter le décompte par filet (noms de `GameEngine.FirstAnswerChecks`), les scènes franchies et les récompenses perdues. Aucune mesure ne doit dépendre du texte.
- **Juge** : `ModelRole.Judge` (un rôle de plus dans `ModelRole`), une grille `JudgeRubric` (scénario suivi, règles inventées, continuité, PNJ cohérents ; note bornée + citation de la transcription), réponse contrainte par schéma comme le reste. Le juge lit `GameHistory.Replay` et le contenu avec spoilers, jamais le prompt du MJ.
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

Posé le 2026-11-12 (détail dans `CLAUDE.md`) : l'horloge d'effets unique de la fiche SRD (`TimedEffect`, `CharacterSheet.Effects`, `SheetVersion` 2), le registre d'aptitudes activables et ses deux contextes (`Features/ActivatedAbilities`, `IRulesContext`, action `use_ability`), les tables aléatoires génériques (`Rpg.Core/Tables`), les étapes de voyage avec leur milieu, les événements en route et la lumière selon l'heure (`Terrain`, `JourneyStage`, `IPlayerCharacter.TravelEvents`, `IGameRules.AmbientLight`), la préférence d'Inspiration héroïque sur la fiche.

Ce qui en reste :

### Horloge d'effets : ce qui survit au combat (T9) — au jalon 4

`ActiveSpells`, `ItemEffects` et `ActiveConditions` restent les listes de ce qui est actif ; `Effects` ne porte que la durée et la fin. Un combat éteint encore tout ce qu'il modélise : quand un monstre infligera un effet plus long (poison d'une heure, J4), `AfterFight` devra le **verser** dans `Effects` (`WithLastingCondition(état, fin, minutes, source)` existe pour cela) au lieu de l'éteindre. `EffectEnd.Dawn` est lu par les repos mais rien ne le pose encore.

### Aptitudes activables : poursuivre la migration (T5) — jalons 2 à 5

Le registre porte 18 aptitudes de classe employées sur soi ; la commande de combat (mots qui la nomment, lecture de ce qui suit) et le bouton (libellé, aide) en sont dérivés (`FightCommands`, `Fight.UsableAbilities`). Trois ont leurs règles écrites contre `IRulesContext` et servent hors combat (Second souffle, Imposition des mains, Survivance) ; les quinze autres (`Features/FightAbilities.cs`) ne font que désigner la méthode de `Fight` qui les exécute (`FightCheck` / `FightRun`). À faire, dans cet ordre :

- **Aptitudes visant un adversaire** (Étincelle divine, Mains nues et Déluge de coups du Moine, Aval de la terre, Arme spirituelle, Caresse du vampire) : pas encore au registre, leurs boutons sont dans le groupe de chaque adversaire. Il faut `AbilityDefinition.TargetsEnemy` et, dans la vue, la même boucle que `UsableAbilities` par adversaire.
- **Tactique automatique** : `CombatTactics` et `CompanionTactics` appellent encore les méthodes de `Fight` une par une ; donner à la définition un score par défaut (`Worth(contexte)`) et boucler dessus.
- **Élargir `IRulesContext`** quand une aptitude en a besoin, pas avant : cibles adverses, infliger des dégâts, poser un état, jets de sauvegarde. Une aptitude quitte alors `FightAbilities` pour une vraie définition (`Feature`, `Cost`, `Run`). Les dettes de classes hors combat (Forme sauvage, Rage, Métamagie) demandent d'abord un état « aptitude active » hors combat, à poser dans `Effects` (`TimedEffect` « ability:<id> »).
- **Sorts `special`** : même voie, un gestionnaire par id enregistré au lieu de `case "haste":` répartis dans `Fight`, `FightSpells` et `CharacterEvaluator`. Pas commencé.

### Voyage, suite

- **Milieu des chemins improvisés** : `create_location` / `change_location` prennent `terrain` (fait) ; `link_locations` pas encore — un chemin créé par le MJ traverse le milieu du lieu atteint. Même paramètre à ajouter, et le milieu des lieux à montrer au MJ dans le prompt (aujourd'hui il ne le voit pas).
- **Montures et véhicules** : `IPlayerCharacter.TravelPaces` existe (allures ajoutées par le groupe, lues par le moteur à la construction) mais aucun système ne l'emploie ; le SRD n'a pas encore de montures dans son contenu. Passera sur `IPartyRules` au jalon 3.
- **Table tirée par le moteur plutôt que par le système** : `TravelEncounters` (SRD) tient les tables et l'ajustement au budget du groupe. Si un second système arrive, remonter dans le cœur la boucle « un tirage par tranche d'étape » et ne laisser au système que l'interprétation d'une ligne.

### Choix du joueur pendant une résolution

La préférence « garder / automatique » est sur la fiche (`CharacterSheet.KeepInspiration`). Reste le choix au cas par cas hors combat : un jet raté relançable devient un **choix en attente** (même canal que `PendingChoices`) avant que le résultat parte au MJ. Ne pas suspendre une résolution en plein combat (cela demanderait de rendre `Fight` réentrant) : en combat, d'autres préférences par personnage viendront au même endroit (Bouclier, Esquive instinctive).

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

**Sauvegarde** : `GameSession.Character` + `Companions` → `GameSession.Party` (liste de membres, le héros en tête). Migration de format (un pas de plus dans `SaveMigrations`). `Npc.Companion` reste dans le monde comme reflet du membre (c'est par le PNJ que le MJ le voit), tenu à jour par `Party`.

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

- Nouveau projet générique `Rpg.Storage` (`Microsoft.Data.Sqlite`, pas d'EF : peu de tables, pas de modèle objet), implémentation `SqliteDocumentStore` de `IDocumentStore`, qui gagne alors son en-tête léger (0.3). `Rpg.Server.Data` garde les comptes.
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

- Ce ne sont pas des `ILlmProvider` : `IImageProvider`, `ISpeechProvider`, `ITranscriptionProvider` dans `Rpg.AI`, rôles `ModelRole` correspondants.
- Protocole du pont : capacités par module (`chat`, `image`, `tts`, `stt`), nouveaux appels ; version incrémentée.
- Les fichiers vont dans `assets` (jamais dans le JSON de la partie), référencés par id depuis `Npc.ImageId` / `Location.ImageId`.
- Génération **après** le tour, sans le bloquer : file de tâches par partie (`IBackgroundTasks`), événement de hub `AssetReady`. Un échec ne casse jamais un tour.

### Modèle selon le tour, budget

- `IModelRouter.Choose(TurnKind)` consulté par `GmDialogue` (0.1 : la classe est extraite à ce moment) ; `TurnKind` calculé par le moteur (ouverture, début de scène, conclusion, combat narré, tour simple). Réglage par compte : un module par niveau, repli sur le MJ.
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
| D6 | Stockage abstrait | Dès le jalon 0 (fait) | Au début du jalon 6 |
