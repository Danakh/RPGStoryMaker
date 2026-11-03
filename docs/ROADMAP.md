# Feuille de route — JdR solo sur les règles SRD 5e

Jeu de rôle solo, jouable dans le navigateur et testable en ligne de commande. Un LLM tient le rôle de MJ ; un **moteur de règles déterministe** (SRD 5.2.1, CC-BY-4.0) arbitre tout le reste. Pas d'autres joueurs (ni humains ni IA) pour l'instant. **Bilingue français / anglais** avec les termes officiels de chaque version du SRD.

## Principe directeur : le moteur arbitre, le LLM raconte

| Rôle | Responsable | Exemples |
|---|---|---|
| Règles, état, hasard | Moteur C# | jets de dés, CA, PV, emplacements de sorts, conditions, initiative, XP |
| Intention et narration | LLM (MJ) | décrire la scène, jouer les PNJ, demander un jet de Perception DD 15, déclencher un combat |
| Validation | Moteur | refuser un sort inconnu, borner un DD, vérifier qu'un monstre existe |

Le LLM ne calcule jamais rien et ne modifie jamais l'état directement. Il émet des **intentions structurées** (JSON), que le moteur valide et résout ; le résultat lui est renvoyé pour être raconté :

```json
{ "narration": "Le couloir s'assombrit, une odeur de soufre…",
  "actions": [ { "type": "request_check", "ability": "WIS", "skill": "Perception", "dc": 15, "reason": "repérer le piège" } ] }
```

## Décisions validées

1. **SRD 5.2.1** (règles 2024, CC-BY-4.0) — sources de référence : `systems/Srd521/docs/SRD_CC_v5.2.1.pdf` (anglais) et `systems/Srd521/docs/FR_SRD_CC_v5.2.1.pdf` (« Document de Référence du Système 5.2.1 »). Attribution obligatoire ; ne pas utiliser la marque « D&D » dans le nom du produit ; aucun contenu hors SRD.
   - **Plusieurs systèmes de règles** prévus : le SRD 5.2.1 est un système parmi d'autres, isolé dans `systems/Srd521/` (voir [RULE_SYSTEMS.md](RULE_SYSTEMS.md)).
