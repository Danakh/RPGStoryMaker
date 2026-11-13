# Limitations du MJ (LLM) — ORACLE

Ce que les modèles font mal en tenant le rôle de MJ, observé en parties réelles (humaines ou `rpg play auto`). Le moteur arbitre ; quand un modèle se trompe, la parade est d'abord déterministe (champ de décision obligatoire, filet à un coup, consigne dans le rappel), jamais un calcul confié au modèle.

Sortie de la feuille de route le 2026-11-11 ([ROADMAP.md](ROADMAP.md) y renvoie). Quand un point est vérifié en partie réelle, le passer dans la section 3 avec la date et le modèle. Pour chiffrer un problème ou une correction : `rpg bench run all` puis `rpg bench compare` (rejets par filet, actions refusées, récompenses perdues, notes du juge, par modèle et par empreinte du prompt).

## Modèles observés

| Modèle | Fournisseur | Parties | Bilan |
|---|---|---|---|
| **Qwen3-14B** (local, LM Studio Vulkan) | `lmstudio` | Campagne `willow-vale-chronicles` en grande partie, parties automatiques du 2026-11-06 au 2026-11-09 | Suit le scénario de façon fragile ; la plupart des filets viennent de lui. 30 à 300 s par appel avec un prompt de 8 à 10 k jetons |
| **Claude Haiku** | `claude-code` | Campagne de bout en bout (sauf le siège final de `harvest-requiem`) | Bon suivi du scénario ; défauts de format ponctuels |
| Claude Sonnet / Opus, Anthropic (API), Codex, Ollama, OpenAI-compatible | — | Jamais en partie réelle | Voir section 4 |

« Non noté » = le modèle de la partie n'a pas été consigné (sans doute Qwen3-14B, la plupart des parties de ces jours-là).

## 1. Problèmes connus, non corrigés

### Suivi du scénario et narration

| Problème | Modèle | Piste |
|---|---|---|
| Reformule la question du joueur sans donner la réponse du PNJ | Qwen3-14B | Consigne « un PNJ interrogé répond » dans le rappel ; filet si la narration ne contient pas de réplique ? |
| Retient un indice que la scène dit « donné librement » | Qwen3-14B | Marquer les indices libres dans le contenu, les rappeler tant qu'ils ne sont pas donnés |
| Narration de départ qui décrit déjà le lieu suivant, autrement que ses notes | Qwen3-14B | Le rappel d'aventure dit déjà de s'arrêter au départ ; à renforcer si ça persiste |
| Issue prévue d'un test non respectée (raconte l'inverse du résultat ou du `PlannedOutcome`) | Qwen3-14B | Filet sur la narration qui suit un test prévu ? |
| Narration qui décide à la place du joueur | Qwen3-14B | — |
| Sorties événementielles (« Les premiers morts émergent… ») jamais déclenchées par le MJ | Non noté (scène `tocsin` de `harvest-requiem`) | Consigne générique sur les sorties déclenchées par un événement + indication dans la scène |
| Narrations de moments décisifs presque identiques dans un long combat | Non noté | Passer au MJ ses dernières narrations de moments décisifs, demander de varier |
| Genre du personnage inconnu du MJ (accords au hasard) | Tous | Donnée du personnage (pronoms) dans la fiche ; ce n'est pas une faute du modèle |

### Règles et actions

| Problème | Modèle | Piste |
|---|---|---|
| « Une heure à soigner ses blessures » sans repos court | Qwen3-14B | Le filet `AnnouncesRest` couvre l'entrée du joueur, pas une durée racontée par le MJ : étendre à la narration |
| Surprise accordée sans raison (`surprise` sur un combat improvisé) | Qwen3-14B | Refuser la surprise d'un combat improvisé sans test de Discrétion réussi dans la scène ? |
| `remaining` peu utilisé (intentions du joueur oubliées après un jet ou un combat) | Qwen3-14B | — |

### Contenu

| Problème | Modèle | Piste |
|---|---|---|
| Libellé d'un test prévu qui révèle un secret au joueur (le libellé est montré) | Tous (défaut du contenu) | Libellé joueur distinct, ou consigne d'écriture dans `AuthoringGuide` |

## 2. Corrigés, à vérifier en partie réelle

