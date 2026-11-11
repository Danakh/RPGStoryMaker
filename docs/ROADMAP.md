# Feuille de route — ORACLE

Jeu de rôle solo, jouable dans le navigateur et testable en ligne de commande. Un LLM tient le rôle de MJ ; un **moteur de règles déterministe** arbitre tout le reste. Plusieurs systèmes de règles possibles, un seul aujourd'hui : le **SRD 5.2.1** (CC-BY-4.0). **Bilingue français / anglais** avec les termes officiels de chaque version du SRD.

Cette page dit où en est le projet et ce qui vient ensuite. Le détail de ce qui est fait est dans `CLAUDE.md` (composants) et dans l'historique git (journal des phases 0 à 8 jusqu'au commit `fb1d7ca`).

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

## État au 2026-11-08 : prototype complet

| Domaine | Fait |
|---|---|
| Fondations | Dés et hasard seedable sérialisable, localisation FR/EN, multi-systèmes vérifié par tests d'architecture |
| Personnage SRD | Création (CLI et web), caractéristiques, compétences, conditions, épuisement, équipement en main / porté, lumière et vision, repos, **12 classes niveaux 1 à 5 avec leur sous-classe SRD**, dons (origine, généraux, styles, invocations), montée de niveau et choix en cours de partie |
| Magie | 123 sorts des niveaux 0 à 3 (8 listes), emplacements et magie de pacte, préparation, rituels, concentration, niveaux supérieurs, métamagie, sorts hors combat et en combat |
| Combat | Zones relatives au PJ, économie d'action, attaques et sorts, conditions, mort et jets contre la mort, tactique déterministe des monstres, 30 blocs de stats de FP 0 à 4, budget de rencontre SRD |
| MJ | Réponse JSON contrainte, actions génériques (monde, PNJ, lieux, objets, groupe) et SRD, champs de décision obligatoires (`scene`, `check`, `fight`, `rest`, `intents`, `remaining`, `suggestions`), corrections et filets de continuité, narration en streaming |
| Mémoire | Monde structuré (lieux hiérarchiques et reliés, PNJ qui savent et se souviennent, faits rattachés), sélection du contexte par mention, mémoire hiérarchique (condensation des scènes et chapitres, souvenirs), serveur MCP du monde |
| Contenu | Monde `willow-vale`, campagne `willow-vale-chronicles` (5 aventures, niveaux 1 à 5) ; création par chatbot (consigne + import), MCP de création, génération par un modèle auteur, révisions, éditeur de formulaires, bibliothèque, import / export en paquets |
| Applications | CLI `rpg`, serveur + client Blazor, comptes sur invitation (SQLite), pont `oracle-bridge` (Claude Code, Codex, LM Studio, Ollama, Anthropic, OpenAI-compatible), ORACLE Server (publication, sauvegardes, activité), serveur blindé |

Parties réelles : la campagne a été jouée de bout en bout avec Claude Haiku (sauf le siège final) et en grande partie avec Qwen3-14B ; le suivi du scénario est bon avec Claude, encore fragile avec un modèle local (détail : [GM_ISSUES.md](GM_ISSUES.md)).

## Couverture du SRD 5.2.1

| Partie du SRD | Dans le jeu | Manque |
|---|---|---|
| Espèces (9) | Humain, Nain, Elfe, Halfelin | Drakéide, Gnome, Goliath, Orc, Tieffelin |
| Historiques (4) | Les 4 | — |
| Classes (12) et sous-classes SRD | Niveaux 1 à 5 | Niveaux 6 à 20 ; **multiclassage** |
| Dons | Origine, généraux du niveau 4, styles de combat, invocations d'Occultiste | Faveurs épiques (niveau 19) ; Doué limité aux compétences |
| Sorts (≈ 340, niveaux 0 à 9) | 123, niveaux 0 à 3 | ≈ 220 : le reste des niveaux 0 à 3, puis les niveaux 4 à 9 |
| Équipement | Armes, armures, équipement d'aventurier, outils, paquetages ; consommables (acide, feu grégeois, eau bénite, huile, antidote, poison standard, trousse de soins) | Munitions décomptées, armes lancées récupérées, durée des sources de lumière, montures et véhicules, artisanat (fabrication, potions de soins, parchemins) |
| Objets magiques (≈ 250) | Potions de guérison (4 degrés) | Tous : autres potions et parchemins d'abord, puis armes / armures +N, objets merveilleux, harmonisation, charges |
| Monstres (≈ 330 blocs) | 30, FP 0 à 4 | ≈ 300, jusqu'au FP 30 : actions légendaires, d'antre, incantation des monstres, souffles et recharges, capacités aujourd'hui « texte seulement » (paralysie, absorption de vie, possession…) |
| Règles du jeu | Tests (dont tests d'outils), sauvegardes, conditions, repos, Inspiration héroïque, combat (Attaque, Pointe, Désengagement, Esquive, Utilisation, attaques d'Opportunité, Lutte et Bousculade, Soutien, Furtivité et Observation, Influence, Assommer, abris) | Intention et Étude en combat, effets de taille, abri total, monstres qui agrippent ou se cachent |
| Dangers et environnement | Lumière et vision ; dangers hors combat (action `hazard` : pièges du SRD — deux écrits dans les aventures —, chute, poisons, asphyxie, froid et chaleur extrêmes, maladies et malédictions jusqu'à guérison ; dégâts, JS, états, Épuisement, 0 PV et mort, sur un personnage ou tout le groupe) ; soins par un PNJ (`heal`) ; voyage (allures, marche forcée, nuits en chemin) et temps de jeu (effets en heures décomptés) | Effets propres à chaque poison (Inconscient tant qu'Empoisonné…), rencontres en route, montures et véhicules, navigation, recherche de nourriture |