2. **Combat en zones** (mêlée / proche / loin) d'abord ; grille tactique éventuelle plus tard.
3. **Nouvelle solution** en remplacement du prototype RPGStoryMaker (toujours consultable dans l'historique git, commit `e2c6e66`).
4. **LLM local via une API compatible OpenAI** (Ollama, LM Studio, llama.cpp server) ; les services en ligne passent par la même abstraction `ILlmProvider`.

## Architecture

```
src/                     Cœur générique — ne connaît aucun système de règles
  Rpg.Localization       Language, LocalizedText (fr + en), LocalizedException
  Rpg.Core               Dés et hasard seedable, abstraction IRuleSystem + RuleSystemRegistry
  Rpg.AI                 ILlmProvider + providers + orchestration de l'agent MJ
  Rpg.Game               Session : état du monde, journal d'événements, boucle de jeu (phase 2)
  Rpg.Contracts          DTO partagés serveur / client web
  Rpg.Cli.Abstractions   CliArgs, options communes, ICliModule (commandes fournies par un système)
  Rpg.Cli / Rpg.Server   Applications : embarquent les systèmes et les enregistrent
  Rpg.Web                Blazor WebAssembly
systems/Srd521/          Système SRD 5.2.1 (id srd-5.2.1) : docs/ (PDF), règles + contenu, module CLI, tests
tests/                   Tests du cœur
```

Choix structurants :

- **Journal d'événements** (`DiceRolled`, `DamageDealt`, `ConditionApplied`…) : rejeu, annulation, débogage, tests golden (même seed + mêmes réponses LLM ⇒ même partie).
- **Hasard seedable et sérialisable** (`SeededRandomSource`, xoshiro256**) : l'état du générateur fait partie de la sauvegarde.
- **Système d'effets data-driven** (bonus, avantage, résistances, conditions) avec hooks C# pour les cas spéciaux.
- **Persistance** : fichiers JSON en phase 2 (une partie = un fichier : état, journal, état du générateur) ; **SQLite** (EF Core) plus tard.
- **Modèle par rôle** (MJ, résumeur, extracteur) configurable indépendamment.

## Phases

Chaque phase se termine par quelque chose de jouable ou testable en CLI.

### Phase 0 — Fondations ✅
- [x] Solution, `Directory.Build.props`, CI GitHub Actions
- [x] Dés : notation (`2d6+3`, `4d6kh3`, `2d20kl1`), avantage / désavantage, générateur seedable et sérialisable, détail lisible des jets
- [x] `ILlmProvider`, `OpenAiCompatibleProvider` (complétion, streaming SSE, JSON schema, liste des modèles), `ScriptedProvider`, presets
- [x] CLI : `rpg roll`, `rpg llm presets|ping|chat`
- [x] Serveur : API dés + configuration LLM persistée ; client web : lanceur de dés + page de configuration du modèle
- [x] Contenu SRD 5.2 → JSON (fait en phase 1, saisi à la main dans `systems/Srd521/src/Rpg.Systems.Srd521/Content/Data`)

### Phase 1 — Noyau de règles hors combat ✅
- [x] Caractéristiques, modificateurs, bonus de maîtrise, compétences, sauvegardes, tests opposés, DD (`Rpg.Systems.Srd521/Checks`)
- [x] Avantage / désavantage cumulés (s'annulent), échecs automatiques, relance des 1 (Chance halfeline)
- [x] Conditions et leurs effets sur les tests d20 du personnage, épuisement (−2 par niveau)
- [x] Système d'effets data-driven (`Grant` : maîtrises, choix, vision, résistances, avantage contre un état…)
- [x] Fiche persistée (`CharacterSheet`) + évaluation (`CharacterEvaluator` → `CharacterStats`, choix en attente, erreurs)
- [x] PV, CA calculée (armure, DEX plafonnée, bouclier, style Défense), armure non maîtrisée, FOR requise, charge
- [x] Création niveau 1 : 4 espèces (Humain, Nain, Elfe, Halfelin), 4 historiques (Acolyte, Criminel, Sage, Soldat), 4 classes (Guerrier, Roublard, Clerc, Magicien), dons d'origine et styles de combat, langues
- [x] Génération des caractéristiques : tableau standard, achat de points, 4d6kh3 ; augmentations d'historique +2/+1 ou +1/+1/+1
- [x] Contenu du SRD : armes, armures, équipement, outils, sacs, langues en JSON embarqué, validé au chargement
- [x] CLI : `rpg content`, `rpg character create|list|show|delete|condition`, `rpg check`, `rpg save`

**Simplifications et dettes connues (phase 1)**
- ~~Contenu à vérifier contre le SRD 5.2.1~~ : vérifié contre les deux PDF officiels (valeurs, listes de compétences, termes FR/EN) lors de la localisation. Corrections : prix du parchemin, poids des paquetages et de la boîte de jeux, focaliseur arcanique du Magicien.
- Don Doué : compétences uniquement (pas d'outils) et non répétable.
- Sorts (Incantation, Initié à la magie, sorts mineurs de lignage, Thaumaturge) : texte seulement → phase 5.
- Munitions gérées par lots (« Flèches (20) ») ; décompte individuel en phase 3.
- Tests d'outils, Inspiration héroïque (Ingénieux), effets de taille : non gérés.
- Persistance des personnages en fichiers JSON (`saves/<système>/characters/`) ; SQLite plus tard (voir phase 2).

### Phase 2 — Boucle MJ exploration / social (premier MVP jouable) ✅
- [x] Agent MJ : une réponse JSON `{ narration, actions }` contrainte par un schéma JSON (grammaire côté serveur local), pas de tool calling natif (`Rpg.Game/GameMaster`)
- [x] Actions génériques : `change_location`, `create_npc`, `update_npc`, `update_quest`, `record_fact`, `end_scene`, `end_chapter` ; actions SRD : `request_check`, `request_save`, `give_item`, `take_item`, `give_money`, `take_money`, `award_xp`, `start_combat` (combat joué par le moteur depuis la phase 3)
- [x] Validation par le moteur, boucle de correction (2 essais puis repli : narration conservée, actions invalides refusées)
- [x] Jets confirmés par le joueur, puis résultat renvoyé au MJ qui raconte la suite
- [x] État du monde structuré (lieux, PNJ et attitudes, quêtes, faits) injecté dans le prompt
- [x] Chapitres / scènes avec résumés (repris du prototype), fin de scène automatique au-delà de 40 messages
- [x] Journal d'événements ; persistance en fichiers JSON (`<saves>/<système>/games/`), reprise exacte (état du générateur sauvegardé)
- [x] Contrats `IGameRules` / `IPlayerCharacter` (cœur) implémentés par le SRD ; prompts du MJ en français et en anglais
- [x] **Livrable** : `rpg play new|continue|list|delete` ; sans modèle : `rpg play new Pip --llm mock --script systems/Srd521/scenarios/cave-fr.json --seed 1` ; test de bout en bout rejouable (même graine + mêmes réponses ⇒ même journal). Testé avec Qwen3-14B dans LM Studio : aucune réponse hors format.

**Simplifications et dettes connues (phase 2)**
- Persistance en fichiers JSON (choix de phase 2) ; SQLite plus tard.
- Pas de narration en streaming (la réponse est un JSON complet) : à voir en phase 4 (streaming du champ `narration`).
- Pas de dégâts, soins ni états infligés par le MJ hors combat ; tests d'outils (crochetage…) non gérés ; montée de niveau signalée mais pas appliquée (phase 6).
- Objets hors catalogue SRD gardés comme « objets de l'histoire » (nom donné par le MJ, sans poids ni règles).
- Le résumeur utilise le même modèle que le MJ dans le CLI (le moteur accepte déjà un modèle distinct).
- Petit modèle local (Qwen3-14B) : narration parfois à la 3ᵉ personne, choix de compétence perfectible, tendance à agir à la place du joueur ; atténué par des consignes et un rappel en fin de conversation. Latence d'environ 30 à 40 s par appel (raisonnement de Qwen3).

### Phase 3 — Combat v1 ✅
- [x] Initiative (test de Dextérité), économie d'action : action, action Bonus, Réaction, déplacement (`Rpg.Systems.Srd521/Combat/Fight`)
- [x] Actions Attaque, Pointe, Désengagement, Esquive ; attaques multiples des monstres ; attaque supplémentaire de la propriété Légère
- [x] Attaques au corps à corps, à distance et lancées (portée normale / longue, Désavantage au contact), Coups critiques, types de dégâts, immunités / résistances / vulnérabilités, PV temporaires
- [x] Conditions en combat (À terre, Neutralisé, Inconscient, Paralysé, Entravé…), Avantage / Désavantage liés à la cible
- [x] 0 PV : mort des monstres, perte de connaissance du PJ, jets de sauvegarde contre la mort (1 et 20 naturels), dégâts à 0 PV, dégâts massifs, Stabilisé
- [x] Aptitudes de niveau 1 en grants : Second souffle, Attaque sournoise, Archerie, Armes à deux mains, Combat à deux armes ; les 8 bottes d'arme (Coup double, Enchaînement, Écorchure, Ouverture, Poussée, Ralentissement, Renversement, Sape)
- [x] 11 blocs de stats SRD de FP 1/8 à 1 (bandit, combattant/sbire/chef gobelin, garde, combattant gnoll, combattant kobold, squelette, zombi, loup, rat géant) avec Tactique de meute, Robustesse de la non-vie, Fuite agile, Attaques multiples, état infligé au toucher
- [x] Zones (au contact / proche 9 m / loin 18 m), coût de déplacement, attaques d'Opportunité, fuite
- [x] Tactique **heuristique déterministe** (`CombatTactics` : dégâts espérés, déplacement, Pointe, Fuite agile) ; mode automatique du PJ
- [x] Difficulté par le budget de PX par personnage du SRD (`EncounterDifficulty`), consignes d'équilibrage solo dans le prompt du MJ
- [x] **Livrable** : `rpg combat <perso> --monsters "2 goblin-warrior, wolf:far" [--auto] [--seed N] [--save]` + tests de scénarios (dés scriptés)
- [x] Intégration à la partie : `start_combat` (monstre, nombre, distance) lance un `IEncounter` (contrat générique du cœur), commandes du joueur pendant le combat, compte rendu au MJ qui raconte, PX attribués, combat sauvegardé et repris à l'identique ; scénario `embuscade-fr.json`
- [x] Testé avec Qwen3-14B (LM Studio) : il lance `start_combat` dès que le joueur attaque, grâce au rappel de fin de conversation et au refus des tests dont la raison est une attaque (sans ces garde-fous, il résolvait l'attaque par un test de Dextérité)
- [x] Le MJ raconte les moments décisifs du combat (`CombatLogEntry.Highlight` : Coup critique, adversaire abattu, PJ à 0 PV, Robustesse de la non-vie, jets contre la mort marquants) : réponse courte sans actions (`GmResponse.NarrationSchema`) après chaque commande qui en contient ; ceux du dernier échange accompagnent le compte rendu final. Désactivable (`GameEngineOptions.NarrateEncounterHighlights`, `rpg play --no-highlights`)
- [x] Repos court / long (`Characters/Rests`) : dés de vie (dépensés tant que des PV manquent, après confirmation du joueur), recharge des aptitudes à utilisation limitée (Second souffle : 1 au Repos court, toutes au Repos long), −1 Épuisement, PV temporaires perdus ; action MJ `rest` et commande `rpg rest <perso> court|long [--dice N]`

**Simplifications et dettes connues (phase 3)**
- Zones relatives au PJ (pas de positions entre monstres) ; Allonge traitée comme 1,50 m ; repousser = passer de « au contact » à « proche ».
- Toutes les armes portées sont utilisables (dégainer est gratuit) ; armes Polyvalentes à deux mains sans bouclier ; munitions exigées mais pas décomptées, armes lancées non récupérées.
- Monstres : ils cessent d'attaquer un PJ à 0 PV (jeu solo) ; pas de moral ni de fuite ; Furtivité, Influence, Aide, Intention et actions de Grappin / Bousculade non gérées ; Déchaînement (gnoll), Attaque redirigée (chef gobelin) et Sensibilité au soleil (kobold) en texte seulement.
- Aucun sort (phase 5) : Clercs et Magiciens combattent avec leurs armes.
- Assommer une créature (0 PV non létal) non proposé.
- Repos : interruptions et délai de 16 heures entre deux Repos longs laissés au MJ ; un Repos long reste possible à 0 PV (Stabilisé, 1 PV après 1d4 heures, couvert par le repos) ; la mort du PJ n'est pas enregistrée sur la fiche.

### Phase 4 — Interface web v1 ✅
- [x] Jouer dans le navigateur : liste des parties, nouvelle partie (personnage, titre, point de départ, langue du MJ), page de jeu (historique reconstitué depuis le journal, saisie, jets en attente, état du combat, fiche) ; API `/api/systems/{system}/games…` (`GameHost`, sauvegardes partagées avec le CLI) ; contrat générique `ICharacterStore` ; tests d'intégration du serveur
- [x] Narration en streaming (SignalR) : hub `/hubs/game` (`GameHub`), observateur du moteur (`IGameObserver` : fragments de narration, narration annulée en cas de correction, sorties au fil du tour), extraction progressive du champ `narration` du JSON (`NarrationExtractor`) ; repli sur l'API REST si le hub est indisponible
- [x] Fiche de personnage structurée (jauges PV / dés de vie / utilisations, CA, vitesse…, caractéristiques, compétences, équipement, aptitudes), journal des dés, suivi de combat (ordre d'initiative, PV, états, ressources du tour) : vues génériques `CharacterView` / `EncounterView` (`Rpg.Game.Rules/Views.cs`) remplies par le système ; la fiche suit le combat en cours
- [x] Actions de combat en boutons (seules les attaques possibles à la distance actuelle, approche, Pointe, Désengagement, Esquive, Second souffle, fuite, fin du tour, tour automatique) + texte libre ; chaque bouton envoie une commande texte (testé : tous les boutons proposés sont des commandes valides)
- [x] Assistant de création de personnage dans le navigateur (`/characters/new/{système}`) : contrat générique `ICharacterCreator` (questions texte / choix / choix multiple / répartition / nombres, sans état : les réponses sont rejouées, la graine d'un tirage est dans l'identifiant de l'option), `Srd521CharacterCreator` (mêmes étapes que l'assistant CLI), aperçu de la fiche au fil des réponses ; testé pour toutes les combinaisons espèce × historique × classe
- [x] Dette réglée (2026-11-02) : l'assistant CLI pose les questions de `Srd521CharacterCreator` via `ConsoleCreationWizard` (`Rpg.Cli.Abstractions`, générique pour tout `ICharacterCreator`) ; la graine d'un tirage vient de `--seed`
- [x] Configuration des modèles par rôle : MJ et résumés (scènes, chapitres) ; les résumés utilisent le modèle du MJ sauf réglage propre (page Outils, `?role=gm|summarizer` sur `/api/llm/*`, section de configuration `LlmSummarizer`) ; CLI `rpg play --summary-model <id> [--summary-url <url>]`

### Objectif atteint — Première aventure niveau 1 (4 classes actuelles) ✅
Validé par l'utilisateur le 2026-11-02.
Fixé le 2026-11-01 : une courte aventure écrite de quelques scènes, jouable proprement avec un Guerrier, un Roublard, un Clerc ou un Magicien de niveau 1 (espèces actuelles). La magie se limite aux choix classiques d'un aventurier de niveau 1 ; le reste de la phase 5 vient après.

1. [x] **Dons d'origine sans effet** : Vigilant (bonus de maîtrise à l'Initiative ; l'échange d'Initiative n'a pas d'objet en solo) et Sauvagerie martiale (dés de l'arme lancés deux fois une fois par tour, le meilleur est gardé) — grants `initiativeProficiency`, `savageAttacker`
2. [x] **Fondations de la magie** : contenu `spells.json` (sorts validés FR/EN : niveau, école, temps d'incantation, portée, composantes, durée, concentration, rituel, listes, effet mécanique) ; incantation du personnage (caractéristique, DD et bonus d'attaque des sorts, sorts mineurs connus, sorts préparés, grimoire du Magicien, emplacements) ; choix à la création (CLI et web) ; repos (emplacements au Repos long, Restauration arcanique au Repos court, Initié à la magie une fois par Repos long)
3. [x] **Sélection de sorts** (33, dans `spells.json` ; Résistance et Réparation ajoutés pour qu'un Clerc Acolyte Thaumaturge ait assez de sorts mineurs) :
   - Clerc — sorts mineurs : Assistance, Lumière, Flamme sacrée, Thaumaturgie, Épargner les mourants ; niveau 1 : Bénédiction, Soins, Éclair traçant, Mot de guérison, Bouclier de la foi, Injonction, Sanctuaire, Détection de la magie
   - Magicien — sorts mineurs : Trait de feu, Rayon de givre, Poigne électrique, Main de mage, Illusion mineure, Prestidigitation, Lumière, Lumières dansantes ; niveau 1 : Projectile magique, Bouclier, Armure du mage, Sommeil, Mains brûlantes, Vague tonnante, Charme-personne, Détection de la magie
   - Druide (Initié à la magie de l'Humain, druidisme de l'Elfe sylvestre) — sorts mineurs : Druidisme, Assistance, Gourdin magique ; niveau 1 : Soins, Enchevêtrement, Baies nourricières, Mot de guérison
   - noms français vérifiés dans le SRD FR : Spare the Dying = Stabilisation, Guiding Bolt = Rayon traçant, Shillelagh = Crosse des druides, Mage Hand = Main du mage
4. [x] **Sorts hors combat** : action MJ / intention du joueur « lancer un sort » (vérifie sort connu/préparé et emplacement, applique soins et effets sur le personnage, décrit l'effet au MJ) ; rituels — action MJ `cast_spell` (sort, cible, normal/rituel), module `Magic/Spellcasting` (coût : sort mineur, rituel, lancer gratuit d'Initié à la magie d'abord, puis emplacement), effets durables sur la fiche (`ActiveSpells` : Armure du mage, Bouclier de la foi, Assistance, Bénédiction… ; une seule concentration), sorts offensifs refusés hors combat, sauvegarde des PNJ à +0 (Charme-personne, Injonction, Sommeil) faute de caractéristiques
5. [x] **Sorts en combat** (`Combat/FightSpells.cs`) : attaques de sort (Rayon traçant → Avantage, Rayon de givre → ralentit, Poigne électrique → pas d'attaque d'Opportunité), sauvegardes des monstres (Flamme sacrée ; Mains brûlantes et Vague tonnante = tous les adversaires au contact, poussée ; Enchevêtrement et Sommeil = adversaires à la même distance que la cible ; Charme-personne avec Avantage, le monstre charmé ne combat plus ; Injonction « Halte »), Projectile magique (3 fléchettes sur une cible), soins, concentration (jet de Constitution sur dégâts, fin des états imposés), Bénédiction, Bouclier de la foi, Armure du mage, Sanctuaire, Résistance (−1d4 sur les dégâts suivants, tout type), Crosse des druides, Bouclier lancé automatiquement en Réaction s'il transforme un coup en échec, un seul emplacement par tour ; commande `sort <nom> [adversaire]`, boutons web, tour automatique (sorts mineurs d'attaque, Mot de guérison)
6. [x] **Aventure écrite** : format générique `Rpg.Game.Adventures.Adventure` (JSON bilingue : accroche, contexte secret, quête ajoutée au monde, PNJ avec secrets, graphe de scènes — objectif, notes du MJ, lieu, tests prévus avec leur jet, indices, combats possibles, récompenses, suites ; une scène sans suite conclut l'aventure), validé au chargement (références, scènes atteignables, adversaires et jets connus du système) ; le prompt du MJ détaille seulement la scène en cours (+ liste des scènes et rappel en fin de conversation) ; **champs obligatoires de la réponse du MJ**, contraints par le schéma JSON (un petit modèle oublie les actions facultatives, pas un champ imposé par la grammaire) : `check` (test prévu tenté par le joueur → le moteur demande le jet avec le bon DD), `fight` (combat prévu qui éclate → le moteur le lance avec les bons adversaires, `IGameRules.FoeAction`), `scene` (scène où se trouve le personnage : en cours, une suite → clôture, résumé et présentation de la suivante ; dans la dernière scène « (fin de l'aventure) » → récompenses méritées, épilogue, fin du chapitre) ; la narration écrite avant un jet ou un combat déclenché ainsi est retirée (le modèle y racontait l'issue avant les dés) ; la partie continue librement après l'aventure ; progression sauvegardée (`GameSession.Adventure`). Choix de l'aventure : `rpg play adventures`, `rpg play new <perso> --adventure <id>`, liste déroulante de la page d'accueil web, progression affichée en jeu (`/monde`, en-tête web) ; API `GET /api/systems/{système}/adventures`, `NewGameRequest.AdventureId`. Première aventure SRD : **« Le sanctuaire du Gué-aux-Saules »** (`willowford-shrine`, 5 scènes : auberge, sentier des Ronces, ruines du sanctuaire, crypte, retour), combats de 50 à 75 PX tous évitables (ruse, discrétion, négociation, Religion), test d'équilibre (budget Élevé max) ; scénario de démonstration `sanctuaire-fr.json` (`--seed 4`)
   - Dette : pas de dégâts infligés par le MJ hors combat, donc pas de pièges à dégâts dans l'aventure ; les PX de fin de combat sont attribués par le moteur, ceux des issues sans combat par le MJ (`award_xp`, indiqués dans les récompenses de la scène)
7. [x] **Fiabilisation** : partie complète de l'aventure avec chacune des 4 classes sur Qwen3-14B, corrections ; scénario scripté par classe pour les tests ; dette de l'assistant de création CLI (réutiliser `Srd521CharacterCreator`, fait)
   - [x] Première passe (2026-11-01, Qwen3-14B / LM Studio, API REST) : Guerrier et Clerc jusqu'à la fin, Roublard mort dans la crypte (squelette), Magicienne morte face au loup (critique puis jets contre la mort). Corrigé : tests prévus ignorés (→ champ `check`), passages de scène oubliés ou inventés (→ champ `scene`), attaques résolues sans combat (→ champ `fight`), fin d'aventure jamais déclarée, récompenses en double, PX d'un combat redonnés par le MJ (refusés une fois par le moteur), repos implicites non appliqués (consigne), notes recopiées avec leurs variantes, secrets révélés par des PNJ qui ne les connaissent pas (consigne), **mort du PJ ignorée** (fiche `Dead`, épilogue sans action, partie terminée : saisie refusée, `GameStateDto.IsOver`), élision « Test d'Intelligence »
   - [x] Deuxième passe : Magicienne jusqu'au bout (combats loup, squelette, zombi ; calice replacé ; récompenses sans doublon). Corrigé : champ `scene` placé en premier (le modèle restait sur place après avoir écrit sa narration), `check`/`fight` ignorés quand la scène change, chaque test et combat prévu utilisable une fois (`AdventureProgress.Used`), noms courts des combats
   - [x] Troisième passe (2026-11-02, Roublard jusqu'au bout : discrétion, Dressage, Escamotage, deux défaites stabilisées, crypte apaisée sans combat). Décidé : mort du PJ selon les règles SRD (jets contre la mort), mais un PJ stabilisé après une défaite reprend connaissance à 1 PV (1d4 heures plus tard, le MJ décide de ce qu'ont fait les adversaires) ; le squelette de la crypte remplacé par un rat géant (simulation 40 combats × 4 classes : 25/40 défaites de la Magicienne contre le squelette, 13/40 contre le rat ; 2 rats pires à cause de Tactique de meute). Corrigé : narration retirée aussi quand le MJ demande lui-même un jet ou lance un combat ; actions du système données avant le résultat (récompenses, objet dépensé) non appliquées pendant l'aventure, le MJ les applique après ; issue prévue d'un test transmise avec son résultat ; changement de scène demandé avec un jet appliqué après sa narration (`PendingScene`) ; test prévu prioritaire sur un combat prévu nommé en même temps, consigne « une tentative risquée est d'abord un test » ; lieu en double au changement de scène ; récompenses déjà appliquées en quittant une scène signalées au début de la suivante ; nouveau test prévu « Dérober le calice » (Escamotage) ; **champs de décision du système** (`IGameRules.Decisions`, SRD : `rest`, placé après les actions) — repos noyés dans une longue phrase désormais appliqués, sans doublon quand le MJ recopie le champ en racontant le jet
   - [x] Distance de départ des combats prévus (2026-11-02) : un test prévu peut indiquer où il laisse le personnage (`AdventureCheck.Distance`, ex. « Dérober le calice » et « Se glisser derrière le rat » = au contact) ; un combat prévu qui éclate juste après (avant la saisie suivante du joueur) part de cette distance (`AdventureProgress.FightDistance`)
   - [x] Scénario scripté par classe (2026-11-02) : `systems/Srd521/scenarios/sanctuaire-{guerrier,roublard,clerc,magicien}-fr.json`, joués de bout en bout par `ClassScenarioTests` (champs `scene`/`check`/`fight`/`rest`, changement de scène en attente d'un jet, vol raté → combat au contact, récompense donnée avant un combat retenue, repos court avec dé de vie et Restauration arcanique non doublé, sorts hors combat — Bénédiction, Soins, Armure du mage, Sommeil —, fin d'aventure avec ou sans repos long) ; `RPG_SCENARIO_SEEDS` / `RPG_SCENARIO_DUMP` pour choisir la graine d'un nouveau scénario. Corrigé au passage : « jet de sauvegarde de Sagesse de les gobelins » → « des gobelins » (`RulesText.Of`)
   - [x] **Saisies à plusieurs intentions** (2026-11-02, à valider sur Qwen3-14B : latence, qualité des listes) : champs obligatoires `intents` en tête de réponse (ce que tente le joueur dans son dernier message, dans l'ordre : force le modèle à remarquer chaque partie de la phrase) et `remaining` après les actions (intentions laissées pour après un jet, un combat, un changement de scène) ; une fois la main rendue au joueur, le reste est affiché (« Le MJ s'arrête ici. Reste : … », événement `InputDeferred`) et proposé en boutons sur le web (ils remplissent la saisie, rien n'est rejoué automatiquement) ; transmis au MJ au début d'une nouvelle scène d'aventure. Filet déterministe `IPlayerCharacter.MissedIntent` (SRD : un sort connu nommé avec un verbe d'incantation, sans `cast_spell` ni mention dans `remaining`, sauf combat lancé) → remarque renvoyée une seule fois, le MJ peut garder sa réponse. Corrigé au passage : `cast_spell` donné avec un jet ou un combat pendant l'aventure n'est plus reporté comme une récompense (`GmActionDefinition.Declared`)
     - Partie de test (2026-11-02, Mira Clerc, Qwen3-14B, API REST) : « je lance Lumière et je prends le sentier » → sort **et** changement de scène appliqués ; « Assistance puis persuader le bailli » → sort appliqué avant le dé (+1d4 compté) puis test prévu demandé. Corrigé : `intents` rempli avec des types d'action (`["cast_spell"]`) et test prévu sauté → consigne avec exemple ; après un jet, le moteur rappelle au MJ l'annonce du joueur (`GmPrompts.RollResults`). Constaté : `remaining` jamais rempli par le modèle (il traite tout ou le raconte ; après un combat il a traité de lui-même l'intention restante) ; départ raconté après un jet sans changer le champ `scene` (le personnage reste dans la scène pour le moteur) ; 11 à 60 s par appel, comme avant
   - [x] **Propositions d'actions** (2026-11-02) : champ obligatoire `suggestions` après `remaining` (2 ou 3 actions courtes à l'infinitif, sans issue racontée ni secret, liste vide avant un jet ou un combat) ; le moteur retire ce qui répète le `reste`, garde 3 propositions au plus (`GameSession.Suggestions`, effacées par la saisie suivante, montrées seulement quand le joueur a la main) ; `TurnOutcome.Choices` = le reste puis les propositions ; web : boutons « Idées » au-dessus de la saisie (envoyés directement ; ceux du reste remplissent la saisie) ; CLI : liste numérotée, « 1 » envoie la première ; désactivable (`GameEngineOptions.SuggestActions`, `rpg play --no-suggestions`, configuration serveur `Game:SuggestActions`)
   - [x] **Départ raconté sans changer de scène** (2026-11-02) : filet déterministe `AdventureActions.MissedSceneChange` — une suite de la scène nommée à la fois dans ce qu'a annoncé le joueur (saisie, `intents`) et dans la narration (un mot d'au moins 5 lettres de son titre ou de son lieu, absent du titre et du lieu de la scène en cours), sans être reportée dans `remaining`, alors que `scene` reste la scène en cours → remarque renvoyée une fois (le MJ peut garder sa réponse) ; ignoré quand la réponse déclenche un test ou un combat, ou qu'un changement de scène attend déjà la fin d'un jet. Cas de la partie de test (« … avant de prendre le sentier » → jet → « vous prenez le sentier des Ronces » sans `scene`) couvert
   - [x] **Objets donnés ou retirés à tort** (2026-11-02) : consignes SRD — un objet découvert reste en place, `give_item` seulement quand le joueur le prend ou qu'on le lui remet, `take_item` seulement quand l'objet quitte vraiment le personnage (le montrer ou le tendre ne suffit pas), descriptions des actions précisées ; début de scène d'aventure : « le personnage vient d'arriver, il n'a encore rien pris ». Vérifié sur Qwen3-14B (Mira, sentier des Ronces) : fronde décrite sans être donnée ; propositions d'actions pertinentes (« interroger le bailli Aldric », « effrayer le loup », « contourner le loup sans être vu »), « 1 » envoie la première
   - Limites connues : `remaining` peu utilisé par Qwen3-14B ; une pause d'une heure à PV pleins donne « aucun » (sans effet de toute façon)

### Phase 5 — Magie et capacités de classe
- [x] **Montée au niveau 2** (2026-11-02) : niveau gagné dès que les PX atteignent le seuil (`Characters/Advancement`, plafonné à `MaxLevel` = 2, le plus haut niveau dont les aptitudes sont dans le contenu), PV fixes par niveau ajoutés aux PV actuels (un personnage à 0 PV reste à terre), emplacements par niveau (`SpellcastingGrant.Slots` = table par niveau de personnage) ; aptitudes du niveau 2 en données : Guerrier Fougue et Sens tactique, Roublard Ruse, Clerc Conduit divin (2 utilisations, 1 regagnée au Repos court) et un sort préparé de plus, Magicien Érudition (Expertise parmi Arcanes, Histoire, Investigation, Médecine, Nature, Religion — liste du SRD anglais ; le SRD français ajoute Intuition) et deux sorts au grimoire + un sort préparé de plus (`SpellChoiceGrant.FromSpellbook`) ; **choix en cours de partie** : contrat générique `IPlayerCharacter.PendingChoices` → `ICharacterChoices` (mêmes questions que la création, sans appel au MJ, `GameEngine.Choose`, événement `ChoicesMade`), API `POST …/games/{id}/choices` et `…/choices/apply`, `GameStateDto.PendingChoices`, panneau « Niveau 2 : choix à faire » sur la page de jeu (composant `CreationQuestionForm` partagé avec la création), CLI : rappel ★ et commande « choix »
- [x] **Fougue et Ruse en combat** (2026-11-02) : `Fight.ActionSurge()` (après l'action du tour, une action de plus qui ne peut pas être l'action Magie ; une utilisation par repos, sauvegardée en cours de tour), `Dash`/`Disengage(bonusAction)` avec Ruse ; commandes « fougue » / « action surge », « pointe bonus », « désengagement bonus » ; boutons web ; tour automatique : Fougue dès que l'action est faite, Pointe par Ruse pour garder l'action, Désengagement par Ruse pour tirer à distance (comme Fuite agile)
- [x] **Sens tactique** (2026-11-02) : sur un test de caractéristique raté demandé par le MJ, le moteur ajoute 1d10 quand ce dé peut le transformer en réussite et qu'il reste un Second souffle ; l'utilisation n'est dépensée qu'en cas de réussite (essayer ne coûte rien, d'où l'automatisme), détail affiché avec le jet
- [x] **Conduit divin en combat** (2026-11-02, `Combat/FightChannelDivinity.cs`) : action Magie, 2 utilisations ; Étincelle divine (1d8 + Sag : soins du personnage, ou dégâts radiants à un adversaire à 9 m ou moins, JS de Constitution pour la moitié — radiants plutôt que nécrotiques, ce qui contourne Robustesse de la non-vie), Renvoi des morts-vivants (JS de Sagesse de chaque Mort-vivant à 9 m : Effrayé et Neutralisé 10 rounds, il s'enfuit à chaque tour, fin dès qu'il subit des dégâts) ; commandes « étincelle <n> » / « étincelle soins » / « renvoi », boutons, tour automatique (Renvoi puis Étincelle de soins quand le personnage est En péril). Hors combat : pas d'action du MJ pour le Conduit divin (Soins et Mot de guérison suffisent pour l'instant)
- [x] **Niveau 3** (2026-11-02) : sous-classes du SRD (Champion, Voleur, Domaine de la Vie, Évocateur), emplacements et sorts du niveau 2
  - [x] **Emplacements de niveau supérieur** (2026-11-02) : table d'emplacements du niveau 3 (4 du niveau 1, 2 du niveau 2) ; un sort se lance avec l'emplacement le plus bas qui reste (après le lancer gratuit d'Initié à la magie), ou avec un emplacement choisi ; « Emplacement de niveau supérieur » en données (`SpellDefinition.Upcast` : dés de dégâts ou de soins, fléchettes, cibles en plus) pour Soins, Mot de guérison, Rayon traçant, Projectile magique, Mains brûlantes, Vague tonnante, Charme-personne et Injonction (cibles supplémentaires choisies par le moteur, les plus proches) ; commande « sort <nom> [adversaire] niveau N », boutons « (niv. 2) » pour les sorts renforcés, mode « niveau 2 » de `cast_spell` pour le MJ (proposé seulement si le contenu a des emplacements du niveau 2)
  - [x] **Sorts du niveau 2** (2026-11-02, 12 sorts, textes des deux SRD) : choix de sorts « jusqu'au niveau N » (`SpellChoiceGrant.UpToLevel`) et choix du niveau 3 (Clerc : un sort préparé de plus ; Magicien : deux sorts au grimoire et un préparé de plus)
    - Clerc : Aide (+5 PV maximum et actuels pendant 8 heures, perdus au Repos long), Immobilisation de personne (Humanoïdes seulement — dans le contenu : bandit, garde —, Paralysé, nouveau JS à la fin de chacun de ses tours), Restauration partielle (fin d'un état : Paralysé, Empoisonné, Aveuglé, Assourdi), Prière de guérison (10 minutes, hors combat, 2d8 sans modificateur), Arme spirituelle (attaque au lancement puis par une action Bonus à chaque tour, commande « arme <n> », bouton, tour automatique), Silence (narratif, rituel)
    - Magicien : Rayon ardent (une attaque par rayon, les suivants vont à l'adversaire le plus proche une fois la cible abattue), Fracassement (groupe à la distance de la cible), Toile d'araignée (groupe, Entravé), Foulée brumeuse (un cran plus loin de chaque adversaire, sans attaque d'Opportunité), Invisibilité (Invisible jusqu'à une attaque, des dégâts ou un sort ; s'applique au combat qui suit), Déblocage (narratif) ; Immobilisation de personne aussi
    - Un sort durable lancé sur une autre créature (Aide, Invisibilité, Armure du mage…) ne profite plus au personnage (Bénédiction exceptée)
    - Dettes : Prière de guérison ne donne pas les bénéfices du Repos court ni la limite d'une fois par Repos long ; Aide et Arme spirituelle lancées avec un emplacement supérieur au niveau 2 ne sont pas renforcées (réglé avec les sorts du niveau 3) ; un Artificiel n'a pas le Désavantage contre Fracassement (aucun dans le contenu)
  - [x] **Sous-classes et aptitudes du niveau 3** (2026-11-02), `MaxLevel` = 3 : la sous-classe est un choix d'option du niveau 3 (une seule par classe dans le SRD), proposée en cours de partie comme les autres choix
    - Guerrier Champion : Critique amélioré (Coup critique sur 19–20 avec les armes et à mains nues), Athlète accompli (Avantage à l'Initiative et aux tests de Force (Athlétisme))
    - Roublard : Visée appliquée (action Bonus sans s'être déplacé : Avantage à la prochaine attaque du tour, Vitesse 0 ; commande « visée », bouton, tour automatique avant une attaque sans déplacement), Attaque sournoise 2d6 ; Voleur : Mains lestes et Monte-en-l'air décrits au MJ (pas de mécanique d'objets ni d'escalade dans le moteur)
    - Clerc Domaine de la Vie : Disciple de la Vie (+2 + niveau de l'emplacement aux sorts de soins lancés par un emplacement), sorts toujours préparés (Aide, Bénédiction, Restauration partielle, Soins ; un sort déjà préparé n'est pas compté deux fois), Survivance (Conduit divin : jusqu'à 5 × niveau PV sans dépasser la moitié du maximum ; commande « survivance », bouton, tour automatique quand elle soigne plus qu'Étincelle divine)
    - Magicien Évocateur : Évocateur érudit (deux sorts d'Évocation du niveau 1 ou 2 ajoutés au grimoire, `SpellChoiceGrant.School`), Sort mineur appuyé (moitié des dégâts quand un sort mineur rate ou que la cible réussit son JS)
    - Dettes : le déplacement gratuit après un Coup critique (Athlète accompli) n'est pas proposé (réglé au niveau 5) ; Survivance ne soigne que le personnage (combat solo) et n'existe pas hors combat
- [x] **Niveaux 4 et 5** (2026-11-02) : Amélioration de caractéristique, Attaque supplémentaire, sorts du niveau 3…
  - [x] **Niveau 4** (2026-11-02), `MaxLevel` = 4 : l'aptitude Amélioration de caractéristique est un choix de don — dons généraux Amélioration de caractéristique (+2 à une valeur ou +1 à deux, 20 au maximum) et Empoigneur (prérequis : niveau 4, Force ou Dextérité 13 ; +1 en Force ou en Dextérité), dons d'origine, dons de Style de combat pour le Guerrier ; les choix du don pris sont rangés sous l'identifiant du choix de don, ce qui permet de reprendre un don répétable (Doué, Amélioration de caractéristique) ; en cours de partie : don, puis « +2 à une / +1 à deux », puis la ou les caractéristiques (valeurs actuelles affichées). Guerrier : trois Second souffle, quatrième type d'arme pour les bottes ; Clerc : un sort mineur et un sort préparé de plus, emplacements 4/3 ; Magicien : un sort mineur, deux sorts au grimoire, un sort préparé de plus, emplacements 4/3
    - Dettes : Empoigneur n'apporte que son augmentation de caractéristique (pas de Lutte dans le moteur) ; le Style de combat ne peut pas être échangé en gagnant un niveau
  - [x] **Sorts du niveau 3** (2026-11-02, 15 sorts, textes des deux SRD) avec les emplacements du niveau 5 (4/3/2) et ses choix de sorts (Clerc : deux sorts préparés de plus, des niveaux 1 à 3 ; Magicien : deux sorts au grimoire et deux préparés de plus) ; Domaine de la Vie : Mot de guérison de groupe et Retour à la vie toujours préparés au niveau 5
    - Clerc : Esprits gardiens (l'Émanation de 4,50 m = la zone de contact : JS de Sagesse à l'incantation, quand un adversaire arrive au contact et à la fin de son tour, une fois par tour, 3d8 radiants ou la moitié), Mot de guérison de groupe (action Bonus, 2d4 + modificateur), Retour à la vie, Communication avec les morts, Lumière du jour (narratifs)
    - Magicien : Boule de feu (groupe à la distance de la cible, 45 m), Éclair (groupe, Ligne de 30 m), Motif hypnotique (groupe, Charmé : ne combat plus jusqu'à ce qu'il subisse des dégâts), Hâte (CA +2, Vitesse doublée, Avantage aux JS de Dextérité, action de Hâte après l'action du tour : une attaque d'arme, Pointe ou Désengagement — boutons « Hâte : … », tour automatique ; léthargie pendant le tour suivant quand le sort prend fin), Caresse du vampire (attaque de sort au corps à corps, 3d6 nécrotiques, récupère la moitié ; de nouveau par l'action Magie aux tours suivants : commande « caresse <n> », bouton, tour automatique), Contresort, Vol, Petite hutte (rituel) (narratifs) ; Dissipation de la magie et Délivrance des malédictions pour les deux classes (narratifs)
    - Le niveau d'emplacement d'un sort durable est gardé (`CharacterSheet.ActiveSpellSlots`) : Aide (+5 PV par niveau au-delà du 2e), attaques suivantes d'Arme spirituelle et de Caresse du vampire, dégâts d'Esprits gardiens
    - Dettes : Esprits gardiens ne réduit pas la Vitesse des adversaires ; l'action de Hâte ne propose ni Furtivité ni Utilisation ; Contresort n'a pas d'usage (aucun adversaire du contenu ne lance de sort) ; Mot de guérison de groupe ne soigne que le personnage (combat solo)
  - [x] **Aptitudes du niveau 5** (2026-11-02), `MaxLevel` = 5, bonus de maîtrise +3, sorts mineurs renforcés, Attaque sournoise 3d6
    - Guerrier : Attaque supplémentaire (deux attaques par action Attaque, aussi avec Fougue), Décalage tactique (après Second souffle)
    - Roublard : Frappe malicieuse (commandes « frappe croc-en-jambe » / « frappe repli », boutons ; un dé d'Attaque sournoise de moins, appliquée par la prochaine Attaque sournoise du tour ; Croc-en-jambe : JS de Dextérité DD 8 + Dex + maîtrise ou À terre, taille G au plus), Esquive instinctive (la Réaction divise par deux les dégâts de la première attaque qui touche)
    - Clerc : Calcination de Mort-vivant (Renvoi des morts-vivants : (Sag)d8 dégâts radiants à chaque Mort-vivant qui rate son JS, sans mettre fin au renvoi)
    - Magicien : Mémorisation de sort (après un Repos court, choix en cours de partie « Mémorisation de sort » : garder ses sorts, ou remplacer un sort préparé par un sort du grimoire que son choix de préparation autorise ; disparaît au Repos long)
    - Déplacement gratuit (Décalage tactique, Repli, et Athlète accompli après un Coup critique — dette du niveau 3 réglée) : en zones, la moitié de la Vitesse suffit à sortir de l'allonge, donc à ce tour un recul hors du contact ne coûte pas de déplacement et ne provoque pas d'attaque d'Opportunité ; impossible avec une Vitesse de 0 (Visée appliquée)
    - Dettes : l'effet Poison de Frappe malicieuse demande un matériel d'empoisonneur, absent du contenu ; le tour automatique n'utilise pas Frappe malicieuse ; Esquive instinctive est toujours jouée sur la première attaque qui touche
- Emplacements, préparation, concentration, rituels, sorts à sauvegarde / attaque, zones d'effet
- Sorts des 4 classes de départ puis tout le SRD ; capacités de classe niveaux 1–5

- [x] **Classes manquantes du SRD** (demandé le 2026-11-02, terminé le 2026-11-03), niveaux 1 à 5 avec leur sous-classe : Barbare, Barde, Druide, Moine, Paladin, Rôdeur, Ensorceleur, Occultiste
  - [x] Équipement de départ : paquetages d'explorateur et d'artiste, sac de couchage, costume, miroir, lanterne sourde, matériel d'herboriste, instruments de musique, outils d'artisan, focaliseurs arcaniques (cristal, orbe) et druidiques (bâton en bois, branche de houx)
  - [x] **Barbare** (2026-11-02) : Rage (2 puis 3 utilisations, +2 aux dégâts des attaques de Force, Résistance aux dégâts contondants, perforants et tranchants, Avantage aux JS de Force, ni sorts ni Concentration ; prolongée par un jet d'attaque ou une action Bonus, sinon fin du tour ; commandes « rage », « prolonger »), Défense sans armure, Bottes d'arme (armes de corps à corps), Sens du danger, Témérité (commande « témérité », avant la première attaque), Savoir primal (compétence), Voie du Berserker : Frénésie, Amélioration de caractéristique, Attaque supplémentaire, Déplacement rapide ; tour automatique : Rage, Témérité tant qu'il n'est pas En péril
    - Dettes : Savoir primal ne transforme pas les tests en tests de Force ; la Rage n'existe qu'en combat
  - [x] Listes de sorts : les sorts du contenu portent les listes de classes de leur en-tête dans le SRD (Barde, Clerc, Druide, Ensorceleur, Magicien, Occultiste, Paladin, Rôdeur)
  - [x] **Paladin** (2026-11-02) : Imposition des mains (réserve de 5 × niveau PV, action Bonus, commande « imposition [PV] »), Sorts (Charisme, 2 à 6 sorts préparés, emplacements 2/2/3/3/4+2), Bottes d'arme, Style de combat (don ou Combattant béni : deux sorts mineurs de Clerc lancés avec le Charisme), Châtiment de paladin (Châtiment divin toujours préparé, une fois sans emplacement), Conduit divin (Perception divine, narrative), Serment de Dévotion (sorts toujours préparés, Arme sacrée : + Charisme aux attaques au corps à corps, commande « arme sacrée »), Attaque supplémentaire, Fidèle destrier ; 16 sorts de Paladin (textes des deux SRD) dont Châtiment divin (+1d8 contre Fiélons et Morts-vivants), Châtiment de fournaise (brûle à chaque tour jusqu'à un JS de Con), Châtiment de révélation (Avantage aux attaques contre la cible), Faveur divine, Héroïsme, Protection contre le mal et le bien, Arme magique ; un châtiment se prépare (« sort châtiment divin [niveau N] ») et se lance au prochain coup au corps à corps qui touche (non dépensé sur un raté)
    - Dettes : Imposition des mains n'existe qu'en combat et ne guérit pas l'état Empoisonné ; Appel de destrier, Lien de protection et Perception divine sont narratifs ; Arme magique s'applique à toutes les armes du personnage
  - [x] **Rôdeur** (2026-11-02) : Sorts (Sagesse, 2 à 6 sorts préparés, emplacements 2/2/3/3/4+2), Ennemi juré (Marque du chasseur toujours préparée, 2 puis 3 lancers sans emplacement), Bottes d'arme, Fin explorateur (Expertise, deux langues), Style de combat (don ou Combattant druidique), Chasseur (Savoir du Chasseur narratif, Proie du chasseur : Goût du sang ou Briseur de hordes), Amélioration de caractéristique, Attaque supplémentaire ; 17 sorts de Rôdeur, dont Marque du chasseur (+1d6 dégâts de force à chaque attaque qui touche la cible ; la marque se déplace par une action Bonus quand la cible tombe), Frappe piégeuse (aussi à distance : JS de Force ou Entravé, 1d6 perforants à chaque tour), Peau d'écorce (CA 17 au minimum), Grande foulée (+3 m), Passage sans trace (+10 en Discrétion) ; tour automatique : Marque du chasseur d'abord
    - Dettes : Savoir du Chasseur ne montre pas les résistances ; Briseur de hordes vise un adversaire à la même distance (pas « à 1,50 m de la cible ») et est automatique ; Amélioration de caractéristique (sort), Croissance d'épines, Bourrasque, Nappe de brouillard sont narratifs
  - [x] **Moine** (2026-11-02) : Arts martiaux (dé 1d6 puis 1d8, Dextérité, attaque à mains nues par une action Bonus), Défense sans armure, Credo du Moine (Déluge de coups, Patience défensive, Porté par le vent), Déplacement sans armure, Métabolisme surnaturel (automatique au début du combat), Déviation d'assaut (automatique, renvoi pour 1 point de Credo), Credo de la Paume (Technique de la Paume : renversement par défaut), Chute ralentie (narrative), Attaque supplémentaire, Frappe étourdissante ; outil ou instrument au choix
  - [x] **Ensorceleur** (2026-11-03) : Sorts (Charisme, 4 puis 5 sorts mineurs, 2 à 9 sorts préparés), Sorcellerie innée (DD +1, Avantage aux attaques de sort ; commande « innée »), Réserve arcanique (points de Sorcellerie ; « convertir N » transforme un emplacement en points, « emplacement N » l'inverse par une action Bonus), Métamagie (deux options ; mot-clé dans « sort … accéléré|renforcé|intensifié|chercheur|ample|jumeau|étendu|transmuté|subtil|prévenant »), Sorcellerie draconique (Résistance draconique : +1 PV par niveau, CA 10 + Dex + Cha ; sorts draconiques), Restauration ensorcelée ; 8 sorts (Éruption ensorcelée, Contact glacial, Bouffée de poison, Aspersion acide, Orbe chromatique, Modification d'apparence, Souffle du dragon, Terreur)
    - Dettes : un emplacement créé ne fait que regagner un emplacement dépensé ; la Métamagie n'existe qu'en combat ; Sort prévenant et Sort subtil sans effet mécanique ; Orbe chromatique et Éruption ensorcelée choisissent le type le plus efficace, sans rebond ni dés explosifs ; Terreur : les créatures effrayées fuient sans lâcher leur arme
  - [x] **Occultiste** (2026-11-03) : Magie de pacte (Charisme, emplacements tous du même niveau, regagnés au Repos court : 1, 2, 2 du 2e niveau, 2 du 3e niveau au niveau 5 ; un sort se lance au niveau de l'emplacement), Manifestations occultes (1, 3 puis 5 ; dons de la catégorie « invocation » avec prérequis : Armure d'ombres, Décharge déchirante, Décharge répulsive, Esprit occulte, Enseignement des Premiers-Nés, Lame assoiffée, Maître des formes, Maître des ombres, Pacte de la lame, Pacte du grimoire, Perception transférée, Saut d'outre-monde, Vision du diable — sorts « à volonté » sans emplacement), Rouerie magique (narrative), Protecteur Fiélon (Bénédiction du ténébreux : PV temporaires à chaque adversaire abattu ; sorts du Fiélon) ; 14 sorts dont Décharge occulte (deux rayons au niveau 5), Maléfice (+1d6 nécrotiques, déplaçable), Représailles infernales (Réaction automatique quand le personnage subit des dégâts), Épine mentale, Fou rire, Nuage nauséabond
    - Dettes : Rouerie magique sans mécanique ; Pacte de la lame s'applique à toutes les armes de corps à corps du personnage et Lame assoiffée à toutes ses attaques ; Pacte de la chaîne, Frappe occulte et les manifestations des sorts absents du contenu ne sont pas proposées ; Fou rire n'impose que Neutralisé (ni À terre ni nouveau JS) ; Nuage nauséabond impose Empoisonné une fois
  - [x] **Barde** (2026-11-03) : Inspiration bardique (modificateur de Charisme utilisations, d6 puis d8), Sorts (Charisme, 2 puis 3 sorts mineurs, 4 à 9 sorts préparés), Expertise, Touche-à-tout (moitié du bonus de maîtrise aux tests de compétences non maîtrisées), Collège du Savoir (trois compétences, Mots cinglants : Réaction automatique qui retranche le dé d'Inspiration d'une attaque qui touche quand il peut la faire rater), Source d'inspiration ; trois instruments maîtrisés et un instrument de départ au choix ; sorts Moquerie cruelle (Désavantage à la prochaine attaque) et Murmures dissonants (repousse)
    - Dettes : l'Inspiration bardique ne se donne qu'à d'autres créatures (aucune en solo) ; Mots cinglants ne réduit pas les dégâts ni les tests ; dépenser un emplacement pour regagner une Inspiration n'est pas géré
  - [x] **Druide** (2026-11-03) : Sorts (Sagesse, 2 puis 3 sorts mineurs, 4 à 9 sorts préparés), Druidique (langue, Communication avec les animaux toujours préparé), Ordre primitif (Mage ou Gardien), Forme sauvage (formes connues parmi les Bêtes du contenu : 4 de FP 1/4 puis 2 de FP 1/2 ; en combat, CA, Vitesse et attaques de la Bête, PV conservés, PV temporaires = niveau, pas de sorts ; « forme loup », « reprendre » ; fin à 0 PV ou Neutralisé), Compagnon sauvage (narratif), Cercle de la Terre (sorts du terrain choisi ; Aval de la terre : JS de Constitution du groupe visé, 2d6 nécrotiques, 2d6 PV au personnage si la sphère est au contact), Regain sauvage (un emplacement redonne une Forme sauvage) ; 4 bêtes du SRD ajoutées (rat, araignée, cheval de selle, sanglier) ; 6 sorts (Poussière d'étoile, Flammes, Lueurs féeriques, Flou, Rayon empoisonné, Tempête de neige)
    - Dettes : le terrain du Cercle ne change pas aux Repos longs ; la Bête ne remplace ni les valeurs physiques ni les JS du personnage ; Flammes et Tempête de neige sont narratifs ; Forme sauvage n'existe qu'en combat

### Phase 6 — Progression complète
- Niveaux 1–20, toutes les classes et sous-classes SRD, dons, repos, objets magiques, harmonisation

### Phase 7 — Monde et mémoire long terme
- Mémoire hiérarchique (faits, résumés, recherche sur PNJ / lieux passés)
- Outils de requête pour le MJ (`query_npc`, `query_location`)
- Génération de contenu (donjons, tables aléatoires SRD)

#### Conception : cohérence de l'univers (proposée le 2026-11-03, à valider)

Constat : `WorldState` (cœur générique, `Rpg.Game/World`) ne contient que des lieux à plat (nom + description, sans liens ni distances), des PNJ (description, attitude, dernier lieu, `Notes`), des quêtes et des `Facts`, le tout injecté en bloc dans le prompt. Quand la partie grandit, le prompt gonfle et rien ne dit « qui sait quoi », « qui a dit quoi au PJ » ni « qu'est-ce qui est à côté de quoi ».

Principes :
- **Le moteur reste la source de vérité** : toute écriture passe par une action du MJ validée (comme `create_npc` aujourd'hui). La lecture peut être poussée par le moteur (prompt) ou tirée par le modèle (outils), jamais l'écriture.
- **Utile à tous les modèles** : les modèles locaux n'utilisent pas d'outils (JSON contraint, pas de tool calling) ; la sélection du contexte pertinent est donc faite **par le moteur**, de façon déterministe. Les outils (MCP) ne sont qu'un bonus pour les modèles qui savent s'en servir.
- Générique (cœur) : rien de propre à un système de règles ; les distances sont des temps de trajet narratifs, pas des unités du SRD.

Étapes :
1. **Modèle du monde enrichi** (`Rpg.Game/World`, sauvegardes compatibles : champs optionnels)
   - Lieux : `Kind` (région, ville, quartier, bâtiment, route, site), `ParentId` (bâtiment → quartier → ville → région), `Links` (lieu voisin + temps de trajet + moyen : à pied, cheval, bateau), `Tags`.
   - PNJ : séparer ce que le PNJ **sait** (`Knows`), ce qu'il **a dit au PJ** (`Told`, avec la scène), ce qu'il **cache** (`Secrets`, connu du MJ seul) et les notes du MJ (`Notes`) ; `LastSeen` (lieu + scène) ; relations avec d'autres PNJ.
   - Faits : un fait est rattaché à des sujets (lieux, PNJ, quêtes) et à la scène qui l'a établi, pour pouvoir le retrouver.
   - Nouvelles actions validées : `create_location` (avec parent et liens vers des lieux connus), `link_locations`, `npc_told` (le PNJ a révélé quelque chose au PJ), `npc_learns`, `record_fact` avec sujets ; éventuellement `travel` (le moteur résout le trajet : durée, rencontres aléatoires plus tard).
2. **Sélection du contexte par le moteur** (`GmPrompts`) au lieu de l'injection en bloc : lieu actuel + parents + voisins directs, PNJ présents, PNJ / lieux / quêtes nommés dans le dernier message du joueur et dans la scène en cours, faits rattachés à ces sujets ; le reste en une ligne (nom seul) pour que le MJ sache qu'il existe. Appariement par noms et liens d'abord (déterministe, testable), recherche plein texte plus tard si besoin ; pas d'embeddings au départ.
3. **Serveur MCP en lecture seule** (pour Claude Code ou tout modèle à outils) : `lookup_npc`, `lookup_location`, `nearby_locations`, `search_facts`, `npc_knowledge` sur le même magasin ; branché via `--mcp-config` par le `ClaudeCodeProvider` (phase 8). Aucun outil d'écriture : le modèle continue d'émettre ses actions dans sa réponse JSON.
4. **Cadre de campagne avant la partie** : détaillé ci-dessous (« Monde, campagne, scénario »).

Tests : sélection du contexte (golden sur des mondes construits à la main), validation des nouvelles actions, migration des anciennes sauvegardes, scénario scripté où un PNJ doit se souvenir de ce qu'il a dit trois scènes plus tôt.

#### Conception : monde, campagne, scénario (validée le 2026-11-03)

Objectif : distinguer trois niveaux de contenu, chacun **figé** (le livre acheté dans le commerce, ou écrit avec un assistant puis enregistré) et **dynamique** (son état dans une partie : PNJ ajoutés par le MJ, morts, déplacés, attitudes qui changent).

| Niveau | Contenu figé | Exemple livré |
|---|---|---|
| **Monde** | géographie (régions → villes → lieux, routes), factions, histoire, ton, PNJ notables (avec statistiques du système), faits de canon | `willow-vale` (Le Val des Saules) |
| **Campagne** | un monde + ses propres lieux, PNJ, factions (surcharges) ; accroche, vérité cachée, lieu de départ ; liste ordonnée de scénarios ; niveau de départ | `willow-vale-chronicles` |
| **Scénario** | = `Adventure` : accroche, arrière-plan secret, quête, graphe de scènes écrites (tests prévus, rencontres, indices, sorties) | `willowford-shrine` |
| **Scène** | scène écrite d'un scénario | « Le sentier des Ronces » |

Découpage d'une partie : une partie suit une campagne, ou un monde seul (partie libre dans ce monde), ou un scénario seul, ou rien (le MJ invente tout). Correspondance avec `StoryState` : **un chapitre joué = un scénario**, une scène jouée = une scène écrite (déjà le cas avec les aventures).

Décisions (2026-11-03) :
- **Monde, campagne et scénario dépendent du système de règles** (un monde peut contenir des statistiques : `SettingNpc.Creature`). Stockés par système ; un outil de conversion d'un système à un autre viendra plus tard.
- **Contenu des joueurs monolingue** : un champ `language` ("fr"/"en") obligatoire, textes en chaînes simples (`LocalizedTextJsonConverter(monolingual: true)`, `Adventure.PlayerJsonOptions`) ; jouable seulement dans sa langue. Le contenu livré reste bilingue (vérifié au chargement).
- **Copie figée** : une partie copie à sa création le monde, la campagne et ses scénarios dans sa sauvegarde (`GameSession.Setting`, `GameSetting`) ; modifier ou supprimer le contenu ne touche jamais une partie commencée. Pas de surcouche.
- **Le monde ne grossit pas le prompt** : le moteur sélectionne ce qui est utile.

Fait (2026-11-03) :
- [x] Définitions figées (`Rpg.Game/Settings`) : `WorldDefinition`, `CampaignDefinition` (base `SettingLayer` : lieux `SettingLocation` avec `Kind`, `Parent`, `Links` + temps de trajet, `Secret` ; factions ; PNJ `SettingNpc` avec attitude, `Status`, lieu, factions, secret, `Creature` ; faits), `ResolvedSetting` (monde + surcharges de la campagne : même id = remplacement). Validation : ids, doublons, parents (cycles), liens, lieux et factions des PNJ, créatures (`IGameRules.ValidateFoe`), noms en double (le MJ cherche par nom), monde et scénarios de la campagne, langues compatibles, lieu de départ
- [x] Bibliothèque `SettingLibrary` : contenu du système (`IGameRules.Worlds` / `Campaigns` / `Adventures`, embarqué) puis contenu du joueur dans `<saves>/<system id>/worlds|campaigns|adventures/*.json` (fichier invalide ignoré et signalé dans `Errors`, id déjà pris refusé) ; `Save` (validation puis écriture monolingue) pour les futurs éditeurs ; `Setup(world, campaign, adventure)` → `GameSetting` + scénario de départ
- [x] Copie figée dans la partie (`GameSession.Setting`) ; `GameEngine` prend l'aventure dans la copie (anciennes sauvegardes : dans le système)
- [x] État dynamique (`WorldState.From`) : lieux (`SourceId`, `Kind`, `ParentId`, `Links`, `Secret`, `Visited`), factions, PNJ (`SourceId`, `Status` vivant/mort/disparu, `Met`, factions, `Secret`, `Creature`), faits de canon ; lieu de départ de la campagne = lieu actuel. `create_npc` sur un PNJ du monde pas encore rencontré = rencontre (garde sa description) ; un PNJ mort ne revient pas ; `update_npc` a un paramètre `status` (absent = inchangé) ; `change_location` vers un lieu du monde le marque visité
- [x] Prompt du MJ : section « Cadre » (ton du monde, accroche et vérité cachée de la campagne) ; monde sélectionné par le moteur (lieu actuel + secret, « Situé dans », « À proximité » avec trajets, PNJ rencontrés et PNJ vivants présents à proximité en détail, le reste en noms seuls, au plus `MaxListedNames`) ; ouverture au lieu de départ
- [x] CLI `rpg play worlds|campaigns|adventures`, `play new … --world <id> | --campaign <id> [--adventure <id>]` ; API `GET /api/systems/{system}/worlds|campaigns`, `NewGameRequest.WorldId/CampaignId`, `GameSummaryDto.Campaign` ; page d'accueil web : choix campagne / monde / aventure
- [x] Contenu SRD d'exemple : monde `willow-vale` et campagne `willow-vale-chronicles` (les lieux de `willowford-shrine` portent les mêmes noms que ceux du monde)

À faire :
- [ ] **Enchaînement des scénarios d'une campagne** (`CampaignProgress` : scénario en cours, terminés ; fin d'un scénario → fin de chapitre → scénario suivant) ; aujourd'hui seul le premier scénario est joué, puis partie libre dans le monde
- [ ] Scénario rattaché à une campagne : références `npc:<id>` / `location:<id>` vers le monde au lieu de redéfinir PNJ et lieux ; rencontre visant un PNJ (`AdventureFoe.Npc`) → le PNJ meurt quand le combat le tue (le moteur applique)
- [ ] `update_location` (lieu détruit, changé) ; PNJ : `Knows` / `Told`, relations (cf. étape 1 de la conception précédente)
- [ ] **Assistants de création** : voir « Création de contenu avec un chatbot » ci-dessous (consigne + import, MCP, génération automatique, aide par section)
- [ ] Outil de conversion d'un monde / d'une campagne d'un système de règles à un autre
- [ ] Import / export depuis l'interface web ; SQLite plus tard

Tests faits : validation (références cassées, cycles, noms en double, créatures), surcharge par la campagne, copie à la création puis contenu supprimé sans effet sur la partie, anciennes sauvegardes sans copie, contenu joueur monolingue (chargement, erreurs, enregistrement, langue de la partie), sélection du prompt, rencontre / mort / statut des PNJ, campagne et monde joueur par l'API, contenu SRD (validité, noms alignés avec l'aventure). À venir : enchaînement de deux scénarios, PNJ tué en combat, assistant LLM avec `ScriptedProvider`.

#### Conception : création de contenu avec un chatbot (validée le 2026-11-03)

Constat : les chatbots grand public (ChatGPT, Claude.ai, Le Chat, Gemini…, gratuits ou par abonnement) écrivent bien mieux un monde ou une aventure qu'un modèle local, mais n'ont pas d'API vers notre serveur. Le moteur sait déjà valider et enregistrer un fichier : il lui faut une **consigne complète** à donner au chatbot et un **import tolérant** de sa réponse. La validation reste celle du moteur (`Validate`, `SettingLibrary`), quel que soit l'auteur.

Étapes :
1. [x] **Cœur** (2026-11-03) (`Rpg.Game/Settings`) : `ContentAuthoring.Prompt(kind, language, rules, library, demande, contexte)` = rôle, demande du joueur, ce qu'est un monde / une campagne / une aventure, règles (un seul bloc JSON, `language`, ids, références, contenu original), partie propre au système (`IGameRules.AuthoringGuide` : créatures avec FP et PX, format des jets prévus, distances, budget de rencontres), contexte (le monde d'une campagne ou d'une aventure, les aventures disponibles), schéma JSON généré depuis les types (`JsonSchemaExporter`), exemple réel ramené à une langue. `ContentAuthoring.Import(kind, texte collé, …)` : extrait le JSON (bloc markdown ou texte autour tolérés), propriétés inconnues refusées (fautes de frappe), validation complète (y compris les jets prévus par le système : `IGameRules.ValidateRoll`), erreurs + **message de correction** prêt à recoller au chatbot ; le type est deviné (`GuessKind`), la langue imposée, un id du système refusé, un id du joueur remplacé ; `SettingLibrary.PlayerContent` / `Delete`
2. [x] **CLI** (2026-11-03) : `rpg author prompt world|campaign|adventure [--request "…"] [--world <id>] [--campaign <id>] [--no-example] [--out fichier]`, `rpg author import <fichier | -> [--kind …] [--check]` (affiche les erreurs et le message de correction, enregistre si valide), `rpg author list` (`content` est déjà une commande du SRD)
3. [x] **Web** `/content` (menu « Créer », 2026-11-03) : type, langue, monde, souhaits, « Copier la consigne », réponse collée, « Vérifier » (erreurs, aperçu, remplacement), « Copier la demande de correction », « Enregistrer », liste de vos contenus avec suppression et fichiers refusés ; API `GET /api/systems/{system}/content`, `POST …/content/prompt`, `POST …/content/import` (vérifie), `POST …/content` (enregistre si valide), `DELETE …/content/{kind}/{id}`
4. [x] **Serveur MCP de création** (local, 2026-11-03) : les mêmes fonctions exposées comme outils à un chatbot qui sait les utiliser (Claude Desktop, Claude Code, connecteurs ChatGPT…) : `content_guide` (consigne, schéma et règles d'un type de contenu), `list_content`, `get_content` (un monde pour s'en inspirer ou y rattacher une campagne), `validate_content` (erreurs), `save_content` (contenu du joueur seulement, après validation). Le chatbot écrit, valide et corrige seul, puis enregistre. D'abord local en stdio (`rpg mcp`, sur la machine du joueur, écrit dans ses sauvegardes), plus tard en HTTP sur le serveur distant avec authentification (phase 8). Même magasin que le serveur MCP en lecture de la phase 7 (étape 3), avec en plus les outils d'écriture **réservés au contenu du joueur** (jamais à l'état d'une partie) — fait : projet `src/Rpg.Mcp` (SDK officiel `ModelContextProtocol` 2.3.1 ; `ContentTools`, `ContentMcpServer`), `rpg mcp` (stdio) et `rpg mcp config` (configuration Claude Desktop / Claude Code) ; aucune suppression exposée, contenu du système non remplaçable. Reste : transport HTTP sur le serveur (`ModelContextProtocol.AspNetCore`, authentification) pour les connecteurs distants (ChatGPT, Claude.ai)
5. [x] **Génération automatique** (2026-11-03) avec un modèle configuré (`ClaudeCodeProvider` = abonnement Claude, ou modèle local) : `ContentGenerator.GenerateAsync` = même consigne, réponse contrainte par le schéma (`--no-schema` pour les serveurs stricts), erreurs renvoyées au modèle (2 corrections par défaut), rien n'est enregistré sans le joueur ; nouveau rôle de modèle **Auteur** (`ModelRole.Author`, réglages du MJ par défaut, section `LlmAuthor`, panneau dans Outils) ; CLI `rpg author generate`, API `POST …/content/generate`, bouton « faire écrire par le modèle auteur » (réponse placée dans l'étape 2). Essai réel : un monde de 13 lieux valide au premier essai avec Claude Code (sonnet)
6. [ ] **Aide section par section** (« ajoute 5 villages à cette région », « complète ce PNJ ») sur la même mécanique, puis éditeurs de formulaires

Tests : consigne (contient schéma, règles, créatures, contexte), import (bloc markdown, texte autour, JSON invalide, propriété inconnue, jets prévus invalides, langue imposée, id du système refusé), message de correction, commandes CLI, API, outils MCP avec un faux client.

### Phase 8 — Modèles en ligne et finition
- [x] `ClaudeCodeProvider` (`LlmProviderKind.ClaudeCode`, preset `claude-code`, 2026-11-03) : le serveur et le CLI lancent un `claude -p` neuf par appel (abonnement Claude Code, sans clé API) — prompt système par fichier, transcription de la scène sur l'entrée standard, `--json-schema` pour la réponse du MJ, aucun outil, aucune session conservée. Le prompt étant reconstruit à chaque appel (résumés + scène en cours), le contexte reste borné sans avoir à vider de session. Plus tard : `--mcp-config` vers le serveur MCP du monde (phase 7, étape 3)
- Providers natifs Anthropic / OpenAI (tool calling natif, prompt caching), gestion sécurisée des clés, suivi du coût
- Grille tactique optionnelle, cartes, export de partie

#### Conception : serveur distant et modèles fournis par les joueurs (proposée le 2026-11-03)

Cible : le service est déployé sur un serveur, qui fournit ou non des modèles. Chaque rôle de modèle (MJ, résumés, plus tard extracteur) d'une partie est servi soit par le serveur, soit par un **fournisseur connecté** (un utilisateur qui prête son modèle). Le moteur ne change pas : il reçoit toujours des `ILlmProvider`, et reste seul arbitre (une réponse venue d'un fournisseur est validée comme les autres).

Principes :
- **Fournisseur ≠ joueur qui agit** : l'appel part chez le fournisseur attaché à la partie pour ce rôle, jamais « chez l'appelant ». Une partie solo où le joueur fournit son modèle n'est qu'un cas particulier ; le jour où le multijoueur existera (hors périmètre pour l'instant : le moteur ne gère qu'un personnage), un joueur pourra servir de MJ pour les autres sans changer le réseau.
- **Rien du prompt n'est affiché chez le fournisseur** : son interface montre seulement l'état (connecté, appel en cours, modèle, durée). Le prompt (secrets de l'aventure compris) transite par sa machine ; on accepte qu'il puisse le lire en inspectant le trafic. `ClaudeCodeProvider` ne garde aucune trace (`--no-session-persistence`, fichiers temporaires supprimés, pas de fenêtre).
- **Les clés API et URL locales du fournisseur ne passent jamais par le serveur.**

Étapes :
1. **Comptes** : authentification de l'API et du hub ; sauvegardes, personnages et réglages par utilisateur (avec la migration SQLite) ; réglages de l'administrateur (modèles offerts par le serveur, quotas) séparés de ceux des utilisateurs.
2. **Registre des fournisseurs** (serveur) : un client connecté au hub s'annonce fournisseur (rôles, modèle, capacités : streaming, schéma JSON) ; une partie mémorise pour chaque rôle « serveur » ou « utilisateur X ». `RemoteLlmProvider : ILlmProvider` appelle la connexion du fournisseur (`Clients.Client(id).InvokeAsync<…>`, client results SignalR ; `MaximumParallelInvocationsPerClient` ≥ 2), le streaming remonte par une méthode du hub avec un identifiant d'appel puis est relayé aux joueurs de la partie. Fournisseur absent → partie en pause (« en attente du MJ ») ou repli sur un modèle du serveur s'il en offre ; déconnexion en plein tour → tour annulé, sauvegarde intacte. Le repli REST ne peut pas déléguer.
3. **Pont local `rpg llm host --server <url>`** (CLI) : se connecte au hub comme fournisseur et sert les appels avec les providers existants (LM Studio, Ollama, `ClaudeCodeProvider`…) — pas de CORS, pas d'accès au réseau local depuis une page HTTPS, pas d'onglet à garder ouvert. Affiche seulement l'état des appels.
4. **Fournisseur dans le navigateur** (optionnel) : `Rpg.AI` dans `Rpg.Web` (`OpenAiCompatibleProvider` sur `HttpClient`, `SetBrowserResponseStreamingEnabled`), réglages en localStorage, ping et test depuis le navigateur ; contraintes : CORS du serveur local (LM Studio « Enable CORS », `OLLAMA_ORIGINS`), autorisation d'accès au réseau local de Chrome ; pas de `ClaudeCodeProvider`.
5. **Quotas et suivi du coût** des modèles fournis par le serveur.

Tests : faux fournisseur connecté au hub (`WebApplicationFactory`) qui répond à la place du modèle, streaming relayé, fournisseur déconnecté en plein tour (sauvegarde intacte), partie en pause puis reprise, le fournisseur ne reçoit que les appels de ses parties.

## Stratégie de test

| Niveau | Outil | Modèle requis ? |
|---|---|---|
| Règles unitaires | xUnit, dés seedés ou `IRandomSource` scripté | Non |
| Scénarios (exploration, combat) | `ScriptedProvider` + seed → journal d'événements golden | Non |
| Contrat MJ (appels d'outils valides ?) | Suite d'évaluation de prompts, lancée à la main | Oui |
| Bout en bout | CLI scriptée | Optionnel |

## Risques

| Risque | Parade |
|---|---|
| Petit modèle local : JSON invalide, règles inventées | JSON schema / grammaires, peu d'outils, boucle de correction, moteur source de vérité |
| Explosion du périmètre des règles | Tranche verticale (4 classes), système d'effets générique, contenu en données |
| Latence en inférence CPU | GPU recommandé, Ollama / LM Studio, streaming |
| Contexte trop court | État structuré plutôt qu'historique brut, résumés, récupération à la demande |
| Licence | Attribution CC-BY-4.0, pas de marque « D&D », aucun contenu hors SRD |

## Localisation (français / anglais) ✅

- [x] `Rpg.Localization` : `Language`, `LocalizedText` (JSON `{ "fr", "en" }`, les deux obligatoires), `LocalizedException`
- [x] Le moteur ne produit jamais de chaîne utilisateur dans une langue figée : noms, erreurs, avertissements, invites de choix et sources de modificateurs sont des `LocalizedText` ; la couche de présentation choisit la langue
- [x] Termes officiels de chaque SRD (`RulesText` : caractéristiques et abréviations, compétences, états, types de dégâts, tailles, propriétés et bottes d'arme) ; contenu JSON bilingue (objets, espèces, historiques, classes, dons, langues)
- [x] Unités de chaque SRD : pieds / livres / GP en anglais, mètres / kilos / po en français
- [x] CLI : `--lang fr|en` (ou `RPG_LANG`) ; saisie des termes dans l'une ou l'autre langue
- [x] Serveur : langue par `?lang=` ou `Accept-Language` ; Web : sélecteur FR/EN, envoi de `Accept-Language`
- Règle pour la suite : **tout nouveau texte visible (contenu, moteur, CLI, web, prompts du MJ) existe dans les deux langues**, avec la terminologie des deux PDF. Les prompts du MJ (phase 2) seront écrits dans la langue de la partie.

## Multi-systèmes ✅

- [x] Cœur générique (`src/`) séparé des systèmes de règles (`systems/<Nom>/`), vérifié par des tests d'architecture
- [x] `IRuleSystem` + `RuleSystemRegistry` (`Rpg.Core.Systems`), `ICliModule` (`Rpg.Cli.Abstractions`)
- [x] SRD 5.2.1 isolé dans `systems/Srd521/` : PDF, règles, contenu, terminologie, module CLI, tests
- [x] CLI : `rpg systems`, `--system <id>` (`RPG_SYSTEM`), sauvegardes par système (`<saves>/<id>/`) ; serveur : `GET /api/systems` ; web : attribution fournie par chaque système
- Règle pour la suite : toute nouvelle fonctionnalité générique (MJ, combat, écrans web…) définit son interface dans le cœur et l'implémente dans chaque système ; jamais de référence au SRD depuis `src/` hors applications. Guide : [RULE_SYSTEMS.md](RULE_SYSTEMS.md).
