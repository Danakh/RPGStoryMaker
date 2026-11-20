# Limitations du MJ (LLM) — ORACLE

Ce que les modèles font mal en tenant le rôle de MJ, observé en parties réelles (humaines ou `rpg play auto`). Le moteur arbitre ; quand un modèle se trompe, la parade est d'abord déterministe (champ de décision obligatoire, filet à un coup, consigne dans le rappel), jamais un calcul confié au modèle.

Sortie de la feuille de route le 2026-11-11 ([ROADMAP.md](ROADMAP.md) y renvoie). Quand un point est vérifié en partie réelle, le passer dans la section 3 avec la date et le modèle. Pour chiffrer un problème ou une correction : `rpg bench run all` puis `rpg bench compare` (rejets par filet, actions refusées, récompenses perdues, notes du juge, par modèle et par empreinte du prompt).

## Modèles observés

| Modèle | Fournisseur | Parties | Bilan |
|---|---|---|---|
| **Qwen3-14B** (local, LM Studio Vulkan) | `lmstudio` | Campagne `willow-vale-chronicles` en grande partie, parties automatiques du 2026-11-06 au 2026-11-09, bancs du 2026-11-13 et du 2026-11-20 | Suit le scénario de façon fragile ; la plupart des filets viennent de lui. Exige un contexte de 24k (voir plus bas). Médiane de 13 s par entrée entièrement sur la carte graphique, 137 s à moitié en RAM. Juge : 2,43/5 |
| **Claude Haiku** | `claude-code` | Campagne de bout en bout (sauf le siège final de `harvest-requiem`), bancs du 2026-11-13 et du 2026-11-20 | Bon suivi du scénario ; défauts de format ponctuels ; continuité faible. Médiane 9 s. Juge : 3,47/5 |
| **Claude Sonnet** | `claude-code` | Banc du 2026-11-20 | Le meilleur sur le scénario, la continuité et les PNJ ; décide encore des gestes du personnage. Médiane 7 s. Juge : 3,6/5 (juge Sonnet aussi : il note ses propres parties) |
| Claude Opus, Anthropic (API), Codex, Ollama, OpenAI-compatible | — | Jamais en partie réelle | Voir section 4 |

« Non noté » = le modèle de la partie n'a pas été consigné (sans doute Qwen3-14B, la plupart des parties de ces jours-là).

### Banc du 2026-11-13 (empreinte `f3d148555fbb`, juge Claude Sonnet)

Qwen3-14B sur `shrine-en` et `shrine-inn-fr` (`shrine-party-fr` interrompu à 22 entrées sur 25 : mémoire de la machine), Haiku sur les trois cas.

| Modèle | Rejets / 10 entrées | Filets | Replis | Refusées | Récompenses perdues | Juge | Scénario | Règles | Continuité | PNJ | Liberté | Écriture |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Qwen3-14B | 4,6 | 9 | 1 | 1 | 1 | 2,25 | 2 | 2 | 1 | 2,5 | 3 | 3 |
| Claude Haiku | 3,9 | 19 | 0 | 0 | 0 | 3,44 | 3,3 | 4 | 2 | 4 | 3,3 | 4 |

Filets les plus fréquents : `missedSceneChange` et `missedRewards` (les deux modèles), `continuity` (Haiku : 7 dans `shrine-party-fr`). La continuité est le point faible commun.

Limite du banc corrigée le 2026-11-15 : le juge ne lisait que la transcription, sans l'heure du moteur, et a reproché à Haiku un « matin » conforme à l'horloge (c'est l'ouverture « Le soleil décline » qui était fausse) ; la transcription marque désormais l'heure du moteur à chaque changement (`[MOTEUR (heure)]`, `GameEvent.Time`). Les notes de ce banc ne sont donc pas comparables aux suivantes sur la continuité.

### Banc du 2026-11-15 au 2026-11-20 (empreinte `8beea2f49ac1`, juge Claude Sonnet)

Les 5 cas (`campaign-transition-en`, `harvest-siege-fr`, `shrine-en`, `shrine-inn-fr`, `shrine-party-fr`) avec chaque modèle, heure du moteur dans la transcription du juge.

| Modèle | Rejets / 10 entrées | Filets | Replis | Refusées | Récompenses perdues | Juge | Scénario | Règles | Continuité | PNJ | Liberté | Écriture |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Qwen3-14B | 3,3 | 25 | 0 | 0 | 1 | 2,43 | 2,2 | 2,2 | 1,6 | 2,8 | 3 | 2,8 |
| Claude Haiku | 2,45 | 26 | 0 | 0 | 1 | 3,47 | 3,4 | 3,2 | 2,8 | 3,8 | 3,6 | 4 |
| Claude Sonnet | 2,26 | 23 | 0 | 0 | 3 | 3,6 | 3,6 | 3,4 | 3,2 | 4,2 | 3,2 | 4 |

