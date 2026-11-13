# Feuille de route — ORACLE

Jeu de rôle solo, jouable dans le navigateur et testable en ligne de commande. Un LLM tient le rôle de MJ ; un **moteur de règles déterministe** arbitre tout le reste. Plusieurs systèmes de règles possibles, un seul aujourd'hui : le **SRD 5.2.1** (CC-BY-4.0). **Bilingue français / anglais** avec les termes officiels de chaque version du SRD.

Cette page dit où en est le projet et ce qui reste à faire ; les points terminés en sortent. Le détail de ce qui est fait est dans `CLAUDE.md` (composants) et dans l'historique git (journal des phases 0 à 8 jusqu'au commit `fb1d7ca`, puis messages de commit ; les jalons cochés avant le 2026-11-11 sont dans l'historique de ce fichier).

## Principe directeur : le moteur arbitre, le LLM raconte

| Rôle | Responsable | Exemples |
|---|---|---|
| Règles, état, hasard | Moteur C# | jets de dés, CA, PV, emplacements de sorts, conditions, initiative, XP |
| Intention et narration | LLM (MJ) | décrire la scène, jouer les PNJ, demander un jet de Perception DD 15, déclencher un combat |
| Validation | Moteur | refuser un sort inconnu, borner un DD, vérifier qu'un monstre existe |

Le LLM ne calcule rien et ne modifie jamais l'état : il répond un JSON `{ narration, actions, … }` contraint par un schéma, que le moteur valide et résout.

## Décisions validées

1. **SRD 5.2.1** (règles 2024) : `systems/Srd521/docs/SRD_CC_v5.2.1.pdf` et `FR_SRD_CC_v5.2.1.pdf` font foi. Attribution obligatoire, pas de marque « D&D », **aucun contenu hors SRD**.
2. **Plusieurs systèmes de règles** : cœur générique dans `src/`, chaque système isolé dans `systems/<Nom>/` ([RULE_SYSTEMS.md](RULE_SYSTEMS.md)).
3. **Combat en zones** (au contact / proche / loin) par défaut ; **mode tactique sur grille** en option quand un plan existe (jalon 7), les zones restant le mode de repli.
4. **Modèles** : tout passe par `ILlmProvider`. Le serveur public ne fait tourner aucun modèle (sauf Server Test Model) : chaque joueur apporte le sien par le pont ORACLE ([SERVER.md](SERVER.md)).
5. **Contenu figé, état dynamique** : monde → campagne → aventure → scène, copiés dans la sauvegarde à la création de la partie. Contenu du système bilingue, contenu des joueurs monolingue.
6. **Utile aux petits modèles** : le moteur sélectionne le contexte et pose des filets déterministes ; les outils (MCP) ne sont qu'un bonus pour les modèles qui savent s'en servir.

## État au 2026-11-13 : prototype complet, règles transverses faites

| Domaine | Fait |
|---|---|
| Fondations | Dés et hasard seedable sérialisable, localisation FR/EN, multi-systèmes vérifié par tests d'architecture |
| Personnage SRD | Création (CLI et web), 4 prétirés, caractéristiques, compétences, conditions, épuisement, équipement en main / porté, lumière et vision, repos, **12 classes niveaux 1 à 5 avec leur sous-classe SRD**, dons (origine, généraux, styles, invocations), montée de niveau et choix en cours de partie |
| Magie | 123 sorts des niveaux 0 à 3 (8 listes), emplacements et magie de pacte, préparation, rituels, concentration, niveaux supérieurs, métamagie, sorts hors combat et en combat |
| Règles transverses | Consommables (potions, acide, feu grégeois, eau bénite, huile, antidote, poison, trousse de soins), dangers hors combat (`hazard` : pièges, chutes, poisons, asphyxie, froid et chaleur, maladies et malédictions ; sur un personnage ou le groupe ; 0 PV et mort hors combat), soins d'un PNJ (`heal`), tests d'outils, Inspiration héroïque, temps de jeu (jour et heure, effets décomptés sur une seule horloge, heure qui règle la lumière à ciel ouvert), voyage (allures, marche forcée, nuits en chemin, allure maximale et distance de rencontre par milieu, rencontres en route par milieu — embuscade, adversaires repérés que le joueur évite ou attaque par surprise, pourparlers —, vigilance selon l'heure et la lumière portée, orientation et recherche de nourriture jouées par le moteur, rations et malnutrition, montures au galop, traversées en bateau de jour comme de nuit, durée d'un saut sans chemin connu), munitions décomptées à la pièce et à moitié récupérées, armes lancées ramassées, durée des torches et des lampes (huile, remplies à la demande), lanterne à capote, aptitudes de classe hors combat (Imposition des mains, Second souffle, Survivance, Étincelle divine, Forme sauvage, Rage, Métamagie), artisanat et parchemins de sort, Inspiration héroïque au choix |
| Combat | Zones relatives au groupe, économie d'action, attaques et sorts, conditions, Lutte, Bousculade, Soutien, Furtivité et Observation, Influence, Intention, Étude, Assommer, abris (partiel, supérieur, total), mort et jets contre la mort, tactique déterministe des monstres (qui agrippent, étreignent, engloutissent, se cachent par Fuite agile ou lancent des sorts — Contresort des personnages en Réaction ; tour automatique qui lance les flasques), Pacte de la lame lié à une arme et Lame assoiffée, Esprits gardiens qui ralentissent, 33 blocs de stats de FP 0 à 4, budget de rencontre SRD ; **compagnons** (autres personnages du joueur, jusqu'à 3) qui combattent avec une tactique scriptée et agissent hors combat (`by`) |
| MJ | Réponse JSON contrainte, actions génériques (monde, PNJ, lieux, objets, groupe) et SRD, champs de décision obligatoires (`scene`, `check`, `fight`, `rest`, `rewards`, `intents`, `remaining`, `suggestions`), corrections et filets de continuité, narration en streaming |
| Mémoire | Monde structuré (lieux hiérarchiques et reliés, PNJ qui savent et se souviennent, faits rattachés, objets laissés dans les lieux), sélection du contexte par mention, mémoire hiérarchique (condensation des scènes et chapitres, souvenirs), serveur MCP du monde |
| Contenu | Monde `willow-vale`, campagne `willow-vale-chronicles` (5 aventures, niveaux 1 à 5, objets portés par les PNJ, récompenses prévues, pièges) ; création par chatbot (consigne + import), MCP de création, génération par un modèle auteur, révisions, éditeur de formulaires, bibliothèque, import / export en paquets |
| Applications | CLI `rpg` (dont le joueur automatique et son rapport), serveur + client Blazor, comptes sur invitation (SQLite), pont `oracle-bridge` (Claude Code, Codex, LM Studio, Ollama, Anthropic, OpenAI-compatible), ORACLE Server (publication, sauvegardes, activité), serveur blindé |