| Problème observé | Modèle | Correction | Date |
|---|---|---|---|
| Jetons chinois dans la narration | Qwen3-14B | Filet `foreignScript` (lettres d'une autre écriture que le latin, renvoyé une fois) | 2026-11-13 |
| Potion bue dans la réponse qui lance un combat, perdue avec les jets annulés | Non noté | Une action déclarée (`use_item`…) en attente est jouée tout de suite au lieu d'être annulée | 2026-11-13 |
| Réponse complète (JSON du format habituel) écrite dans le champ `narration` quand on ne demande qu'une narration (moments décisifs) | Claude Haiku | `GmResponse.TryParse` lit la réponse intérieure | 2026-11-09 |
| Recrée les PNJ de chaque scène avec `create_npc` | Qwen3-14B | `create_npc` sur un PNJ déjà rencontré = mise à jour, plus une erreur | 2026-11-09 |
| Relance à la main un combat prévu déjà livré dans la scène | Non noté | Filet `repeatedFight` (renvoyé une fois) | 2026-11-09 |
| Paie d'avance une récompense prévue (promesse payée dès qu'elle est faite, ou récompense de la scène en cours donnée hors du champ `rewards`) | Non noté (partie Thorin + Mira) | Filet `repeatedReward` (`UpcomingRewards`), signalé une fois | 2026-11-09 |
| « Je retourne vers Tobie » lu comme un départ de Tobie | — (filet trop large) | `ContinuityChecks.IsDestination` | 2026-11-09 |
| Grisk tué sans que sa mort soit enregistrée | — (contenu) | Grisk relié au combattant gobelin | 2026-11-09 |
| Filet des récompenses perdu quand un autre filet avait déjà renvoyé la réponse | Qwen3-14B | Rejoué sur la correction | 2026-11-09 |
| Filet de départ qui poussait à poser l'objet sur place | Qwen3-14B | Consigne corrigée | 2026-11-09 |
| Argent qui répète une récompense déjà donnée, objet unique redonné | Non noté | Filets `repeatedReward` et `continuity` (`ItemAlreadyHeld`), une fois | 2026-11-09 |
| Récompense redonnée avec un motif reformulé ou un autre montant | Non noté | `GameEngine.SameReason` : refusée | 2026-11-09 |
| Récompenses oubliées ou données trop tôt | Qwen3-14B | Récompenses prévues (`plannedRewards`, champ `rewards`, filet `missedRewards`, rappel « toutes données », PX libres interdits) | 2026-11-09 |
| Repos annoncé par le joueur sans le champ `rest` | Qwen3-14B | Filet `MissedIntent` (`AnnouncesRest`) | 2026-11-09 |
| PX des adversaires donnés après un combat perdu | Qwen3-14B | Refusés une fois (`FightLost`) | 2026-11-09 |
| Narration qui fait retrouver ici un objet laissé ailleurs | Qwen3-14B | Filet `ContinuityChecks.Missed` | 2026-11-09 |
| Narration de départ qui continue au-delà du départ | Qwen3-14B | Rappel d'aventure + `remaining` pour ce que le joueur laisse | 2026-11-09 |
| Scène qui tourne en rond (~25 entrées dans l'auberge autour d'une « silhouette » inventée, mêmes propositions en boucle) | Qwen3-14B | `StalledSceneNudge` (rappel après 8 entrées : ne plus rien inventer, proposer les sorties) | 2026-11-08 |
| Raconte l'issue avant les dés (texte diffusé puis effacé) | Tous | Narration retenue quand la réponse annonce un jet (`NarrationWithheld`) | 2026-11-08 |
| Corrections diverses de la passe complète du 2026-11-06 (aventure, PNJ, choix de niveau, sorts) | Qwen3-14B | Commit `17a23cc` | 2026-11-06 |
| Départ raconté sans changer de scène | Qwen3-14B | Filet `MissedSceneChange` | 2026-11-02 |
| Objets donnés ou retirés sans geste du joueur | Qwen3-14B | Consignes (ne donner ou retirer un objet que sur un geste du joueur) | 2026-11-02 |
| Saisies à plusieurs intentions dont une partie est ignorée | Qwen3-14B | Champ `intents` en premier | 2026-11-02 |
| Oublie les actions facultatives (scène, test, combat prévus) | Qwen3-14B | Champs de décision obligatoires `scene`, `check`, `fight` | 2026-11-01 |

### Ajouts du 2026-11-03 jamais éprouvés en partie réelle

- Schéma à 14 actions génériques sur Qwen3-14B : latence, confusions entre actions
- Mémoire des PNJ (`npc_told` / `npc_learns`) et notes montrées au joueur
- Condensations de la mémoire hiérarchique et souvenirs
- Faux positifs de la sélection du contexte par mention
- `travel`, `update_location`, `record_fact` + `about`
- PNJ adversaire qui se rend (Varek)
- Transitions entre les aventures de la campagne

## 3. Vérifiés

_(rien encore : y déplacer les lignes de la section 2 avec la date et le modèle de la partie qui les a confirmées)_

## 4. Fournisseurs jamais essayés en vrai

| Fournisseur | À vérifier |
|---|---|
| Anthropic (API Messages) | Schéma du MJ accepté par `output_config.format` ? Cache du préfixe ? Coût par tour |
| Codex (OpenAI) | Latence, schéma strict (`--output-schema`), limites d'usage |
| Claude Code | Outils MCP du monde (`rpg mcp world`) : le MJ s'en sert-il ? |
| Claude Sonnet / Opus | Partie complète pour comparer à Haiku |