| Cas | Qwen3-14B | Haiku | Sonnet |
|---|---:|---:|---:|
| `campaign-transition-en` | 2,83 | 3,83 | 3,83 |
| `harvest-siege-fr` | 2,33 | 3,33 | 3,33 |
| `shrine-en` | 2,5 | 3,67 | 4 |
| `shrine-inn-fr` | 2,33 | 3,33 | 3,33 |
| `shrine-party-fr` | 2,17 | 3,17 | 3,5 |

Filets les plus fréquents : `continuity` (Haiku 18, Sonnet 12, dont 10 pour Haiku dans `campaign-transition-en`), puis `missedSceneChange` et `missedRewards`. Dans `harvest-siege-fr`, Haiku et Sonnet lancent les deux vagues prévues, Qwen3-14B ne quitte jamais la scène d'ouverture. Sonnet perd 3 récompenses prévues dans `campaign-transition-en`. Le premier passage de Haiku sur `campaign-transition-en` s'est arrêté sur `modelFailures` : Claude Code s'est mis à jour pendant le banc (`claude.exe` absent quelques secondes), cas relancé.

Reproches du juge communs aux trois modèles : tests prévus court-circuités, gestes et paroles du personnage décidés par le MJ, objets d'une scène jamais fouillés (clé d'argent et carte du squelette en manteau), heure du scénario contraire à celle du moteur (défaut du moteur, pas du MJ : corrigé, section 2).

**Taille du prompt.** Le moteur n'a pas de budget de taille du prompt. En 16k de contexte, `harvest-siege-fr` (niveau 5, un compagnon) dépassait dès la première requête (16 420 jetons) et `shrine-party-fr` en cours de partie. En 24k, les deux passent (plus gros prompt de Qwen3 : 71 785 caractères, environ 20k jetons), mais de peu : Haiku et Sonnet, qui avancent plus loin dans `harvest-siege-fr`, montent à 80 477 caractères (environ 23k jetons). Un modèle local MJ demande donc 24k de contexte. Sur la machine de test (Radeon RX 9060 XT, 16 Go de VRAM), Qwen3-14B Q4_K_M en 24k tient entièrement sur la carte (environ 12 Go) avec `lms load … --gpu max --parallel 1` et, dans la configuration du modèle de LM Studio, `llm.load.llama.keepModelInMemory` et `llm.load.llama.tryMmap` à `false` : moins de 2 Go de RAM. À moitié sur la carte (`--gpu 0.5`), le serveur montait à 17,5 Go de RAM en cours de partie.

## 1. Problèmes connus, non corrigés

### Suivi du scénario et narration