Parties réelles : la campagne a été jouée de bout en bout avec Claude Haiku (sauf le siège final) et en grande partie avec Qwen3-14B ; le suivi du scénario est bon avec Claude, encore fragile avec un modèle local (détail : [GM_ISSUES.md](GM_ISSUES.md)).

## Couverture du SRD 5.2.1

| Partie du SRD | Dans le jeu | Manque |
|---|---|---|
| Espèces (9) | Humain, Nain, Elfe, Halfelin | Drakéide, Gnome, Goliath, Orc, Tieffelin |
| Historiques (4) | Les 4 | — |
| Classes (12) et sous-classes SRD | Niveaux 1 à 5 | Niveaux 6 à 20 ; **multiclassage** |
| Dons | Origine, généraux du niveau 4, styles de combat, invocations d'Occultiste | Faveurs épiques (niveau 19) ; Doué limité aux compétences |
| Sorts (≈ 340, niveaux 0 à 9) | 123, niveaux 0 à 3 | ≈ 220 : le reste des niveaux 0 à 3, puis les niveaux 4 à 9 |
| Équipement | Armes, armures, équipement d'aventurier, outils (Avantage avec une compétence maîtrisée qui s'y applique), paquetages ; consommables (acide, feu grégeois, eau bénite, huile, antidote, poison standard, trousse de soins ; flasques lancées sur un objet) ; montures (galop en voyage) ; artisanat (objets ordinaires par outil, potions de guérison, parchemins de sort) | Véhicules à acheter, combat monté, harnachement |
| Objets magiques (≈ 250) | Potions de guérison (4 degrés), parchemins de sort (un par sort, lus en combat et hors combat, écrits par l'artisanat) | Tous : autres potions et parchemins d'abord, puis armes / armures +N, objets merveilleux, harmonisation, charges |
| Monstres (≈ 330 blocs) | 33, FP 0 à 4 | ≈ 300, jusqu'au FP 30 : actions légendaires, d'antre, incantation des monstres au-delà des trois sorts joués (Injonction, Immobilisation de personne, Rayon empoisonné), souffles et recharges, capacités aujourd'hui « texte seulement » (paralysie, absorption de vie, possession…) |
| Règles du jeu | Tests (dont tests d'outils), sauvegardes, conditions, repos, Inspiration héroïque, combat (Attaque, Pointe, Désengagement, Esquive, Utilisation, attaques d'Opportunité, Lutte et Bousculade, Soutien, Furtivité et Observation, Influence, Intention, Étude, Assommer et premiers secours, abris ; monstres qui agrippent, engloutissent ou se cachent) | Effets de taille, jeu sur quadrillage (jalon 7) |
| Dangers et environnement | Lumière et vision ; dangers hors combat (action `hazard` : pièges du SRD — deux écrits dans les aventures —, chute, poisons, asphyxie, froid et chaleur extrêmes, maladies et malédictions jusqu'à guérison ; dégâts, JS, états, Épuisement, 0 PV et mort, sur un personnage ou tout le groupe) ; soins par un PNJ (`heal`) ; voyage (allures, marche forcée, nuits en chemin, tableau « Environnements de voyage » complet — allure maximale, distance de rencontre, orientation (s'égarer) et alimentation jouées par le moteur, DD d'observation donné au MJ —, rencontres en route tirées de tables par milieu — tables propres au jeu, le SRD n'en donne pas —, surprise et Discrétion du groupe selon l'allure, l'heure et la lumière, montures (double distance la première heure du jour), voie d'eau ; rations et malnutrition) et temps de jeu (effets en heures décomptés, nuit à ciel ouvert) | Effets propres à chaque poison (Inconscient tant qu'Empoisonné…), montures en combat, déshydratation, vitesse propre de chaque bateau |

## Plan vers l'application complète

L'ordre suit les dépendances : d'abord clore la v1 avec le banc d'essai automatique, ensuite les règles transverses et le groupe en combat (le moteur actuel suppose le héros seul à bien des endroits, et les hauts niveaux en dépendent), puis le contenu et les niveaux par tranches, chaque tranche se terminant par une campagne jouable. Le jalon 8 (outils du jeu solo) ne dépend que du cœur et peut avancer en parallèle.