## Plan vers l'application complète

L'ordre suit les dépendances : d'abord un banc d'essai automatique (sans lui, chaque ajout de règles se paie en parties manuelles), ensuite les règles transverses et les alliés en combat (le moteur actuel les suppose absents, et les hauts niveaux en dépendent), puis le contenu et les niveaux par tranches, chaque tranche se terminant par une campagne jouable.

### Jalon 1 — Clore la v1 (niveaux 1 à 5)
Objectif fixé le 2026-11-06 : `willow-vale-chronicles` jouable de bout en bout avec chacune des 12 classes, par un joueur qui suit les propositions du MJ, avec Qwen3-14B comme avec Claude.

- [x] **Joueur automatique** : suit une proposition du MJ ou un « reste », confirme les jets, joue les combats en automatique, fait les choix de niveau ; rapport de partie (corrections, actions refusées, latence et taille du prompt par appel, scènes franchies, mort). Commande CLI + exécution en lot (12 classes × 1 graine)
  - Fait : `Rpg.Game/AutoPlay` (`AutoPlayer`, politique `SuggestionPolicy` remplaçable par un joueur LLM, rapport Markdown + JSON réécrit à chaque tour), `rpg play auto <perso> | --characters A,B,… [--campaign …]` et `rpg play auto continue <partie>` ; reste à lancer les 12 classes avec Qwen3-14B et Claude
- [ ] **Équilibre** : simulation des combats prévus des aventures 2 à 5 par classe (comme pour le niveau 1) ; scénario scripté par aventure (`ClassScenarioTests`)
- [ ] **Siège de `harvest-requiem`** : trop dur seul (5 morts-vivants contre le PJ, les gardes ne combattent pas) — vagues allégées en attendant les alliés (jalon 3) ; issue de défaite écrite
- [x] **Potions** : la Potion de soins n'est qu'un objet de récit (voir jalon 2, à avancer ici pour elle seule) — fait avec les consommables du jalon 2 (« Potion de guérison », nom officiel, « potion de soins » reconnu)
- [ ] **Limitations du MJ** : problèmes ouverts des parties réelles, corrections à vérifier, fournisseurs jamais essayés → [GM_ISSUES.md](GM_ISSUES.md)
- [x] Objets écrits dans le contenu : convertir ceux des aventures 2 à 5 (portés par des PNJ ou donnés en récompense) ; objets montrés dans la bibliothèque (avec spoilers)
  - Fait : `holder` sur les objets du contenu (PNJ qui le porte, le vend ou le remet en récompense ; montré au MJ à part, « sur le corps de » une fois le PNJ mort, emporté s'il disparaît ; caché + porteur possible) ; objets des 5 aventures de la campagne convertis (calices, encensoir, cartes, clés, lettres de l'Archiviste, potions, eau bénite, trousse de soins…) ; bibliothèque : objets des lieux et des scènes avec porteur, « caché » et test qui les révèle
- [x] Récompenses prévues des scènes (`plannedRewards`) : connues du moteur, données une fois quand le MJ les nomme (champ « rewards »), objet à poser, combat à éviter ; filet en quittant une scène avec des récompenses ni données ni perdues ; rappel « toutes données » ; PX libres interdits pendant une aventure qui en prévoit ; les 5 aventures du SRD converties (2026-11-09)
  - [ ] Plus tard : scènes générées par l'IA auteur quand le joueur sort du cadre (avec récompenses bonus)
