# Feuille de route — JdR solo sur les règles SRD 5e

Jeu de rôle solo, jouable dans le navigateur et testable en ligne de commande. Un LLM tient le rôle de MJ ; un **moteur de règles déterministe** (SRD 5.2, CC-BY-4.0) arbitre tout le reste. Pas d'autres joueurs (ni humains ni IA) pour l'instant.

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

1. **SRD 5.2** (règles 2024, CC-BY-4.0). Attribution obligatoire ; ne pas utiliser la marque « D&D » dans le nom du produit ; aucun contenu hors SRD.
2. **Combat en zones** (mêlée / proche / loin) d'abord ; grille tactique éventuelle plus tard.
3. **Nouvelle solution** en remplacement du prototype RPGStoryMaker (toujours consultable dans l'historique git, commit `e2c6e66`).
4. **LLM local via une API compatible OpenAI** (Ollama, LM Studio, llama.cpp server) ; les services en ligne passent par la même abstraction `ILlmProvider`.

## Architecture

```
src/Rpg.Rules       Moteur de règles pur (aucune E/S, aucun LLM) — dés, tests, combat, sorts, effets
src/Rpg.Content     Données SRD en JSON + loaders + validation
src/Rpg.AI          ILlmProvider + providers + orchestration de l'agent MJ
src/Rpg.Game        Session : état du monde, journal d'événements, boucle de jeu (phase 2)
src/Rpg.Contracts   DTO partagés serveur / client web
src/Rpg.Server      ASP.NET Core : API REST (+ SignalR en phase 4), héberge Rpg.Web
src/Rpg.Web         Blazor WebAssembly
src/Rpg.Cli         Client console (rpg …)
tests/*             xUnit
```

Choix structurants :

- **Journal d'événements** (`DiceRolled`, `DamageDealt`, `ConditionApplied`…) : rejeu, annulation, débogage, tests golden (même seed + mêmes réponses LLM ⇒ même partie).
- **Hasard seedable et sérialisable** (`SeededRandomSource`, xoshiro256**) : l'état du générateur fait partie de la sauvegarde.
- **Système d'effets data-driven** (bonus, avantage, résistances, conditions) avec hooks C# pour les cas spéciaux.
- **SQLite** (EF Core) pour la persistance à partir de la phase 2.
- **Modèle par rôle** (MJ, résumeur, extracteur) configurable indépendamment.

## Phases

Chaque phase se termine par quelque chose de jouable ou testable en CLI.

### Phase 0 — Fondations ✅
- [x] Solution, `Directory.Build.props`, CI GitHub Actions
- [x] Dés : notation (`2d6+3`, `4d6kh3`, `2d20kl1`), avantage / désavantage, générateur seedable et sérialisable, détail lisible des jets
- [x] `ILlmProvider`, `OpenAiCompatibleProvider` (complétion, streaming SSE, JSON schema, liste des modèles), `ScriptedProvider`, presets
- [x] CLI : `rpg roll`, `rpg llm presets|ping|chat`
- [x] Serveur : API dés + configuration LLM persistée ; client web : lanceur de dés + page de configuration du modèle
- [x] Contenu SRD 5.2 → JSON (fait en phase 1, saisi à la main dans `Rpg.Content/Data`)

### Phase 1 — Noyau de règles hors combat ✅
- [x] Caractéristiques, modificateurs, bonus de maîtrise, compétences, sauvegardes, tests opposés, DD (`Rpg.Rules/Checks`)
- [x] Avantage / désavantage cumulés (s'annulent), échecs automatiques, relance des 1 (Chance halfeline)
- [x] Conditions et leurs effets sur les tests d20 du personnage, épuisement (−2 par niveau)
- [x] Système d'effets data-driven (`Grant` : maîtrises, choix, vision, résistances, avantage contre un état…)
- [x] Fiche persistée (`CharacterSheet`) + évaluation (`CharacterEvaluator` → `CharacterStats`, choix en attente, erreurs)
- [x] PV, CA calculée (armure, DEX plafonnée, bouclier, style Défense), armure non maîtrisée, FOR requise, charge
- [x] Création niveau 1 : 4 espèces (Humain, Nain, Elfe, Halfelin), 4 historiques (Acolyte, Criminel, Sage, Soldat), 4 classes (Guerrier, Roublard, Clerc, Magicien), dons d'origine et styles de combat, langues
- [x] Génération des caractéristiques : tableau standard, achat de points, 4d6kh3 ; augmentations d'historique +2/+1 ou +1/+1/+1
- [x] `Rpg.Content` : armes, armures, équipement, outils, sacs, langues en JSON embarqué, validé au chargement
- [x] CLI : `rpg content`, `rpg character create|list|show|delete|condition`, `rpg check`, `rpg save`

**Simplifications et dettes connues (phase 1)**
- Contenu saisi d'après le SRD 5.2 : **à vérifier contre le PDF officiel SRD 5.2.1** (valeurs et listes de compétences). Les noms français suivent l'usage courant, pas une traduction officielle vérifiée.
- Don Doué : compétences uniquement (pas d'outils) et non répétable.
- Sorts (Incantation, Initié à la magie, sorts mineurs de lignage, Thaumaturge) : texte seulement → phase 5.
- Munitions gérées par lots (« Flèches (20) ») ; décompte individuel en phase 3.
- Tests d'outils, Inspiration héroïque (Ingénieux), effets de taille : non gérés.
- Persistance des personnages en fichiers JSON (`saves/characters/`) dans le CLI → SQLite en phase 2.

### Phase 2 — Boucle MJ exploration / social (premier MVP jouable)
- Agent MJ à outils : `narrate`, `request_check`, `request_save`, `give_item`, `take_item`, `change_location`, `create_npc`, `update_quest`, `start_combat`, `award_xp`
- Validation par le moteur, boucle de correction (1–2 essais puis repli)
- État du monde structuré (lieux, PNJ et attitudes, quêtes, faits) injecté dans le prompt
- Chapitres / scènes avec résumés (repris du prototype) ; persistance SQLite
- **Livrable** : une partie complète en CLI avec de vrais jets ; `rpg play --llm mock --script scenario.yaml --seed 42`

### Phase 3 — Combat v1
- Initiative, économie d'action (action, action bonus, réaction, déplacement)
- Attaques, critiques, types de dégâts, résistances / vulnérabilités, mort et jets contre la mort
- Blocs de stats SRD, tactique des monstres **heuristique** (déterministe) ; le LLM raconte
- Zones, attaques d'opportunité ; équilibrage des rencontres adapté au solo
- **Livrable** : `rpg combat --pc x --monsters goblin,goblin --seed 1` (auto ou joué) + tests de scénarios

### Phase 4 — Interface web v1
- Narration en streaming (SignalR), journal de dés détaillé, fiche de personnage, suivi de combat
- Actions de combat en boutons + texte libre ; assistant de création de personnage
- Configuration des modèles par rôle

### Phase 5 — Magie et capacités de classe
- Emplacements, préparation, concentration, rituels, sorts à sauvegarde / attaque, zones d'effet
- Sorts des 4 classes de départ puis tout le SRD ; capacités de classe niveaux 1–5

### Phase 6 — Progression complète
- Niveaux 1–20, toutes les classes et sous-classes SRD, dons, repos, objets magiques, harmonisation

### Phase 7 — Monde et mémoire long terme
- Mémoire hiérarchique (faits, résumés, recherche sur PNJ / lieux passés)
- Outils de requête pour le MJ (`query_npc`, `query_location`)
- Génération de contenu (donjons, tables aléatoires SRD)

### Phase 8 — Modèles en ligne et finition
- Providers natifs Anthropic / OpenAI (tool calling natif, prompt caching), gestion sécurisée des clés, suivi du coût
- Grille tactique optionnelle, cartes, export de partie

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