### Jalon 1 — Clore la v1 (niveaux 1 à 5)
Objectif fixé le 2026-11-06 : `willow-vale-chronicles` jouable de bout en bout avec chacune des 12 classes, par un joueur qui suit les propositions du MJ, avec Qwen3-14B comme avec Claude.

- [ ] **Passe du joueur automatique** : lancer les 12 classes avec Qwen3-14B et avec Claude (`rpg play auto --characters …`), puis avec un compagnon (rapport à compléter : actions des compagnons, PV du groupe)
- [ ] **Équilibre** : simulation des combats prévus des aventures 2 à 5 par classe (comme pour le niveau 1) ; scénario scripté par aventure (`ClassScenarioTests`)
- [ ] **Siège de `harvest-requiem`** : trop dur seul (5 morts-vivants contre le PJ, les gardes ne combattent pas) — vagues allégées en attendant les accompagnants en combat (jalon 3) ; issue de défaite écrite
- [ ] **Limitations du MJ** : problèmes ouverts des parties réelles, corrections à vérifier, fournisseurs jamais essayés → [GM_ISSUES.md](GM_ISSUES.md)
- [ ] **Banc d'évaluation du MJ** : un jeu de parties de référence (mêmes entrées du joueur, même graine) rejoué sur chaque modèle, noté par des mesures du moteur (corrections, filets, actions refusées, scènes franchies, récompenses perdues) et par un modèle juge sur la transcription (scénario suivi, règles inventées, continuité, PNJ cohérents) ; tableau comparatif par modèle et par version du prompt, pour chiffrer [GM_ISSUES.md](GM_ISSUES.md) et détecter les régressions du prompt
- [ ] Scènes générées par l'IA auteur quand le joueur sort du cadre de l'aventure (avec récompenses bonus)
- [ ] **Finitions** : reprise d'une partie longue (CLI, web), messages d'erreur du modèle compréhensibles, guide de prise en main (installer le pont et un modèle, créer un personnage, lancer la campagne)