- [ ] **Finitions** : reprise d'une partie longue (CLI, web), messages d'erreur du modèle compréhensibles, guide de prise en main (installer le pont et un modèle, créer un personnage, lancer la campagne)

### Jalon 2 — Règles transverses
Ce qui manque à toute aventure, quel que soit le niveau.

- [x] **Objets consommables avec effet** : Potion de soins (et ses degrés), Antidote, Fiole d'acide, Feu grégeois, eau bénite, kit de soins… utilisés par le joueur (commande, bouton de la fiche) ou par une action du MJ, en combat comme hors combat
  - Fait : `GearDefinition.Use` (soins, lancer avec JS de Dextérité, antidote, poison sur l'arme, stabilisation ; charges : trousse de soins 10) et `aliases` ; action MJ `use_item` (potion = jet en attente), filet `MissedIntent` (« je bois ma potion » sans use_item) ; en combat : boire / enduire (action Bonus), jeter à la place d'une attaque (main libre, contact ou proche), embrasement, huile enflammée, poison standard au prochain coup ; boutons de fiche et de rencontre ; potion bue par le tour automatique sous un tiers des PV ; anciennes sauvegardes : « Potion de soins » de récit convertie
  - Reste : un consommable lancé hors du combat sur un objet, la trousse de soins sur un allié en combat (jalon 3), le tour automatique qui lance l'eau bénite sur les morts-vivants
- [x] **Dégâts, soins et états hors combat** : action MJ validée (type de dégâts, dés, JS éventuel) pour les pièges, chutes, poisons, maladies ; règles de chute, d'asphyxie, de froid et de chaleur ; pièges du SRD utilisables dans les aventures (tests prévus avec dégâts)
  - Fait (2026-11-11) : action MJ `hazard` (dés de dégâts typés, JS éventuel avec moitié ou aucun effet en cas de réussite, état ou 1 niveau d'Épuisement en cas d'échec, jusqu'au prochain repos court ou long ; jet en attente comme les autres), `end_condition` ; résistance aux dégâts, PV temporaires, 0 PV hors combat (stabilisé par un compagnon conscient, sinon jets contre la mort lancés aussitôt, 1 PV « 1d4 heures plus tard »), dégâts massifs, 6e niveau d'Épuisement = mort, épilogue du MJ ; danger sans dégâts (froid, chaleur) gagné d'office avec la résistance au type ; « by » = le compagnon touché ; consigne MJ avec chute, froid extrême et les pièges du SRD des niveaux 1 à 4 ; `hazard` accepté comme jet prévu d'une aventure (guide d'écriture)
  - Fait : conséquences d'un test prévu raté (`onFailure` : un hazard appliqué par le moteur, dés lancés aussitôt) ; les 5 issues d'échec des aventures livrées qui annonçaient des dégâts ou un état en clair (puits, autel et murmures de `harvest-requiem`, bourbier et courant de `marsh-drowned-rite`) sont converties ; consignes des IA auteurs à jour (`onFailure`, format `hazard`, pièges du SRD)
  - Fait : pièges du SRD dans les aventures livrées, repérés par un test prévu de Perception (DD 11) dont l'échec les déclenche (`onFailure`), sinon déclenchés par le MJ selon les notes de scène : filet tombant dans le couloir de la citerne (`tour-du-guet-nord`), voûte effondrable dans la galerie latérale qui contourne la momie (`harvest-requiem`)
  - Fait : `onFailure` montré dans la bibliothèque (« Le moteur applique : Danger : … ») ; fin « guérison » pour les maladies et malédictions (le SRD 5.2.1 n'a pas de maladies ; seuls end_condition ou Restauration partielle y mettent fin) et poisons du SRD dans la consigne MJ (venin de serpent, sang d'assassin, malice, torpeur) ; asphyxie (« Épuisement (asphyxie) », tous les niveaux retirés par end_condition quand il respire) ; chaleur extrême (DD croissant donné par le MJ, Désavantage en armure intermédiaire ou lourde, réussite d'office avec la résistance au feu) ; action MJ `heal` (soins d'un PNJ ou d'un lieu : dés ou « tous ») ; `targets` « tout le groupe » (dégâts lancés une fois, chaque membre fait son JS)
  - Plus tard (simplifications assumées) : effets d'un poison liés à son état (Inconscient tant qu'Empoisonné, Vitesse réduite de la torpeur, JS répétés de la teinture pâle) racontés par le MJ ; durées en heures ramenées à 1 h (« repos court ») ou 8 h (« repos long ») depuis le temps de jeu
  - Fait : les états d'un combat prennent fin avec lui (À terre, Agrippé, Effrayé, Étourdi… : tout ce que le combat modélise dure au plus une minute), pour le héros comme pour les compagnons ; seuls restent ceux infligés hors combat (`LastingConditions`), et le compte rendu au MJ ne cite plus qu'eux ; un héros encore mourant quand le groupe gagne est soigné par lui (1 PV « 1d4 heures plus tard »), comme les compagnons. Un futur effet de combat plus long (poison d'une heure d'un monstre) devra être noté comme état durable
- [x] **Actions de combat manquantes** : Lutte et Bousculade (Empoigneur complet), Aide, Influence, Furtivité / Recherche (se cacher, état Invisible), Assommer (0 PV non létal), couverture
  - Fait (2026-11-11) : options Lutte et Bousculade de l'attaque à mains nues (à la place d'une attaque, JS de Force ou de Dextérité au choix de la cible contre 8 + For + maîtrise, Dex sous Arts martiaux ; Lutte : main libre, une créature à la fois, Agrippé = Vitesse 0 et Désavantage contre les autres que l'agrippeur, traîné quand le groupe recule — déplacement doublé —, lâcher gratuit, fin quand l'agrippeur est Neutralisé ou la cible hors d'allonge, le monstre sans attaque de corps à corps tente de s'échapper ; Bousculade : À terre ou repoussé hors d'allonge) ; Empoigneur complet (Frappe et empoignade, Avantage contre la créature agrippée, Lutteur rapide) ; Soutien (Avantage à la prochaine attaque d'un allié contre l'ennemi au contact) ; Furtivité (Discrétion DD 15 hors de vue : Ténèbres ou Abri supérieur sans adversaire au contact, action Bonus avec Ruse ; Invisible jusqu'à une attaque, un sort à composante verbale, un ennemi qui arrive au contact et le voit, ou l'action Observation des monstres qui ne voient plus personne) ; Influence (reddition d'un adversaire En péril ou seul, DD 15 ou son Intelligence, jamais les morts-vivants, créatures artificielles ni Intelligence ≤ 3 ; il sort du combat vivant, PX comptés) ; Assommer (coups au corps à corps : 1 PV et Inconscient, vivant) ; abris (paramètre `cover` de `start_combat` : partiel +2 / supérieur +5 contre les attaques à distance hors contact et aux JS de Dextérité). Le compte rendu au MJ distingue mort / assommé / rendu (un PNJ épargné n'est pas marqué mort) ; boutons et commandes FR/EN
  - Reste : le Soutien et la Lutte par les tactiques des compagnons, les premiers soins d'un adversaire assommé, l'abri total, les monstres qui agrippent (attaques à empoignade des profils) ou se cachent (Fuite agile), Intention et Étude en combat
- [x] **Tests d'outils** (crochetage, herboristerie, déguisement…) et Inspiration héroïque (Ingénieux)
  - Fait (2026-11-11) : `request_check` accepte un outil comme « test » (sa caractéristique, bonus de maîtrise avec la maîtrise de l'outil, Touche-à-tout sinon ; refusé si le personnage ne l'a pas sur lui) ; outils manquants du SRD ajoutés (accessoires de déguisement, matériel de contrefaçon, instruments de navigateur, matériel d'empoisonneur) ; DD d'utilisation des outils dans la consigne MJ ; Inspiration héroïque sur la fiche (action MJ `heroic_inspiration`, donnée à un compagnon qui ne l'a pas si le personnage l'a déjà ; Ingénieux : après chaque repos long et à la création d'un humain), dépensée automatiquement pour relancer le prochain test ou jet de sauvegarde raté (hors combat, dangers compris ; JS en combat)
  - Reste : l'Avantage quand une compétence maîtrisée s'applique aussi au test d'outil (le MJ le donne par le mode), l'artisanat ; l'Inspiration choisie par le joueur plutôt qu'automatique
- [x] **Voyage** : allure, marche forcée, durée et rencontres en route pour `travel` (tables de rencontres par milieu)
  - Fait (2026-11-11) : **temps de jeu** (`StoryState.Time`, `GameTime` : jour et moment montrés au MJ — « Moment : jour 2, après-midi (vers 14 h) » — et au joueur sur la page de jeu) ; une scène dure ce que le MJ donne dans `end_scene`/`end_chapter` (paramètre `duration` en clair, « 2 heures », « une journée »), sinon une heure, et au moins ce que le moteur y a compté (repos : court 1 h, long 8 h ; voyages) ; effets en heures décomptés (`IPlayerCharacter.TimePasses`, SRD : sorts selon leur durée — Armure du mage 8 h, Lumière 1 h —, antidote 1 h, états d'un danger « repos court » 1 h au plus / « repos long » 8 h au plus ; un effet commencé pendant la scène ne compte que la moitié de sa fin) ; temps restant sur la fiche (MJ et web). **Voyage** : `travel` prend l'allure (`IGameRules.TravelPaces` ; SRD : normale, rapide ×¾, lente ×1,5, marche forcée 12 h par jour), la durée se lit sur les liens (`GameTime.Parse` : « deux heures de marche », « une demi-journée », « half a day's walk » ; un jour de voyage = 8 h de route), découpée en jours ; le système applique le coût (`IPlayerCharacter.Travel` ; SRD : un repos long par nuit en chemin pour le groupe, JS de Constitution DD 10 + 1 par heure au-delà de 8 sous peine d'Épuisement) ; effets de l'allure dits au MJ ; consigne des IA auteurs (durée à pied en clair sur les liens)
  - Reste : rencontres en route (tables par milieu, distance de rencontre), montures (double distance une heure), véhicules et navigation, recherche de nourriture, durée d'un `change_location` lointain sans lien connu, heure qui règle la lumière (nuit tombée), durée des torches et de l'huile (voir **Munitions**)
- [ ] **Munitions** décomptées et récupérées, armes lancées ramassées, durée des torches et de l'huile
- [ ] Dettes de classes niveaux 1 à 5 qui demandent ces règles : Imposition des mains / Survivance / Forme sauvage / Rage / Métamagie hors combat, Lame assoiffée et Pacte de la lame par arme, Contresort (monstres lanceurs de sorts), Esprits gardiens réduisant la Vitesse

### Jalon 3 — Alliés et positions en combat
Aujourd'hui les zones sont relatives au PJ et seul le PJ combat de son côté. Il faut des créatures alliées pour les invocations des hauts niveaux, les compagnons de classe et les PNJ du groupe.

- [ ] **Groupe du héros** (refactoring, préalable aux alliés) : aujourd'hui le groupe existe en trois morceaux qui ne se parlent pas — les compagnons du moteur (`GameEngine._companions`, `ActorOf`), le groupe du SRD (`Srd521PlayerCharacter._party`, posé par `JoinCompanions`) et le monde (`Npc.Companion`, `Npc.Following`, `WorldState.Party`) — et tout ce que le moteur demande à `IPlayerCharacter` ne porte que sur le héros. Chaque règle qui dépend du groupe doit donc y penser une par une (bug du 2026-11-10 : la lampe allumée par Mira n'éclairait pas le héros).
  - Deux notions distinctes :
    - **Membres** (le héros, ses compagnons) : solidaires, avec une fiche de personnage complète ; ils voient avec les lumières de tous, se reposent ensemble, combattent ensemble, gagnent des PX ; la défaite est celle du groupe.
    - **Accompagnants** (PNJ qui suivent : Tobie, les gardes qui se battent une fois au côté du héros) : PNJ du monde sans fiche de personnage, au plus une créature ; ils peuvent porter une lumière ou un objet, combattre ponctuellement (joués par la tactique, jamais commandés comme un membre), fuir ou mourir sans que le groupe perde, et partir quand l'histoire le veut.
  - Cible : un objet `Party` dans le cœur (`Rpg.Game`) construit par le moteur — membres (`IPlayerCharacter` + id de compagnon + PNJ), accompagnants (PNJ) — passé au système à la place de `JoinCompanions` ; requêtes communes : membres vivants, qui est nommé dans une proposition du joueur (aujourd'hui `Srd521PlayerCharacter.Clauses`), acteur d'une action (`by`), perception à tous ; les questions « situation » (`Situation`, `SuggestedInputs`, `MissedIntent`, `CarriedItems`, lumière) posées au groupe, pas au héros.
  - Fait (2026-11-10, sans le refactoring) : lumière hors combat avec celles des compagnons (vision, tuile « Lumière » = ce que voit le personnage, sources dans les sacs du groupe, suggestion « Mira, allume ta lampe. ») ; fiche compacte de chaque compagnon pour le MJ (équipement, sac, sorts, dés de vie, usages) et budget de rencontre du groupe ; combat improvisé jugé sur le budget du groupe ; filets `MissedIntent` par proposition (« Mira, allume ta lampe » → l'action de Mira, avec `by`) et repos tant qu'un membre a quelque chose à récupérer
  - Reste, côté membres :
    - [ ] Objets : `CarriedItems`, `leave_item`, `pick_up_item`, `give_item`/`take_item`, l'argent et les filets de continuité (`ContinuityChecks`, `ItemAlreadyHeld`) ne connaissent que le héros — un objet du sac de Mira ne peut être ni posé ni donné, un objet ramassé va toujours au héros ; échanges entre membres
    - [ ] Vision : un membre qui a Vision dans le noir voit quand le héros ne voit rien — dire au MJ qui voit quoi (ligne « Vision » du groupe), pas seulement le héros
    - [ ] Tests : qui fait le test quand le joueur ne le dit pas (le meilleur du groupe ? chacun pour la Discrétion ?) ; Perception passive du groupe
    - [ ] Dégâts, états et pièges hors combat (jalon 2) : sur quel membre
    - [ ] PX et niveaux des compagnons (voir plus bas), part des PX
    - [ ] Web : la fiche et le panneau Compagnons disent ce qui vaut pour le groupe (lumière, repos) ; joueur automatique avec compagnons
  - Reste, côté accompagnants :
    - [ ] Lumière portée par un PNJ qui suit (`Npc` + source de lumière, action du MJ) comptée dans la vision du groupe et en combat
    - [ ] Accompagnants en combat : PNJ qui suit avec une créature → allié ponctuel (voir **Alliés**), hors de la défaite du groupe ; gardes de `harvest-requiem`
    - [ ] Budget de rencontre : un accompagnant qui combat compte-t-il ? (sans doute à moitié, à régler avec l'équilibre)
- [ ] **Positions par créature** : chaque combattant a sa zone par rapport aux autres (groupes de mêlée), plutôt que « distance au PJ » ; zones d'effet, allonge, Briseur de hordes, Mot de guérison de groupe sur plusieurs cibles ; préalable au mode tactique sur grille (jalon 7)
- [ ] **Alliés** : PNJ du groupe (`Npc.Following` avec une créature) qui combattent, jouées par la tactique déterministe ou commandées par le joueur ; les monstres répartissent leurs attaques
  - Fait (2026-11-09) : **compagnons** = d'autres personnages du joueur (fiche complète) choisis à la création de la partie, qui suivent le héros (PNJ `Companion` que le MJ ne peut ni renvoyer ni tuer) et combattent à ses côtés avec toutes leurs aptitudes (le combat lit la fiche de « l'acteur ») ; IA scriptée sans LLM (`CompanionTactics` : règles soigner / attaquer / esquiver, 5 tactiques prêtes, JSON personnalisé) ; soins, Épargner les mourants, potion donnée, trousse de soins et Imposition des mains sur un allié ; monstres qui répartissent leurs attaques ; repos partagés ; CLI `--companions`, web (création, panneau Compagnons)
  - Fait : hors combat, le joueur demande à un compagnon d'agir (test, sauvegarde, sort, objet, lumière) : paramètre « by » des actions du MJ, l'action utilise la fiche du compagnon ; soins et antidote d'un membre du groupe sur un autre
  - Fait : 4 prétirés livrés (guerrier, magicien, roublard, clerc ; après les personnages du joueur, non modifiables), 3 compagnons au plus, `--companions auto` (un compagnon : le clerc pour un héros combattant, le guerrier pour un lanceur de sorts) pour les tests et les parties automatiques
  - Reste : objets échangés entre le personnage et ses compagnons, PNJ du monde ou recrutés en jeu comme compagnons (fiche générée), PX et montée de niveau des compagnons (choix automatiques), positions séparées dans le groupe (aujourd'hui le groupe se déplace en bloc derrière le héros), sorts de soutien sur un allié (Bénédiction, Aide, Inspiration bardique), tactique modifiable depuis la CLI en jeu, joueur automatique qui joue avec des compagnons (rapport)
- [ ] **Compagnons de classe et invocations** : Fidèle destrier, Compagnon sauvage, Arme spirituelle comme créature, puis les invocations des niveaux supérieurs (Invocation d'animaux, Animation des morts…)
- [ ] Inspiration bardique, Lien de protection et autres aptitudes qui visent un allié
- [ ] Moral et fuite des monstres, reddition d'un PNJ adversaire (fin du combat sans mort)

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
- [ ] Comptes : suppression par le joueur (confirmée par mot de passe), invitations par e-mail (SMTP réglé dans ORACLE Server)
- [ ] ORACLE Server et pont sous macOS / Linux ; trousseau du système pour `SecretProtector` hors Windows
- [ ] Outils MCP du monde pour Claude Code (et Codex) via le pont ; serveur MCP de création en HTTP sur le serveur (`ModelContextProtocol.AspNetCore`, authentification par compte)
- [ ] Retirer la page web `/admin` (remplacée par l'onglet Activité d'ORACLE Server)
- [ ] Éditeur de contenu : listes déroulantes pour les références (lieux, PNJ, créatures) au lieu d'ids à taper
- [ ] Export / partage d'une partie (récit lisible), suivi du coût par partie pour les fournisseurs payants
- [ ] **Contenu généré** : donjons, tables aléatoires SRD (rencontres, butin, PNJ, noms)
- [ ] Plus tard : conversion d'un monde d'un système de règles à un autre, second système de règles (la grille tactique : jalon 7)

### Jalon 7 — Mode tactique sur grille
Combats joués case par case, comme un tactical RPG : plan fourni par l'aventure (ou généré par le modèle auteur), déplacements et actions **entièrement arbitrés par le moteur** selon les règles « Jeu sur quadrillage » / « Playing on a Grid » du SRD (case de 1,50 m / 5 ft, Vitesse en cases, terrain difficile = 2 cases, diagonales sans couper l'angle d'un mur, portée comptée par le plus court chemin). Le MJ ne place ni ne déplace rien : il raconte, comme aujourd'hui. Le mode zones reste le repli (pas de plan, modèle ou joueur qui n'en veut pas), et un combat en cours ne change pas de mode.

Architecture : un **cœur tactique générique** (`src/`, sans aucune règle de système) — grille, terrain, murs et portes, lumière par case, occupation, chemins, ligne de vue, gabarits de zones — et des **règles de grille par système** (`IGameRules` / un contrat dédié, à définir à l'étape 1 : coût d'entrée d'une case, espace occupé selon la taille, allonge, traversée des espaces, abris, attaques d'Opportunité). Prérequis : **positions par créature** et **groupe du héros** du jalon 3 (une position par combattant, plus de « distance au PJ »).

- [ ] **7.1 — Cœur tactique générique** : `TacticalMap` (cases, terrain : normal / difficile / infranchissable / eau…, murs sur les bords ou pleins, portes ouvertes / fermées, hauteur éventuelle, lumière par case = `LightLevel`), occupation (créatures, objets posés), distances et chemins (A* avec coût fourni par le système, diagonales, angles), ligne de vue et abri par lancer de rayons (coins de case), gabarits de zones (Cône, Cube, Cylindre, Émanation, Ligne, Sphère : cases touchées depuis un point d'origine) ; sérialisation dans la sauvegarde ; tests d'architecture (aucune référence à un système) et tests unitaires des chemins, de la vue et des gabarits
- [ ] **7.2 — Plans dans le contenu** : format JSON d'un plan (légende de caractères lisible pour les IA auteurs et les humains, ou liste de rectangles), rattaché à un lieu du monde (`SettingLocation.Map`) ou à un combat prévu (`AdventureEncounter.Map`), avec zones de départ du groupe et des adversaires, éléments nommés (autel, porte, fosse) et lumière ; validation (taille bornée, zones de départ atteignables, références) ; plans des combats prévus des 5 aventures de `willow-vale-chronicles` ; bibliothèque (aperçu du plan avec spoilers) et éditeur de formulaires
- [ ] **7.3 — Règles de grille du SRD** : déplacement case par case (Vitesse, Pointe, terrain difficile, se relever, ramper, nager / grimper à demi-vitesse), taille et espace (Grand = 2×2, Très grand = 3×3…), allonge (1,50 m, 3 m), traverser l'espace d'un allié ou d'une créature de deux tailles d'écart (pas d'arrêt dedans), attaques d'Opportunité en quittant l'allonge, Désengagement, abris des murs et des créatures (partiel, supérieur, total), portées normale / longue et Désavantage au contact pour les attaques à distance, lumière et Ténèbres par case, zones des sorts par gabarit (Boule de feu, Mains brûlantes, Éclair, Esprits gardiens qui suivent le lanceur), Lutte et Bousculade avec vraie poussée, cases de chute (fosses : `hazard`) ; le combat en zones et le combat sur grille partagent la résolution des attaques, sorts et états (seule la géométrie change)
- [ ] **7.4 — Tactique déterministe sur grille** : monstres (chemin vers la meilleure cible, contourner, rester hors d'allonge pour les tireurs, fuir, utiliser les abris, gabarits de zone placés au mieux), compagnons (`CompanionTactics` : protéger le héros, se placer pour soigner, ne pas se gêner), tour automatique du héros (`auto`) ; simulations d'équilibre grille contre zones sur les combats prévus
- [ ] **7.5 — Moteur de partie** : `start_combat` sur la carte de la scène ou du lieu (placement selon les zones de départ, la distance et la surprise demandées), combats repris contre les survivants à leur place, sauvegarde des positions (`FightState`), lignes du journal et moments décisifs qui disent où (« Grisk recule derrière l'autel ») pour la narration du MJ ; compte rendu au MJ avec la situation finale ; option de partie « combat tactique » (CLI, web, joueur automatique)
- [ ] **7.6 — Interface web** : plan dessiné (Blazor, SVG ou canvas), jetons des combattants, cases atteignables surlignées selon le mouvement restant, chemin prévu et attaques d'Opportunité annoncées avant de valider, cibles à portée et en vue, aperçu des gabarits de sort, brouillard (cases hors de vue), panneau de rencontre existant à côté ; commandes envoyées au moteur comme aujourd'hui (`move <case>`, `attack <cible>`…) ; CLI : plan en texte (ASCII) et commandes de déplacement par coordonnées
- [ ] **7.7 — Plans générés** : le modèle auteur produit le plan d'un combat prévu ou d'un lieu (consigne + schéma, validation et corrections comme pour le reste du contenu) ; pour un combat improvisé sans plan, plan tiré de gabarits procéduraux selon le type de lieu (clairière, couloir, salle, pont, grotte) et sa description, sinon repli en zones
- [ ] **7.8 — Après** : hauteur et vol (combat en trois dimensions simplifié), créatures qui se cachent derrière les obstacles, terrain qui change en combat (porte enfoncée, feu qui se propage, Toile d'araignée, Nappe de brouillard), invocations placées sur la grille, second système de règles sur le même cœur

## Simplifications connues (à garder en tête)

- **Combat** : Allonge = 1,50 m ; repousser = passer d'« au contact » à « proche » ; les monstres cessent d'attaquer un PJ à 0 PV (solo) ; lanterne sourde et à capote traitées comme des sources rayonnantes ; une source posée au sol reste à l'emplacement du PJ pendant tout le combat.
- **Repos** : interruptions et délai de 16 heures laissés au MJ ; Prière de guérison sans les bénéfices du Repos court.
- **Sorts narratifs** (sans mécanique) : Communication avec les morts, Lumière du jour, Vol, Petite hutte, Dissipation de la magie, Délivrance des malédictions, Silence, Déblocage, Flammes, Tempête de neige… ; Sort prévenant et Sort subtil sans effet ; Fou rire et Nuage nauséabond simplifiés.
- **Classes** : Savoir primal sans tests de Force ; Savoir du Chasseur sans résistances ; Briseur de hordes sur un adversaire à la même distance ; Esquive instinctive toujours sur la première attaque qui touche ; tour automatique sans Frappe malicieuse ; terrain du Cercle fixe ; la Bête de Forme sauvage ne remplace ni les valeurs physiques ni les JS ; Style de combat non échangeable ; emplacement créé par l'Ensorceleur = emplacement regagné.
- **Objets** : objets hors catalogue = « objets de l'histoire » (nom seul, sans poids ni règles).
- **Modèles** : voir [GM_ISSUES.md](GM_ISSUES.md).

## Stratégie de test

| Niveau | Outil | Modèle requis ? |
|---|---|---|
| Règles unitaires | xUnit, dés seedés ou `IRandomSource` scripté | Non |
| Scénarios (exploration, combat, aventure par classe) | `ScriptedProvider` + graine → journal d'événements golden | Non |
| Équilibre | Simulation de combats (N graines × classes) | Non |
| Parties longues | Joueur automatique (jalon 1) + rapport | Oui |
| Contrat MJ | Parties réelles relues | Oui |

## Risques

| Risque | Parade |
|---|---|
| Petit modèle local : JSON invalide, règles inventées, scénario mal suivi | Schéma JSON, champs de décision obligatoires, boucle de correction, filets déterministes, moteur source de vérité ; suivi dans [GM_ISSUES.md](GM_ISSUES.md) |
| Explosion du périmètre des règles (≈ 340 sorts, ≈ 330 monstres, 20 niveaux) | Effets en données (`Grant`, `SpellEffect`), tranches de niveaux jouables, effets narratifs assumés quand la mécanique n'apporte rien en solo |
| Le solo déséquilibre les règles prévues pour un groupe | Budget de rencontre par personnage, alliés en combat (jalon 3), simulations d'équilibre |
| Prompt qui grossit avec le contenu | Sélection du contexte par le moteur, mémoire hiérarchique, outils de requête |
| Latence | Streaming, modèles plus rapides par rôle (résumeur), GPU recommandé |
| Licence | Attribution CC-BY-4.0, pas de marque « D&D », aucun contenu hors SRD |

## Règles pour la suite

- Tout nouveau texte visible existe dans les deux langues, avec la terminologie des deux PDF.
- Toute fonctionnalité générique définit son interface dans le cœur et l'implémente dans chaque système ; jamais de référence au SRD depuis `src/` hors applications.
- Toute règle ajoutée a son test unitaire ; toute règle qui touche au MJ a son scénario scripté.