| Problème | Modèle | Piste |
|---|---|---|
| Reformule la question du joueur sans donner la réponse du PNJ | Qwen3-14B | Consigne « un PNJ interrogé répond » dans le rappel ; filet si la narration ne contient pas de réplique ? |
| Retient un indice que la scène dit « donné librement » | Qwen3-14B | Marquer les indices libres dans le contenu, les rappeler tant qu'ils ne sont pas donnés |
| Narration de départ qui décrit déjà le lieu suivant, autrement que ses notes | Qwen3-14B | Le rappel d'aventure dit déjà de s'arrêter au départ ; à renforcer si ça persiste |
| Issue prévue d'un test non respectée (raconte l'inverse du résultat ou du `PlannedOutcome`) | Qwen3-14B | Filet sur la narration qui suit un test prévu ? |
| Narration qui décide à la place du joueur (gestes, pensées, serment, « vous comprenez que… ») | Tous (banc du 2026-11-20 : liberté 3, 3,6 et 3,2 pour Qwen3-14B, Haiku et Sonnet) | — |
| Test prévu court-circuité : action de préparation, enquête ou examen résolu en narration, ou refusé, sans le jet que la scène prévoit | Claude Haiku, Claude Sonnet (banc, `harvest-siege-fr`, `shrine-inn-fr`, `shrine-party-fr`) | Rappeler les tests prévus de la scène pas encore faits, comme les récompenses ; filet si l'entrée correspond à un test prévu et que la réponse n'a pas de `check` ? |
| Revient dans une scène déjà jouée : adversaires morts revenus, calice de nouveau au cou de Grisk, loup tué qui resurgit | Qwen3-14B (banc, `shrine-inn-fr`) | Rappeler dans la scène en cours les adversaires morts et les objets déjà pris ; refuser un combat prévu d'une scène déjà quittée |
| Éléments prévus d'une scène sautés : la fronde de Tobie jamais trouvée, la piste de grains de blé, Wenna jamais interrogée, le squelette en manteau tué sans que sa clé d'argent et sa carte soient trouvées | Tous (banc) | Rappeler les objets et indices de la scène pas encore découverts, comme les récompenses |
| État d'un objet contradictoire (fronde rangée dans le sac, puis serrée par Tobie) | Claude Haiku (banc) | — |
| Détails inventés hors du contenu (Pendentif d'argent donné par le moteur, allumettes + briquet, torche dans une scène en ténèbres) | Qwen3-14B (banc, `shrine-en`) | Filet sur un objet de valeur créé dans un lieu « meublé » ? |
| Sorties événementielles (« Les premiers morts émergent… ») jamais déclenchées par le MJ | Non noté (scène `tocsin` de `harvest-requiem`), Qwen3-14B (banc du 2026-11-19, `harvest-siege-fr` : 20 entrées sans quitter la scène d'ouverture, aucun des deux combats prévus) | Consigne générique sur les sorties déclenchées par un événement + indication dans la scène |
| Passage à une scène qui se déroule plus tard (« le matin » après le siège de nuit) sans durée : l'horloge ne compte que l'heure par défaut et reste à 22 h | Claude Haiku (banc du 2026-11-20, `harvest-siege-fr`) | Même mécanisme que l'ouverture (`OpeningConditions`) au changement de scène : champ `start_time` quand la scène suivante dit son moment ? |
| Combat raconté sans le moteur : coups portés et morts abattus en narration, sans jet ni combat, créature inventée (« mort-livide ») | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration de coups portés quand le joueur attaque sans que la réponse lance un combat ? |
| Test annoncé dans la narration (« Un test de Sagesse (Perception) est nécessaire ») sans le champ `check` : rien n'est lancé, trois fois de suite | Qwen3-14B (banc, `shrine-party-fr`) | Filet : nom d'une compétence + « test » dans la narration sans `check` |
| Passage de narration répété mot pour mot d'un tour à l'autre | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration identique à la précédente ? |
| État d'un PNJ contradictoire (Tobie délié, puis « toujours ligoté » à l'auberge, puis délié ; « son père » pour Berthe ; Tobie qui a dix ou douze ans au lieu de quinze) | Qwen3-14B, Claude Haiku (banc, `shrine-party-fr`, `shrine-en`) | Rappeler l'état des PNJ du groupe ou de la scène (libéré, blessé…) |
| Fautes de français (« vous courrez », « Il faut que vous tiennent », « s'advance ») | Qwen3-14B (banc) | Limite du modèle |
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
| Heure du scénario contraire à celle du moteur : toute partie commençait à 8 h et l'aventure suivante un jour plus tard à la même heure, alors que `harvest-requiem` s'ouvre « à la tombée de la nuit » et `willowford-shrine` en fin d'après-midi ; le juge le reprochait au MJ | Tous (défaut du moteur, banc du 2026-11-20) | Conditions d'ouverture (`OpeningConditions`) : la réponse d'ouverture (nouvelle partie, aventure suivante d'une campagne) porte un champ `start_time` avant la narration, le moment que dit le texte d'ouverture ou « non précisé » ; le moteur règle l'horloge (même jour pour une nouvelle partie, sinon prochaine heure de ce moment). La météo y prendra place | 2026-11-20 |
| Repos court accordé avec un loup à 9 m | Qwen3-14B (banc) | Filet `peacefulNearFoe` (actions `Peaceful` : le repos du SRD) quand un PNJ hostile ayant une créature est là ou qu'un combat prévu de la scène n'a pas eu lieu ; renvoyé une fois (l'adversaire peut dormir ou ne pas être venu) | 2026-11-15 |
| Suggestions qui tournent en rond (« examiner la fronde », « examiner la fronde de Tobie », « tenter un test de Survie » ×2) | Qwen3-14B (banc, `shrine-party-fr`) | Suggestions précédentes rappelées au MJ (« propose des pistes nouvelles ») ; suggestions dont les mots sont inclus dans une autre écartées (`SameSuggestion`) | 2026-11-15 |
| Position d'un compagnon contradictoire (« Thorin toujours au moulin » puis à côté du personnage) | Claude Haiku (banc, `shrine-party-fr`) | Le rappel dit où sont les membres du groupe (« Avec le personnage, ici (lieu) : … ») | 2026-11-15 |
| « I set out » lu comme se séparer du « Gaming Set (Dice) » (filet `continuity` à chaque départ) | — (filet trop large) | Un mot de l'objet qui est lui-même un verbe de dépôt ne le nomme pas | 2026-11-15 |
| Heure du jour contredite (« le soleil décline » à 8 h dès l'ouverture, puis le moteur dit matin) | Claude Haiku, Qwen3-14B (banc) | L'heure du moteur répétée dans le rappel (`GmPrompts.TimeReminder` : le ciel, la lumière du jour et les gens suivent cette heure) | 2026-11-13 |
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