### Jalon 2 — Règles transverses
Terminé le 2026-11-13 (voyage, outils et objets, artisanat, aptitudes activables, dettes de classes) : détail dans `CLAUDE.md` et les messages de commit ; ce qui reste de son architecture (horloge d'effets après un combat, migration des aptitudes hors de `Fight`) est dans [ARCHITECTURE.md](ARCHITECTURE.md).

### Jalon 3 — Groupe du héros et alliés en combat
Aujourd'hui les zones sont relatives au groupe, qui se déplace en bloc derrière le héros, et seuls le héros et ses compagnons combattent de son côté. Il faut des créatures alliées pour les invocations des hauts niveaux, les compagnons de classe et les PNJ du groupe.

- [ ] **Groupe du héros** (refactoring, préalable aux alliés) : aujourd'hui le groupe existe en trois morceaux qui ne se parlent pas — les compagnons du moteur (`GameEngine._companions`, `ActorOf`), le groupe du SRD (`Srd521PlayerCharacter._party`, posé par `JoinCompanions`) et le monde (`Npc.Companion`, `Npc.Following`, `WorldState.Party`) — et tout ce que le moteur demande à `IPlayerCharacter` ne porte que sur le héros. Chaque règle qui dépend du groupe doit donc y penser une par une (bug du 2026-11-10 : la lampe allumée par Mira n'éclairait pas le héros ; la lumière, les fiches compactes, le budget de rencontre et les filets `MissedIntent` passent déjà par le groupe du SRD, à reprendre dans l'objet commun).
  - Deux notions distinctes :
    - **Membres** (le héros, ses compagnons) : solidaires, avec une fiche de personnage complète ; ils voient avec les lumières de tous, se reposent ensemble, combattent ensemble, gagnent des PX ; la défaite est celle du groupe.
    - **Accompagnants** (PNJ qui suivent : Tobie, les gardes qui se battent une fois au côté du héros) : PNJ du monde sans fiche de personnage, au plus une créature ; ils peuvent porter une lumière ou un objet, combattre ponctuellement (joués par la tactique, jamais commandés comme un membre), fuir ou mourir sans que le groupe perde, et partir quand l'histoire le veut.
  - Cible : un objet `Party` dans le cœur (`Rpg.Game`) construit par le moteur — membres (`IPlayerCharacter` + id de compagnon + PNJ), accompagnants (PNJ) — passé au système à la place de `JoinCompanions` ; requêtes communes : membres vivants, qui est nommé dans une proposition du joueur (aujourd'hui `Srd521PlayerCharacter.Clauses`), acteur d'une action (`by`), perception à tous ; les questions « situation » (`Situation`, `SuggestedInputs`, `MissedIntent`, `CarriedItems`, lumière) posées au groupe, pas au héros.
  - Côté membres :
    - [ ] Objets : `CarriedItems`, `leave_item`, `pick_up_item`, `give_item`/`take_item`, l'argent et les filets de continuité (`ContinuityChecks`, `ItemAlreadyHeld`) ne connaissent que le héros — un objet du sac de Mira ne peut être ni posé ni donné, un objet ramassé va toujours au héros ; échanges entre membres
    - [ ] Vision : un membre qui a Vision dans le noir voit quand le héros ne voit rien — dire au MJ qui voit quoi (ligne « Vision » du groupe), pas seulement le héros
    - [ ] Tests : qui fait le test quand le joueur ne le dit pas (le meilleur du groupe ? chacun pour la Discrétion ?) ; Perception passive du groupe
    - [ ] Dégâts, états et pièges hors combat : sur quel membre quand le MJ ne le dit pas
    - [ ] PX et montée de niveau des compagnons (choix automatiques), part des PX
    - [ ] Web : la fiche et le panneau Compagnons disent ce qui vaut pour le groupe (lumière, repos) ; tactique modifiable depuis la CLI en jeu
  - Côté accompagnants :
    - [ ] Lumière portée par un PNJ qui suit (`Npc` + source de lumière, action du MJ) comptée dans la vision du groupe et en combat
    - [ ] Accompagnants en combat : PNJ qui suit avec une créature → allié ponctuel joué par la tactique, hors de la défaite du groupe ; gardes de `harvest-requiem`
    - [ ] Budget de rencontre : un accompagnant qui combat compte-t-il ? (sans doute à moitié, à régler avec l'équilibre)
    - [ ] PNJ du monde ou recrutés en jeu qui deviennent compagnons (fiche générée)
- [ ] **Positions par créature** : chaque combattant a sa zone par rapport aux autres (groupes de mêlée), plutôt que « distance au groupe » ; positions séparées dans le groupe, zones d'effet, allonge, Briseur de hordes, Mot de guérison de groupe sur plusieurs cibles ; préalable au mode tactique sur grille (jalon 7)
- [ ] **Aptitudes qui visent un allié** : Bénédiction, Aide, Inspiration bardique, Lien de protection…
- [ ] **Compagnons de classe et invocations** : Fidèle destrier, Compagnon sauvage, Arme spirituelle comme créature, puis les invocations des niveaux supérieurs (Invocation d'animaux, Animation des morts…)
- [ ] Moral et fuite des monstres (fin du combat sans mort, en dehors de l'Influence)

### Jalon 4 — Contenu SRD complet pour les niveaux 1 à 5
- [ ] **Espèces** : Drakéide (souffle, résistance), Gnome, Goliath, Orc, Tieffelin — avec leurs sorts de lignage
- [ ] **Sorts** restants des niveaux 0 à 3 (≈ 30)
- [ ] **Monstres** jusqu'au FP 5 (bestiaire complet de ces FP, animaux compris) ; capacités « texte seulement » modélisées quand le moteur le permet (paralysie, absorption de vie, souffles avec recharge)
- [ ] **Objets magiques** courants et peu courants : potions, parchemins de sort, armes / armures / boucliers +1, baguettes à charges, harmonisation (3 objets) ; récompenses des aventures et trésors
- [ ] **Multiclassage** (prérequis, maîtrises gagnées, emplacements combinés)
- [ ] Deuxième campagne livrée (niveaux 1 à 5, autre région du monde ou autre monde) écrite avec les outils de création, pour éprouver le contenu

### Jalon 5 — Niveaux 6 à 20, par tranches
Chaque tranche ajoute les aptitudes de classe, les sorts, les monstres des FP correspondants et une campagne courte pour la jouer ; elle se termine par une passe du joueur automatique.

| Tranche | Niveaux | Sorts | Monstres | Nouveautés du moteur |
|---|---|---|---|---|
| 5a | 6 à 10 | niveaux 4 et 5 | FP 5 à 10 | Attaque supplémentaire des demi-lanceurs, invocations, vol et téléportation narratifs, résurrection |
| 5b | 11 à 15 | niveaux 6 à 8 | FP 11 à 17 | Actions légendaires et d'antre, monstres lanceurs de sorts, Arcanum mystique |
| 5c | 16 à 20 | niveau 9 | FP 18 à 30 | Faveurs épiques, Souhait (encadré), aptitudes du niveau 20 |

- [ ] 5a — niveaux 6 à 10
- [ ] 5b — niveaux 11 à 15
- [ ] 5c — niveaux 16 à 20

### Jalon 6 — Application complète
- [ ] **Persistance SQLite** des parties, personnages et contenus (aujourd'hui fichiers JSON par compte) ; migration des sauvegardes existantes
- [ ] **ORACLE en local, sans serveur à monter** : une installation unique pour jouer seul chez soi (serveur embarqué sur `localhost`, compte local sans invitation ni mot de passe, détection de LM Studio / Ollama / Claude Code / Codex sans passer par le pont, mise à jour) ; le serveur public reste pour jouer à distance
- [ ] Comptes : suppression par le joueur (confirmée par mot de passe), invitations par e-mail (SMTP réglé dans ORACLE Server)
- [ ] ORACLE Server et pont sous macOS / Linux ; trousseau du système pour `SecretProtector` hors Windows
- [ ] Outils MCP du monde pour Claude Code (et Codex) via le pont ; serveur MCP de création en HTTP sur le serveur (`ModelContextProtocol.AspNetCore`, authentification par compte)
- [ ] Retirer la page web `/admin` (remplacée par l'onglet Activité d'ORACLE Server)
- [ ] **Journal du joueur** : quêtes (actives, closes, notes), codex des PNJ rencontrés (attitude, ce qu'ils ont dit, liens), lieux connus, chronologie des chapitres et des scènes (résumés), notes libres du joueur ; **carte du monde** tracée depuis les lieux connus et leurs liens (graphe, régions emboîtées, trajets), cliquable pour `travel`
- [ ] **Commerce** : achat et vente aux prix du SRD (marchands du contenu avec leur inventaire et leur bourse, revente à moitié prix, marchandage par un test), actions du MJ validées par le moteur au lieu de `give_item` + `take_money` à la main ; services (auberge, soins d'un temple, transport)
- [ ] **Compendium dans l'application** : sorts, monstres, objets, dons, classes et règles du système consultables et cherchables dans les deux langues (depuis le catalogue chargé), liens depuis la fiche, le combat et le journal des jets
- [ ] **Image et son** (optionnels, modèles du joueur par le pont) : portraits des PNJ et du personnage, illustrations des lieux et des scènes (générées une fois, gardées dans la sauvegarde) ; narration lue à voix haute (synthèse vocale locale ou en ligne, voix par PNJ), saisie vocale ; nouveaux rôles de modèle dans `IAccountModels`
- [ ] **Accessibilité et mobile** : lecteur d'écran (rôles ARIA, narration annoncée), navigation au clavier, taille du texte et contraste réglables, page de jeu utilisable sur téléphone (panneaux repliables), application installable (PWA)
- [ ] **Modèle choisi selon le tour** : un modèle rapide ou bon marché pour les tours simples (exploration, dialogue court) et un plus fort pour les moments importants (début de scène, fin d'aventure, combat narré), choisi par le moteur ; budget de jetons par partie et par jour, suivi du coût par partie pour les fournisseurs payants
- [ ] Éditeur de contenu : listes déroulantes pour les références (lieux, PNJ, créatures) au lieu d'ids à taper
- [ ] Export / partage d'une partie (récit lisible)
- [ ] **Contenu généré** : donjons, tables aléatoires SRD (rencontres, butin, PNJ, noms)
- [ ] Plus tard : conversion d'un monde d'un système de règles à un autre, second système de règles

### Jalon 7 — Mode tactique sur grille
Combats joués case par case, comme un tactical RPG : plan fourni par l'aventure (ou généré par le modèle auteur), déplacements et actions **entièrement arbitrés par le moteur** selon les règles « Jeu sur quadrillage » / « Playing on a Grid » du SRD (case de 1,50 m / 5 ft, Vitesse en cases, terrain difficile = 2 cases, diagonales sans couper l'angle d'un mur, portée comptée par le plus court chemin). Le MJ ne place ni ne déplace rien : il raconte, comme aujourd'hui. Le mode zones reste le repli (pas de plan, modèle ou joueur qui n'en veut pas), et un combat en cours ne change pas de mode.

Architecture : un **cœur tactique générique** (`src/`, sans aucune règle de système) — grille, terrain, murs et portes, lumière par case, occupation, chemins, ligne de vue, gabarits de zones — et des **règles de grille par système** (`IGameRules` / un contrat dédié, à définir à l'étape 1 : coût d'entrée d'une case, espace occupé selon la taille, allonge, traversée des espaces, abris, attaques d'Opportunité). Prérequis : **positions par créature** et **groupe du héros** du jalon 3 (une position par combattant, plus de « distance au groupe »).

- [ ] **7.1 — Cœur tactique générique** : `TacticalMap` (cases, terrain : normal / difficile / infranchissable / eau…, murs sur les bords ou pleins, portes ouvertes / fermées, hauteur éventuelle, lumière par case = `LightLevel`), occupation (créatures, objets posés), distances et chemins (A* avec coût fourni par le système, diagonales, angles), ligne de vue et abri par lancer de rayons (coins de case), gabarits de zones (Cône, Cube, Cylindre, Émanation, Ligne, Sphère : cases touchées depuis un point d'origine) ; sérialisation dans la sauvegarde ; tests d'architecture (aucune référence à un système) et tests unitaires des chemins, de la vue et des gabarits
- [ ] **7.2 — Plans dans le contenu** : format JSON d'un plan (légende de caractères lisible pour les IA auteurs et les humains, ou liste de rectangles), rattaché à un lieu du monde (`SettingLocation.Map`) ou à un combat prévu (`AdventureEncounter.Map`), avec zones de départ du groupe et des adversaires, éléments nommés (autel, porte, fosse) et lumière ; validation (taille bornée, zones de départ atteignables, références) ; plans des combats prévus des 5 aventures de `willow-vale-chronicles` ; bibliothèque (aperçu du plan avec spoilers) et éditeur de formulaires
- [ ] **7.3 — Règles de grille du SRD** : déplacement case par case (Vitesse, Pointe, terrain difficile, se relever, ramper, nager / grimper à demi-vitesse), taille et espace (Grand = 2×2, Très grand = 3×3…), allonge (1,50 m, 3 m), traverser l'espace d'un allié ou d'une créature de deux tailles d'écart (pas d'arrêt dedans), attaques d'Opportunité en quittant l'allonge, Désengagement, abris des murs et des créatures (partiel, supérieur, total), portées normale / longue et Désavantage au contact pour les attaques à distance, lumière et Ténèbres par case, zones des sorts par gabarit (Boule de feu, Mains brûlantes, Éclair, Esprits gardiens qui suivent le lanceur), Lutte et Bousculade avec vraie poussée, cases de chute (fosses : `hazard`) ; le combat en zones et le combat sur grille partagent la résolution des attaques, sorts et états (seule la géométrie change)
- [ ] **7.4 — Tactique déterministe sur grille** : monstres (chemin vers la meilleure cible, contourner, rester hors d'allonge pour les tireurs, fuir, utiliser les abris, gabarits de zone placés au mieux), membres dont le joueur délègue le tour et accompagnants (`CompanionTactics` : protéger le héros, se placer pour soigner, ne pas se gêner), tour automatique (`auto`) d'un membre ; simulations d'équilibre grille contre zones sur les combats prévus
- [ ] **7.5 — Contrôle du groupe** : sur la grille, **le joueur commande tous les membres** (le héros et ses compagnons : déplacement case par case, actions, sorts, objets, à leur tour d'initiative), avec un bouton « tour automatique » par membre et une option de partie pour déléguer un compagnon à sa tactique ; **les accompagnants** (PNJ qui suivent, gardes, invocations sans fiche) **sont toujours joués automatiquement** par la tactique déterministe, jamais commandés ; la fiche, les ressources et les boutons montrés sont ceux du membre dont c'est le tour
- [ ] **7.6 — Moteur de partie** : `start_combat` sur la carte de la scène ou du lieu (placement selon les zones de départ, la distance et la surprise demandées), combats repris contre les survivants à leur place, sauvegarde des positions (`FightState`), lignes du journal et moments décisifs qui disent où (« Grisk recule derrière l'autel ») pour la narration du MJ ; compte rendu au MJ avec la situation finale ; option de partie « combat tactique » (CLI, web, joueur automatique)
- [ ] **7.7 — Interface web** : plan dessiné (Blazor, SVG ou canvas), jetons des combattants (membre actif mis en évidence), cases atteignables surlignées selon le mouvement restant, chemin prévu et attaques d'Opportunité annoncées avant de valider, cibles à portée et en vue, aperçu des gabarits de sort, brouillard (cases hors de vue), panneau de rencontre existant à côté ; commandes envoyées au moteur comme aujourd'hui (`move <case>`, `attack <cible>`…) ; CLI : plan en texte (ASCII) et commandes de déplacement par coordonnées
- [ ] **7.8 — Plans générés** : le modèle auteur produit le plan d'un combat prévu ou d'un lieu (consigne + schéma, validation et corrections comme pour le reste du contenu) ; pour un combat improvisé sans plan, plan tiré de gabarits procéduraux selon le type de lieu (clairière, couloir, salle, pont, grotte) et sa description, sinon repli en zones
- [ ] **7.9 — Après** : hauteur et vol (combat en trois dimensions simplifié), créatures qui se cachent derrière les obstacles, terrain qui change en combat (porte enfoncée, feu qui se propage, Toile d'araignée, Nappe de brouillard), invocations placées sur la grille, second système de règles sur le même cœur

### Jalon 8 — Outils du jeu solo
Ce qu'une table apporte et qu'un joueur seul face à un LLM n'a pas : de la surprise que le MJ ne choisit pas, un monde qui bouge sans lui, des limites posées d'avance et le droit de revenir sur une erreur. Tout est générique (cœur), le système ne fournit que ses réglages (létalité, difficulté).

- [ ] **Oracle solo** : le joueur pose une question fermée (« Le garde est-il corrompu ? », bouton ou préfixe `?`), le MJ (ou le joueur) en donne la probabilité (certain, probable, incertain, improbable…), le moteur tranche aux dés — oui / oui, et… / oui, mais… / non, mais… / non / non, et… — et le MJ doit raconter avec cette réponse (champ du prompt + filet : la narration ne contredit pas la réponse) ; réponse notée comme fait. **Événements aléatoires** : à certains tours (double sur l'oracle, début de scène), le moteur tire un événement (PNJ qui agit, menace qui avance, nouvel élément, retournement) sur des tables génériques et le donne au MJ à intégrer ; **facteur de tension** qui monte quand tout réussit au personnage et rend les surprises plus probables. Contre le défaut principal des LLM en MJ : trop complaisants, histoire sans surprise
- [ ] **Menaces et horloges** : factions et menaces du monde (contenu : `SettingFaction` + objectifs en étapes, ou créées par le MJ) avec une horloge qui avance avec le temps de jeu et les échecs du personnage, que le joueur agisse ou non ; étape franchie = fait du monde et événement donné au MJ (village attaqué, rituel achevé) ; **réputation** par faction (actions du MJ validées, bornées), lue par les PNJ de la faction (attitude de départ) ; montrées au MJ, pas au joueur sauf ce qu'il sait
- [ ] **Séance zéro** : à la création de la partie, le joueur règle le ton (sombre, héroïque, léger), les limites de contenu (lignes = jamais, voiles = hors champ ; liste prête + texte libre, dans le prompt du MJ et vérifiées par un filet), la létalité (mort permanente / héros mis hors combat puis capturé, laissé pour mort… / mode histoire), la difficulté des combats (budget de rencontre bas / moyen / élevé), le rythme (combats, exploration, dialogue) ; modifiables en cours de partie ; signal « carte X » en jeu (le MJ réécrit la dernière narration en évitant le sujet)
- [ ] **Retour arrière et embranchements** : annuler le dernier tour (état, hasard et mémoire revenus à l'avant), régénérer une narration sans toucher à l'état (même actions, autre texte), points de sauvegarde nommés et parties dérivées depuis l'un d'eux ; s'appuie sur le journal d'événements et l'état du hasard (instantané avant chaque tour, borné) ; option « mode de fer » sans retour arrière ; à faire après ou avec la persistance SQLite (jalon 6)
- [ ] **Mémoire corrigeable par le joueur** : voir ce que le MJ sait de la partie (faits, notes des PNJ, résumés des scènes et chapitres, chronique) et corriger un fait faux, supprimer une note, réécrire un résumé (retcon) ; chaque correction journalisée (événement) et montrée au MJ comme vérité ; lié au journal du joueur (jalon 6)
- [ ] **Options de campagne** (choisies à la création de la partie, comme la séance zéro, et gardées dans la sauvegarde ; une campagne ou une aventure écrite peut en demander une) :
  - [ ] **Isekai** : le personnage vient du monde moderne et en a la connaissance (sciences, techniques, histoire, culture) sans en avoir les objets ; consigne du MJ (les PNJ réagissent à ses idées et à son vocabulaire étranges, rien de moderne n'existe dans le monde, ce que le personnage sait faire reste borné par les règles : une idée moderne passe par un test, un outil ou l'artisanat, jamais par un effet gratuit) ; arrivée racontée comme ouverture de la partie (historique dédié ou note d'origine sur la fiche), ce qu'il a révélé du monde moderne noté comme faits ; consigne des IA auteurs pour écrire une campagne isekai
  - [ ] **Contenu adulte (NSFW)** : désactivé par défaut et réservé aux comptes dont l'âge est vérifié (majorité attestée et vérifiée selon la loi du pays du serveur ; ORACLE Server l'active pour tout le serveur, puis compte par compte) ; ne fonctionne qu'avec un modèle choisi par le joueur dont les conditions d'utilisation l'autorisent (modèle local ou fournisseur qui le permet, déclaré par le joueur dans le pont ; jamais Server Test Model ni un fournisseur qui l'interdit) ; consigne du MJ dédiée, limites de la séance zéro toujours appliquées ; **interdits absolus quel que soit le réglage**, posés par le moteur dans le prompt et vérifiés par un filet : aucun contenu sexuel impliquant un mineur ou un personnage d'apparence enfantine, aucun contenu sexuel non consenti ; contenu des joueurs marqué adulte, jamais montré ni exporté vers un compte sans l'option

### Jalon 9 — Exploration structurée
Après le jalon 7 (les plans servent aussi hors combat).

- [ ] **Donjon salle par salle** : plan du lieu (jalon 7) parcouru hors combat — portes (fermées, verrouillées, coincées), fouilles et pièges par salle, lumière et sources qui s'épuisent, temps compté (tours de 10 minutes), rencontres errantes ; le MJ décrit la salle, le moteur tient le plan, ce qui a été vu et fouillé
- [ ] **Exploration d'une région** : carte de la région en cases ou en hexagones (contenu ou généré), terrain et allure, orientation et risque de se perdre, recherche de nourriture, rencontres par milieu (avec le voyage du jalon 2), lieux découverts en chemin ajoutés au monde

## Simplifications connues (à garder en tête)

- **Combat** : Allonge = 1,50 m ; repousser = passer d'« au contact » à « proche » ; le groupe se déplace en bloc derrière le héros ; les monstres cessent d'attaquer un personnage à 0 PV ; lanterne sourde et à capote traitées comme des sources rayonnantes ; une source posée au sol reste à l'emplacement du PJ pendant tout le combat ; un membre du groupe agrippé par un monstre empêche tout le groupe de reculer ; Intention = une seule attaque ou un sort visant un adversaire (lancé par une action, sans Concentration propre), déclenchée par un adversaire qui arrive au contact ou qui attaque ; le tour automatique prend l'Intention quand rien n'est à portée, jamais l'Étude (sans effet mécanique) ; un personnage englouti n'est ni soigné ni visé de l'extérieur par les monstres, mais les sorts de soin du groupe l'atteignent encore ; Étude d'une créature : DD 10 + FP (le SRD n'en fixe pas), une fois par sorte de créature et par combat ; premiers secours d'un adversaire assommé laissés au MJ (`request_check` Médecine DD 10) ; tout ce qu'un combat modélise dure au plus une minute et prend fin avec lui (un futur effet plus long, comme le poison d'une heure d'un monstre, devra être noté comme état durable).
- **Dangers** : les états d'un danger durent jusqu'au prochain repos court (1 h au plus) ou long (8 h au plus), ou jusqu'à guérison ; effets d'un poison liés à son état (Inconscient tant qu'Empoisonné, Vitesse réduite de la torpeur, JS répétés de la teinture pâle) racontés par le MJ.
- **Repos** : interruptions et délai de 16 heures laissés au MJ ; Prière de guérison sans les bénéfices du Repos court.
- **Sorts narratifs** (sans mécanique) : Communication avec les morts, Lumière du jour, Vol, Petite hutte, Dissipation de la magie, Délivrance des malédictions, Silence, Déblocage, Flammes, Tempête de neige… ; Sort prévenant et Sort subtil sans effet ; Fou rire et Nuage nauséabond simplifiés.
- **Classes** : Savoir primal sans tests de Force ; arme de pacte : type de dégâts d'origine (pas de nécrotique, psychique ou radiant au choix), lien qui ne se rompt qu'à un nouveau lien ; Forme sauvage hors combat sans Regain sauvage ; Rage hors combat de 10 minutes, finie avec le combat suivant ; Métamagie hors combat : Sort étendu, subtil et ample seulement ; Esprits gardiens : 3 m de plus pour entrer au contact, Vitesse réduite de moitié pour un adversaire qui commence son tour au contact ; Contresort lancé automatiquement par le premier membre qui le peut, contre tout sort de niveau 1 ou plus ; Savoir du Chasseur sans résistances ; Briseur de hordes sur un adversaire à la même distance ; Esquive instinctive toujours sur la première attaque qui touche ; tour automatique sans Frappe malicieuse ; terrain du Cercle fixe ; la Bête de Forme sauvage ne remplace ni les valeurs physiques ni les JS ; Style de combat non échangeable ; emplacement créé par l'Ensorceleur = emplacement regagné.
- **Objets** : objets hors catalogue = « objets de l'histoire » (nom seul, sans poids ni règles) ; Inspiration héroïque dépensée automatiquement au premier test ou JS raté, sauf si le joueur la garde ou demande à choisir (hors combat seulement ; une relance perd l'Assistance déjà dépensée) ; compétences qui s'appliquent à un outil choisies par le jeu (le SRD n'en nomme pas) ; artisanat : matières premières supposées disponibles (le MJ décide en émettant `craft`), un seul aide, un parchemin lu avec le DD et le bonus d'attaque du lecteur (pas ceux du tableau des parchemins), prix des parchemins de niveau 2 et plus = deux fois leur coût d'écriture ; une flasque lancée sur un objet : dégâts lancés, l'objet cède selon le MJ ; une lampe ou une lanterne est possédée pleine ; une seule torche entamée à la fois ; munitions : la moitié récupérée après un combat gagné, rien après une fuite ou une défaite, armes lancées perdues de même.
- **Voyage** : un tirage de la table du milieu par tranche de 4 heures d'étape (4 au plus par étape) ; une rencontre arrête le voyage au lieu atteint par l'étape ; effectifs ramenés au budget Modéré du groupe, une créature trop forte ne laisse que ses traces ; nuit = Ténèbres de 21 h à 5 h dans tout lieu à ciel ouvert (pas de lune) ; vigilance : Pénombre −5, Ténèbres −10 à la Perception passive (sauf Vision dans le noir), une lumière portée hors du plein jour empêche de passer inaperçu ; orientation : un test de Sagesse (Survie) du meilleur guide par étape vers un lieu jamais visité hors route et localité, échec = moitié de l'étape en plus (1 h au moins) ; alimentation : un test le soir à allure normale ou lente, sinon une Ration par membre, aucune nourriture n'est comptée hors voyage, l'eau n'est pas comptée ; arctique : allure normale au plus (pas de skis) ; montures : la première heure de chaque jour au galop quand chaque membre a sa monture, jamais en marche forcée ; bateau : la durée écrite sur le lien, en journées entières, sans allure ni orientation ni alimentation (repas à bord) ; véhicules terrestres sans effet sur l'allure (règle du SRD).
- **Modèles** : voir [GM_ISSUES.md](GM_ISSUES.md).

## Stratégie de test

| Niveau | Outil | Modèle requis ? |
|---|---|---|
| Règles unitaires | xUnit, dés seedés ou `IRandomSource` scripté | Non |
| Scénarios (exploration, combat, aventure par classe) | `ScriptedProvider` + graine → journal d'événements golden | Non |
| Équilibre | Simulation de combats (N graines × classes) | Non |
| Parties longues | Joueur automatique + rapport | Oui |
| Qualité du MJ par modèle | Banc d'évaluation (jalon 1) : parties de référence rejouées, mesures du moteur + modèle juge | Oui |
| Contrat MJ | Parties réelles relues | Oui |

## Risques

| Risque | Parade |
|---|---|
| Petit modèle local : JSON invalide, règles inventées, scénario mal suivi | Schéma JSON, champs de décision obligatoires, boucle de correction, filets déterministes, moteur source de vérité ; suivi dans [GM_ISSUES.md](GM_ISSUES.md), chiffré par le banc d'évaluation |
| MJ trop complaisant, histoire sans surprise ni conséquence | Oracle, événements aléatoires et menaces qui avancent seules (jalon 8), dangers et morts arbitrés par le moteur |
| Erreur du MJ qui gâche une partie (fait faux, mort injuste) | Retour arrière, narration régénérée, mémoire corrigeable (jalon 8) |
| Explosion du périmètre des règles (≈ 340 sorts, ≈ 330 monstres, 20 niveaux) | Effets en données (`Grant`, `SpellEffect`), tranches de niveaux jouables, effets narratifs assumés quand la mécanique n'apporte rien en solo |
| Le solo déséquilibre les règles prévues pour un groupe | Budget de rencontre du groupe, compagnons et alliés en combat (jalon 3), simulations d'équilibre |
| Prompt qui grossit avec le contenu | Sélection du contexte par le moteur, mémoire hiérarchique, outils de requête |
| Latence et coût | Streaming, modèles plus rapides par rôle (résumeur) et selon le tour (jalon 6), GPU recommandé |
| Licence | Attribution CC-BY-4.0, pas de marque « D&D », aucun contenu hors SRD |

## Règles pour la suite

- Tout nouveau texte visible existe dans les deux langues, avec la terminologie des deux PDF.
- Toute fonctionnalité générique définit son interface dans le cœur et l'implémente dans chaque système ; jamais de référence au SRD depuis `src/` hors applications.
- Toute règle ajoutée a son test unitaire ; toute règle qui touche au MJ a son scénario scripté.
- Un point terminé sort de cette page (son détail va dans `CLAUDE.md` et le message de commit) ; ce qui en reste y est reformulé.
