# Limitations du MJ (LLM) — ORACLE

Ce que les modèles font mal en tenant le rôle de MJ, observé en parties réelles (humaines ou `rpg play auto`). Le moteur arbitre ; quand un modèle se trompe, la parade est d'abord déterministe (champ de décision obligatoire, filet à un coup, consigne dans le rappel), jamais un calcul confié au modèle.

Sortie de la feuille de route le 2026-11-11 ([ROADMAP.md](ROADMAP.md) y renvoie). Depuis le 2026-11-20, ce que le moteur demande au MJ dépend de la qualité (`GmQuality`, `--quality low|medium`) : `low` (défaut avec LM Studio et les serveurs compatibles OpenAI) pour Qwen3-14B en 24k de contexte, `medium` (défaut avec Claude Code, l'API Anthropic et Codex) pour Haiku et au-delà ; une correction qui alourdit le prompt ou renvoie plus de réponses va dans `medium`. Quand un point est vérifié en partie réelle, le passer dans la section 3 avec la date et le modèle. Pour chiffrer un problème ou une correction : `rpg bench run all` puis `rpg bench compare` (rejets par filet, actions refusées, récompenses perdues, notes du juge, par modèle et par empreinte du prompt).

## Modèles observés

| Modèle | Fournisseur | Parties | Bilan |
|---|---|---|---|
| **Qwen3-14B** (local, LM Studio Vulkan) | `lmstudio` | Campagne `willow-vale-chronicles` en grande partie, parties automatiques du 2026-11-06 au 2026-11-09, bancs du 2026-11-13, du 2026-11-20 et du 2026-11-21 (qualité low), passe du joueur automatique des 12 classes (2026-11-21 au 2026-11-24 : 2 campagnes terminées, 5 morts, 5 parties arrêtées à 800 entrées) | Suit le scénario de façon fragile, s'enlise dans une scène ; la plupart des filets viennent de lui. Exige un contexte de 24k (voir plus bas). Médiane de 13 s par entrée entièrement sur la carte graphique, 137 s à moitié en RAM. Juge : 2,43/5, 2,4/5 en qualité low |
| **Claude Haiku** | `claude-code` | Campagne de bout en bout (sauf le siège final de `harvest-requiem`), bancs du 2026-11-13 et du 2026-11-20 (qualité low, puis medium), passe du joueur automatique des 12 classes (2026-11-21 : 10 campagnes terminées, paladin et roublard morts au combat) | Bon suivi du scénario ; défauts de format ponctuels ; continuité faible ; laisse partir le joueur sans résoudre la scène. Médiane 9 s. Juge : 3,47/5 (low), 3,43/5 (medium) |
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

### Banc du 2026-11-20 soir, qualité medium (empreinte `a502c9cfc477`, juge Claude Sonnet)

Haiku seul, en qualité medium (`GmQuality`, défaut avec Claude Code) et avec les faux positifs des filets corrigés (section 3). Le banc de Qwen3-14B en qualité low n'a pas pu tourner : le pilote AMD était en cours d'installation, LM Studio ne trouvait plus de carte graphique (« no usable GPU found ») et un appel prenait plus de 10 minutes sur le processeur. À relancer.

| Modèle | Rejets / 10 entrées | Filets | Récompenses perdues | Juge | Scénario | Règles | Continuité | PNJ | Liberté | Écriture |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Claude Haiku (medium) | 0,66 | 7 | 5 | 3,43 | 3,4 | 3,4 | 2,8 | 3,8 | 3,4 | 3,8 |

| Cas | Haiku low (`8beea2f49ac1`) | Haiku medium (`a502c9cfc477`) |
|---|---:|---:|
| `campaign-transition-en` | 3,83 | 3,33 |
| `harvest-siege-fr` | 3,33 | 2,83 |
| `shrine-en` | 3,67 | 4 |
| `shrine-inn-fr` | 3,33 | 3,5 |
| `shrine-party-fr` | 3,17 | 3,5 |

Note du juge inchangée à la marge d'un seul passage près ; quatre fois moins de réponses renvoyées (26 filets → 7 : plus aucun `continuity` ; restent un faux positif de `skippedCheck` et un de `missedSceneChange`, corrigés depuis). Les 5 récompenses perdues sont des objectifs jamais atteints (calice d'Osric jamais obtenu, camp de Varek pas réglé, Tobie pas libéré avant la descente dans la crypte) : nouveau défaut en section 1. Dans `harvest-siege-fr`, la clé d'argent et la carte du squelette sont cette fois trouvées (rappel « encore à découvrir »).

Deux passages de plus le même soir, en ajoutant à la qualité medium les objectifs encore ouverts (`7d4cda154819`), puis les combats prévus que les adversaires déclenchent eux-mêmes et des faux positifs corrigés (`1ee57ed64014`) :

| Empreinte | Rejets / 10 entrées | Filets | Récompenses perdues | Juge | Scénario | Règles | Continuité | PNJ | Liberté | Écriture |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `7d4cda154819` | 1,32 | 12 | 2 | 3,27 | 3,4 | 3,2 | 2,4 | 4 | 3 | 3,6 |
| `1ee57ed64014` | 1,23 | 12 | 3 | 3,4 | 3 | 3,6 | 2,6 | 3,8 | 3,6 | 3,8 |
| `1ee57ed64014` (2e passage : pronoms, faux positifs corrigés) | 0,66 | 5 | 1 | 3,5 | 3,4 | 3,6 | 2,6 | 4 | 3,6 | 3,8 |

**Variance du juge** : les 5 parties de `a502c9cfc477` notées de nouveau deux fois par le même juge donnent 3,43, 3,57 et 3,50 de moyenne (jusqu'à 0,33 d'écart sur un cas). Avec la variance des parties elles-mêmes, un écart de moyenne de moins de 0,2 entre deux passages d'un seul banc ne dit rien : les bancs medium de Haiku (3,27 à 3,5) sont au niveau du banc low (3,47). Ce qui se mesure en revanche : les filets (26 → 7 à 12, presque tous justifiés) et les faits de la partie — avec `1ee57ed64014`, les deux vagues du siège sont livrées par le moteur (2 combats, contre 0 ou 1 avant).

### Banc du 2026-11-21, Qwen3-14B en qualité low (empreinte `c502d803194b`, juge Claude Sonnet)

Qwen3-14B Q4_K_M en 24k, entièrement sur la carte graphique, qualité low (défaut avec LM Studio), avec l'heure d'ouverture corrigée et les faux positifs des filets corrigés depuis le banc du 2026-11-20.

| Modèle | Rejets / 10 entrées | Filets | Replis | Récompenses perdues | Échecs du modèle | Médiane (s) | Juge | Scénario | Règles | Continuité | PNJ | Liberté | Écriture |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Qwen3-14B (low) | 2,55 | 18 | 0 | 2 | 0 | 13,55 | 2,4 | 2,2 | 2,4 | 1,8 | 2,8 | 2,6 | 2,6 |

| Cas | Qwen3-14B (`8beea2f49ac1`) | Qwen3-14B low (`c502d803194b`) | Combats du moteur | Filets |
|---|---:|---:|---:|---|
| `campaign-transition-en` | 2,83 | 2 | 0 | continuity 2, missedRewards 2 |
| `harvest-siege-fr` | 2,33 | 2,5 | 1 | missedSceneChange 1, foreignScript 1 |
| `shrine-en` | 2,5 | 2,33 | 2 | missedSceneChange 2 |
| `shrine-inn-fr` | 2,33 | 2,67 | 2 | missedSceneChange 1, repeatedReward 1, missedRewards 1, peacefulNearFoe 1 |
| `shrine-party-fr` | 2,17 | 2,5 | 0 | missedSceneChange 1, missedRewards 2, foreignScript 3 |

Note du juge inchangée (2,4 contre 2,43, dans le bruit du juge), un peu moins de réponses renvoyées (3,3 → 2,55 pour 10 entrées), aucun échec du modèle ni dépassement de contexte (prompt maximal 74 177 caractères, dans `shrine-party-fr`). L'écart avec Claude reste d'un point. Dans `harvest-siege-fr`, une vague du siège est livrée par le moteur (aucune au banc précédent). Reproches du juge : indices et objets inventés (un calice dans les ronces, des parchemins), scènes répétées mot pour mot, téléportations entre lieux, gestes et paroles du personnage décidés par le MJ, fautes de français (« un grand cloche », « Vous tends »). `foreignScript` revient 4 fois : les jetons chinois de Qwen3 persistent.

### Passe du joueur automatique, 12 classes, du 2026-11-20 au 2026-11-21 (Claude Haiku, qualité medium)

`rpg play auto … --campaign willow-vale-chronicles --companions auto --preset claude-code --model haiku`, un compagnon prétiré (Mira ou Thorin), la moitié des parties en anglais. Les corrections de ces jours-là ont été faites au fil de la passe (les premières parties ont tourné en partie sans elles).

| Personnage (classe) | Partie | Langue | Fin | Entrées | Aventures | Combats | Niveau | Corrections / 10 entrées | Replis | Médiane (s) |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Korga (barbare) | `korgaauto` | fr | terminée | 373 | 5 | 8 | 5 | 0,83 | 1 | 14 |
| Lirien (barde) | `lirienauto` | en | terminée | 314 | 5 | 8 | 5 | 0,76 | 0 | 13 |
| Mira (clerc) | `miraauto-7` | en | terminée | 269 | 5 | 10 | 5 | 1,12 | 0 | 13,3 |
| Brin (druide) | `brinauto` | fr | terminée | 316 | 5 | 7 | 5 | 1,11 | 0 | 14,3 |
| Elora (magicienne) | `eloraauto-2` | en | terminée | 232 | 5 | 10 | 5 | 1,12 | 0 | 14,1 |
| Thorin (guerrier) | `thorinauto-4` | fr | terminée | 265 | 5 | 7 | 5 | 0,79 | 0 | 14,9 |
| Shen (moine) | `shenauto` | en | terminée | 263 | 5 | 8 | 5 | 0,84 | 0 | 12,5 |
| Morwen (occultiste) | `morwenauto` | fr | terminée | 249 | 5 | 6 | 5 | 1 | 0 | 14,4 |
| Lyra (rôdeuse) | `lyraauto` | fr | terminée | 330 | 5 | 9 | 5 | 1,3 | 0 | 15 |
| Vesper (ensorceleur) | `vesperauto` | en | terminée | 239 | 5 | 4 | 5 | 0,71 | 0 | 13,3 |
| Sigrun (paladine) | `sigrunauto` | en | morte (aventure 2) | 58 | 1 | 1 | 2 | 1,03 | 0 | 13,2 |
| Sigrun (paladine) | `sigrunauto-2` | fr | morte (combat final) | 300 | 4 | 7 | 5 | 0,73 | 0 | 14,6 |
| Pip (roublard) | `pipauto` | fr | mort (aventure 5) | 255 | 4 | 7 | 4 | 1,14 | 0 | 14,7 |
| Pip (roublard) | `pipauto-2` | en | mort (aventure 2) | 66 | 1 | 3 | 2 | 0,91 | 0 | 13 |

10 classes sur 12 jouent la campagne jusqu'au bout. Le paladin et le roublard meurent deux fois chacun, toujours dans un combat prévu (les pilleurs de Varek au niveau 2 après une Discrétion ratée, la momie de la galerie, le combat final contre Orlen) : `rpg simulate mistmere-relics --companions auto` donne au roublard 72 % de victoires contre Varek et ses hommes (7 % de morts) à ressources pleines, c'est la question d'équilibre de la feuille de route, pas un défaut du MJ. En tout 3 529 entrées, 5 781 appels, 337 réponses renvoyées (≈ 1 pour 10 entrées), 1 repli, 31 échecs d'appel (presque tous la limite d'usage de Claude Code, qui a coupé la passe trois fois). Prompt maximal en fin de campagne : environ 116 000 caractères (bien au-delà des 24k de contexte de Qwen3-14B).

Défauts trouvés et corrigés pendant la passe : la scène finale qui ne se conclut jamais, le point culminant sauté par une suggestion de départ, `error_max_structured_output_retries` de Claude Code, l'arrêt sur la limite d'usage, plusieurs faux positifs des filets (section 2 et 3).

**Taille du prompt.** Le moteur n'a pas de budget de taille du prompt. En 16k de contexte, `harvest-siege-fr` (niveau 5, un compagnon) dépassait dès la première requête (16 420 jetons) et `shrine-party-fr` en cours de partie. En 24k, les deux passent (plus gros prompt de Qwen3 : 71 785 caractères, environ 20k jetons), mais de peu : Haiku et Sonnet, qui avancent plus loin dans `harvest-siege-fr`, montent à 80 477 caractères (environ 23k jetons). Un modèle local MJ demande donc 24k de contexte. Sur la machine de test (Radeon RX 9060 XT, 16 Go de VRAM), Qwen3-14B Q4_K_M en 24k tient entièrement sur la carte (environ 12 Go) avec `lms load … --gpu max --parallel 1` et, dans la configuration du modèle de LM Studio, `llm.load.llama.keepModelInMemory` et `llm.load.llama.tryMmap` à `false` : moins de 2 Go de RAM. À moitié sur la carte (`--gpu 0.5`), le serveur montait à 17,5 Go de RAM en cours de partie.

### Passe du joueur automatique, 12 classes, du 2026-11-21 au 2026-11-24 (Qwen3-14B, qualité low)

Même commande avec `--preset lmstudio --model qwen3-14b --timeout 900` (24k de contexte, entièrement sur la carte graphique), empreinte `c502d803194b` (aucune correction du moteur pendant la passe). Une partie qui atteint 400 entrées est reprise une fois (`play auto continue`) : 800 entrées au plus.

| Personnage (classe) | Partie | Langue | Fin | Entrées | Aventures | Combats | Niveau | Corrections / 10 entrées | Replis | Médiane (s) |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Korga (barbare) | `korgaauto-2` | fr | 800 entrées (aventure 4, ~600 entrées dans « La mule sans maître ») | 978 | 3 | 14 | 4 | 1,38 | 0 | 13,6 |
| Lirien (barde) | `lirienauto-2` | en | 800 entrées (aventure 5, 532 entrées « au pied de la tour ») | 803 | 4 | 11 | 5 | 0,88 | 0 | 12,1 |
| Mira (clerc) | `miraauto-8` | en | morte (aventure 2, Varek) | 48 | 1 | 4 | 2 | 2,08 | 0 | 15,3 |
| Brin (druide) | `brinauto-2` | fr | mort (aventure 2, Varek) | 104 | 1 | 3 | 2 | 1,83 | 0 | 14,5 |
| Elora (magicienne) | `eloraauto-3` | en | terminée | 574 | 5 | 12 | 5 | 1,15 | 1 | 13,1 |
| Thorin (guerrier) | `thorinauto-5` | fr | mort (aventure 5, combat improvisé) | 551 | 4 | 16 | 5 | 2 | 3 | 16,8 |
| Shen (moine) | `shenauto-2` | en | 800 entrées (scène finale, 457 entrées) | 800 | 4 | 11 | 5 | 0,84 | 0 | 13,7 |
| Morwen (occultiste) | `morwenauto-2` | fr | 800 entrées (aventure 4) | 800 | 3 | 8 | 4 | 1,21 | 4 | 13,9 |
| Lyra (rôdeuse) | `lyraauto-2` | fr | morte (aventure 2, ossuaire) | 78 | 1 | 4 | 2 | 2,44 | 0 | 16,1 |
| Vesper (ensorceleur) | `vesperauto-2` | en | terminée | 452 | 5 | 19 | 5 | 1,33 | 1 | 13,6 |
| Sigrun (paladine) | `sigrunauto-3` | en | morte (aventure 3, Hugo) | 111 | 2 | 7 | 3 | 2,07 | 0 | 13,1 |
| Pip (roublard) | `pipauto-3` | fr | mort (aventure 4, porte de la tour) | 740 | 3 | 6 | 4 | 1,19 | 1 | 13,9 |

2 campagnes terminées sur 12 (Haiku : 10). En tout 6 039 entrées, 8 692 appels, 765 réponses renvoyées (1,27 pour 10 entrées), 10 replis, 18 échecs d'appel, aucun arrêt sur échecs du modèle. 36 aventures terminées : environ 170 entrées par aventure, contre 60 avec Haiku. `foreignScript` : 138 renvois, tous dans les parties en français (aucun en anglais).

- **Scènes qui ne finissent pas** : le MJ propose sans fin de petites actions (examiner, interroger, suivre une trace) et invente des indices et des objets (un gobelin inconscient, un parchemin, un disque en argent), sans jamais proposer la sortie de la scène ni livrer le combat prévu. Le rappel des sorties après 8 entrées (`StalledSceneNudge`) n'y change rien. Dans la scène finale de Shen, le dialogue avec Orlen Vasque tourne sans que le combat final soit lancé (58 replis « I keep moving toward my goal »).
- **Morts** : 5 personnages, 4 dans un combat prévu. Ce n'est pas l'équilibre : `rpg simulate mistmere-relics --companions auto` donne 98 % de victoires au clerc et 97 % au druide contre Varek, 99 % à la rôdeuse à l'ossuaire. Le groupe entre parfois blessé (Thorin, compagnon de Mira, à 14/22 PV contre Varek) ou au contact au lieu de « proche ». La cinquième mort vient d'un combat improvisé : dans « Le tocsin dans la brume », le MJ lance 10 méphites vaporeux à la place de la vague prévue (un ogre zombi, un zombi, un squelette), et Thorin (niveau 5) et Mira (niveau 4) en meurent. Le combat reste dans le budget du SRD (500 PX), qui ne compte pas le nombre d'adversaires.
- **Prompt tronqué par LM Studio** : le plus gros prompt atteint 100 173 caractères (Vesper), au-delà des 24 576 jetons. llama.cpp refuse la requête (« exceeds the available context size »), puis LM Studio la renvoie aussitôt raccourcie, sans erreur côté moteur. C'est arrivé 449 fois pendant la passe (journaux `~/.lmstudio/server-logs`, du 2026-11-22 au 2026-11-24), sans aucune trace dans les rapports : on ne sait pas ce que le MJ n'a pas lu. Voir le tableau de la section 1.
- **Troncatures et scènes qui ne finissent pas : sans lien.** Chaque troncature rattachée à l'appel du MJ en cours à son heure, donc à son entrée et à sa scène. Les scènes bloquées en anglais n'en ont aucune (Lirien : 532 entrées « au pied de la tour », Shen : 458 dans la scène finale, Elora : 291) ; dans celles en français, moins d'une entrée sur dix est tronquée (Korga : 56 sur 692 dans « La mule sans maître », Pip : 21 sur 390). Les scènes sans fin viennent du modèle, pas du prompt coupé. La troncature suit la langue : 445 des 449 dans les quatre longues parties en français (Thorin 152, Morwen 129, Korga 109, Pip 55), 4 seulement en anglais à longueur de prompt égale (jusqu'à 100 173 caractères chez Vesper sans troncature). Le français coûte probablement plus de jetons par caractère (pas mesuré). Elle commence dès l'aventure 2 ou 3 (vers l'entrée 110 à 200) et ne s'arrête plus ; Thorin en a 58 dans l'ouverture du Requiem, avant sa mort contre les méphites.
- **LM Studio qui recharge le modèle tout seul** : si le modèle est déchargé en cours de partie, la requête suivante le recharge avec la configuration par défaut (16k de contexte, à côté de l'instance en 24k) : il faut tout décharger (`lms unload --all`) et recharger en 24k.

## 1. Problèmes connus, non corrigés

### Suivi du scénario et narration

| Problème | Modèle | Piste |
|---|---|---|
| Reformule la question du joueur sans donner la réponse du PNJ | Qwen3-14B | Consigne « un PNJ interrogé répond » dans le rappel ; filet si la narration ne contient pas de réplique ? |
| Retient un indice que la scène dit « donné librement » | Qwen3-14B | Marquer les indices libres dans le contenu, les rappeler tant qu'ils ne sont pas donnés |
| Narration de départ qui décrit déjà le lieu suivant, autrement que ses notes | Qwen3-14B | Le rappel d'aventure dit déjà de s'arrêter au départ ; à renforcer si ça persiste |
| Issue prévue d'un test non respectée (raconte l'inverse du résultat ou du `PlannedOutcome`) | Qwen3-14B | Filet sur la narration qui suit un test prévu ? |
| Prompt au-delà du contexte, renvoyé tronqué par LM Studio sans erreur (449 fois pendant la passe, dont 445 dans les parties en français ; sans lien avec les scènes qui ne finissent pas) | Qwen3-14B en 24k (LM Studio) | Un budget de taille du prompt dans le moteur (contexte du modèle connu ou réglé, sections les moins utiles coupées en premier) ; à défaut, lire `usage.prompt_tokens` pour repérer une troncature |
| Combat improvisé à la place du combat prévu de la scène (10 méphites vaporeux au lieu de la vague du tocsin : Thorin et Mira tués) | Qwen3-14B (qualité low) | Dans une scène dont un combat prévu n'est pas encore livré, renvoyer un `start_combat` improvisé vers le combat prévu ; compter le nombre d'adversaires dans le budget |
| Narration qui décide à la place du joueur (gestes, pensées, serment, « vous comprenez que… », déplacements) | Tous (banc du 2026-11-20 : liberté 3, 3,6 et 3,2 pour Qwen3-14B, Haiku et Sonnet) | Consigne de la qualité medium (`GmPrompts.Freedom`, 2026-11-20) : sans effet mesurable au banc (Haiku 3,6 → 3,4) ; filet sur les déplacements du personnage non annoncés ? |
| Laisse partir le joueur d'une scène sans en résoudre l'objectif (descend dans la crypte sans libérer Tobie, quitte le marché sans le calice) : les récompenses prévues sont perdues | Claude Haiku (banc medium du 2026-11-20 : 5 récompenses perdues) | Les départs viennent souvent d'une suggestion du MJ menant vers la sortie : qualité medium, rappel des objectifs encore ouverts (`AdventureActions.OpenGoals` : la première suggestion mène vers l'un d'eux) ; ensuite 2 et 3 récompenses perdues, dont des objectifs ratés honnêtement (Persuasion et Intimidation d'Osric échouées) |
| Revient dans une scène déjà jouée : adversaires morts revenus, calice de nouveau au cou de Grisk, loup tué qui resurgit | Qwen3-14B (banc, `shrine-inn-fr`) | Rappeler dans la scène en cours les adversaires morts et les objets déjà pris ; refuser un combat prévu d'une scène déjà quittée |
| Éléments prévus d'une scène sautés : la fronde de Tobie jamais trouvée, la piste de grains de blé, Wenna jamais interrogée, le squelette en manteau tué sans que sa clé d'argent et sa carte soient trouvées | Qwen3-14B (qualité low) ; Claude Haiku et Sonnet : voir section 2 | Indices (`clues`) : impossible de savoir lesquels sont découverts, faute de lien avec `record_fact` |
| État d'un objet contradictoire (fronde rangée dans le sac, puis serrée par Tobie) | Claude Haiku (banc) | — |
| Détails inventés hors du contenu (Pendentif d'argent donné par le moteur, allumettes + briquet, torche dans une scène en ténèbres) | Qwen3-14B (banc, `shrine-en`) | Filet sur un objet de valeur créé dans un lieu « meublé » ? |
| Sorties événementielles (« Les premiers morts émergent… ») jamais déclenchées par le MJ | Non noté (scène `tocsin` de `harvest-requiem`), Qwen3-14B (banc du 2026-11-19, `harvest-siege-fr` : 20 entrées sans quitter la scène d'ouverture, aucun des deux combats prévus) ; Claude Haiku : voir section 2 | Consigne générique sur les sorties déclenchées par un événement + indication dans la scène ; la consigne medium des combats prévus (section 2) est à essayer en low sur Qwen3-14B |
| Combat raconté sans le moteur : coups portés et morts abattus en narration, sans jet ni combat, créature inventée (« mort-livide ») | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration de coups portés quand le joueur attaque sans que la réponse lance un combat ? |
| Test annoncé dans la narration (« Un test de Sagesse (Perception) est nécessaire ») sans le champ `check` : rien n'est lancé, trois fois de suite | Qwen3-14B (banc, `shrine-party-fr`) | Filet : nom d'une compétence + « test » dans la narration sans `check` |
| Passage de narration répété mot pour mot d'un tour à l'autre | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration identique à la précédente ? |
| État d'un PNJ contradictoire (Tobie délié, puis « toujours ligoté » à l'auberge, puis délié ; « son père » pour Berthe ; Tobie qui a dix ou douze ans au lieu de quinze) | Qwen3-14B (qualité low) ; Claude Haiku : voir section 2 | La description du contenu reste figée (« ligoté et affamé ») : un état initial distinct de la description ? |
| Détour hors de l'aventure raconté dans la scène en cours (la cabane du passeur au sud du hameau, avec `--generate-scenes`) : « hors du cadre » jamais choisi, aucun `change_location`, et le personnage est de nouveau à l'auberge à l'entrée suivante | Claude Haiku (essai du 2026-11-21) | Proposer « hors du cadre » dans le rappel quand l'entrée nomme un lieu inconnu de l'aventure et du monde ? |
| Fautes de français (« vous courrez », « Il faut que vous tiennent », « s'advance ») | Qwen3-14B (banc) | Limite du modèle |
| Narrations de moments décisifs presque identiques dans un long combat | Non noté | Passer au MJ ses dernières narrations de moments décisifs, demander de varier |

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
| Scène qui ne finit pas : petites actions et indices inventés sans fin, sorties jamais proposées (jusqu'à ~600 entrées dans une scène ; 2 campagnes terminées sur 12) | Qwen3-14B (qualité low, passe du 2026-11-21 au 2026-11-24) | Le moteur propose de faire avancer l'histoire passé `AdventureActions.ForcedProgressAfter` entrées (12, 10 en scène finale) : combats prévus pas encore livrés, sorties, conclusion, à part des idées du MJ (web : cadre « Moteur » ; CLI : `/avancer <n>`) ; le joueur automatique s'en sert passé 30 entrées (`--force-progress`) | 2026-11-24 |
| Test prévu court-circuité : préparation du siège, enquête au moulin, face-à-face avec le loup résolus en narration sans le jet prévu | Claude Haiku, Claude Sonnet (banc, `harvest-siege-fr`, `shrine-inn-fr`, `shrine-party-fr`) | Qualité medium : filet `skippedCheck` (`AdventureActions.SkippedCheck` : l'entrée partage deux mots significatifs avec un test prévu pas encore lancé, la réponse ne demande aucun jet) ; le rappel ne liste plus que les tests encore à lancer (toutes qualités). Au banc medium : 3 renvois, dont un faux positif (une question à Aldric sur le portail prise pour la barricade, et Haiku a lancé le jet) : consigne corrigée (« s'il la tente vraiment maintenant… une question posée à son sujet n'est pas cette action ») | 2026-11-20 |
| Éléments prévus d'une scène sautés (Wenna jamais interrogée, Hedda jamais rencontrée, clé d'argent et carte du squelette jamais trouvées) | Claude Haiku, Claude Sonnet (banc) | Qualité medium : rappel « encore à découvrir » (`AdventureActions.ToDiscover` : PNJ de la scène pas encore rencontrés, choses cachées du lieu), sans les révéler ; au banc medium, clé et carte trouvées dans `harvest-siege-fr`, Hedda toujours absente | 2026-11-20 |
| État d'un PNJ du groupe contradictoire (âge de Tobie, « toujours ligoté » une fois délié) | Claude Haiku (banc) | Qualité medium : le rappel décrit les PNJ qui suivent le personnage avec leurs deux dernières notes, et demande de noter un changement d'état avec `update_npc` (`GmPrompts.PartyStates`) | 2026-11-20 |
| Passage à une scène qui se déroule plus tard (« le matin » après le siège de nuit) : l'horloge restait à 22 h | Claude Haiku (banc, `harvest-siege-fr`) | Qualité medium : la réponse qui présente une nouvelle scène porte le champ `start_time` comme une ouverture (`OpeningConditions.SceneInstruction`) ; l'horloge avance jusqu'à ce moment, sauf s'il est à plus de 18 h (`MaxSceneWait` : « tombée de la nuit » à 21 h reste ce soir) | 2026-11-20 |
| Scène finale qui ne se conclut jamais : 70 à 85 entrées dans « Le retour au Gué-aux-Saules » (questions à tous les PNJ, nouveau loup inventé autour du moulin, recherche de Tobie recommencée), malgré le rappel au bout de 5 entrées | Claude Haiku (parties automatiques du 2026-11-21, Korga et Lirien) | Le moteur conclut lui-même l'aventure après `GameEngine.FinalSceneLimit` (15) entrées dans la scène finale : récompenses prévues restantes et épilogue demandés au MJ, puis la campagne continue (toutes qualités) | 2026-11-21 |
| Point culminant d'une aventure jamais joué : le personnage quitte la crypte sans replacer le calice, remonte de l'ossuaire le calice en main, laisse le camp de Varek ; le MJ propose le départ en première suggestion et le joueur automatique prend la première (1 combat en deux aventures pour Brin et Korga) | Claude Haiku (parties automatiques du 2026-11-21) | Le moteur range en dernier les suggestions qui mènent hors de la scène (`AdventureActions.LeadsAway` : un mot de départ ou une sortie nommée) tant que des récompenses prévues de la scène restent à gagner et avant `StalledSceneNudge` (toutes qualités ; l'état du jeu ne change pas, le joueur reste libre de partir) | 2026-11-21 |
| Genre du personnage inconnu du MJ (accords au hasard ; Mira tantôt « il », tantôt « elle » dans `harvest-siege-fr`) | Tous (Claude Haiku au banc medium du 2026-11-20) | Pronoms sur la fiche du SRD (`CharacterSheet.Pronouns` : elle, il, iel), dernière question de la création (CLI et web), dans la fiche et la ligne de compagnon données au MJ ; prétirés : Thorin et Pip « il », Elora et Mira « elle » ; anciennes fiches et recrues : non précisé | 2026-11-20 |
| Combat prévu que les adversaires déclenchent eux-mêmes (la vague qui force le portail) retardé tant que le joueur attend : la première vague « avance toujours » pendant 8 entrées, aucun combat | Claude Haiku (banc medium du 2026-11-20, `harvest-siege-fr`) | Qualité medium : rappel des combats prévus pas encore livrés (`AdventureActions.FoesComing`) : ils éclatent aussi quand les adversaires viennent ou attaquent d'eux-mêmes comme les notes le prévoient, sauf un adversaire que le joueur tente d'éviter ; au passage suivant, les deux vagues sont livrées | 2026-11-20 |
| Filet `continuity` sur un regard ou une négation (« Tobie suit chacun de vos gestes », « Tobie n'a pas quitté la porte des yeux », « ne quitte pas l'escalier ») et sur un contenant (« une ration dans votre sac » lu comme poser le sac à dos) | Claude Haiku (banc medium du 2026-11-20, `shrine-party-fr` : 5 renvois) | Phrases sur le regard écartées (`LookWords`), verbe nié dans les trois mots qui précèdent écarté, objet nommé après « dans », « de », « from »… pris pour le contenant | 2026-11-20 |
| Filet `missedIntent` de la lumière (« I light my candle ») renvoyé trois fois alors qu'une bougie brûle déjà en main | Claude Haiku (banc medium du 2026-11-20, `shrine-en`) | Pas de filet quand le même objet est déjà allumé en main (`Srd521PlayerCharacter.MissedLight`) | 2026-11-20 |
| Filet `continuity` sur une réplique (« Osric has told us where his trail goes », dit par Mira, lu comme Osric qui suit le personnage) et `missedSceneChange` sur un récit au discours indirect sans `npc_told` (Aldric raconte la colline) | Claude Haiku (banc medium du 2026-11-20, 2e passage de `1ee57ed64014`) | Les répliques de la narration ne comptent plus pour les PNJ qui suivent ou partent ; en qualité medium, le mot de la sortie doit se trouver dans une phrase de la narration avec un verbe de déplacement (`ContinuityChecks.MotionWords`) | 2026-11-20 |
| Filet `continuity` des objets posés sur une question ou une demande à un PNJ (« Ask Thorin where he would lay the caltrops », « Proposer à Varek de poser sa lance »), un objet au nom d'un PNJ (« Letter of introduction to Sister Ysolde » et « Give Sister Ysolde the names… »), une locution (« Set to work on the grate ») | Claude Haiku (parties automatiques du 2026-11-21 : 9 à 12 renvois `continuity` par partie) | Pas de contrôle des objets posés quand l'entrée commence par une demande (`RequestWords`) ; les mots des noms de PNJ ne nomment pas un objet ; un verbe de dépôt suivi de « to », « out », « off »… n'en est pas un | 2026-11-21 |
| « J'allume ma bougie » proposé au joueur automatique 4 fois par scène alors qu'une bougie brûle déjà (elle n'éclaire qu'à 1,50 m, le personnage ne voit toujours rien à 4,50 m, et d'autres bougies restent dans le sac) | Claude Haiku (partie automatique de Pip, 2026-11-21) | Le SRD ne propose plus d'allumer une lumière du même objet qu'un membre tient déjà allumée, et propose d'abord une lumière qui porte jusqu'à `Vision.Around` (la lanterne à capote avant les bougies) | 2026-11-21 |
| « I light my lamp » proposé dans chaque scène sombre alors que la lampe de Mira est vide et qu'il n'y a plus d'huile (7 renvois `missedIntent`, la lampe s'éteint aussitôt) | Claude Haiku (partie automatique de Mira, 2026-11-21) | Le SRD ne propose plus une lumière qui ne peut pas brûler (`LightSources.CanBurn` : vide et sans carburant dans le sac) | 2026-11-21 |
| Test de Discrétion refusé comme une attaque parce que sa raison nomme un « combattant gobelin » (trois refus, puis repli) | Claude Haiku (partie automatique de Korga, 2026-11-21) | Les mots d'attaque du SRD (`AttackWords`) sont cherchés en début de mot (ou de deux mots joints : « tirer sur »), pas dans « combattant » ni « fighter » | 2026-11-21 |
| Filet `skippedCheck` sur deux noms partagés sans la tentative (« S'approcher de la grille de la cave pour l'examiner » pris pour « Forcer ou crocheter la grille de la cave », la galerie latérale, l'autel immergé) : 7 renvois sur 8 injustifiés dans deux parties | Claude Haiku (parties automatiques du 2026-11-21) | Trois mots en commun, ou deux dont le verbe qui ouvre l'action du test prévu | 2026-11-21 |
| Filet `skippedCheck` sur une question (« Demander à Grisk où il a trouvé le calice » pris pour « Dérober le calice au cou de Grisk ») | Claude Haiku (banc medium du 2026-11-20) | Les noms des PNJ ne comptent pas parmi les mots communs ; une entrée qui commence par une question ne correspond qu'à un test prévu qui en est une (« Interroger Hobb… ») | 2026-11-20 |
| Moments décisifs racontés autrement que le moteur (coup porté au mauvais membre, autre arme, adversaire « mort » avant le moteur) | Claude Haiku (banc, `campaign-transition-en`, `shrine-en`) | Qualité medium : rappel des moments décisifs « seulement ce que dit le moteur » (`GmPrompts.HighlightFaithful`) | 2026-11-20 |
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

| Problème observé | Modèle | Correction | Vérifié |
|---|---|---|---|
| Filet `continuity` sur un compagnon placé dans la scène (« Mira stays at the threshold », « Mira stays where she fell ») pris pour un départ : 10 renvois dans `campaign-transition-en` | Claude Haiku (banc du 2026-11-20) | Un compagnon (`Npc.Companion`) ne quitte jamais le personnage par le MJ : pas de filet de départ pour lui | Banc medium du 2026-11-20, Haiku : aucun `continuity` sur les 5 cas |
| Filet « objet unique » sur la corde que Pell donne alors que le personnage en a acheté une (4 renvois de suite) | Claude Haiku (banc du 2026-11-20) | L'objet du contenu encore placé dans le monde (porté par Pell) est un autre objet ; le moteur le retire du lieu une fois donné (`ItemsGained`) | Banc medium du 2026-11-20, Haiku |
| Filet `missedSceneChange` quand un PNJ parle du lieu suivant (« le sentier des Ronces est le plus court ») | Claude Haiku (bancs, `shrine-en`, `shrine-inn-fr`) | Les répliques entre guillemets ne comptent pas comme un départ (`ContinuityChecks.WithoutSpeech`) | Banc medium du 2026-11-20, Haiku : un seul `missedSceneChange` restant, au discours indirect (Aldric raconte le sanctuaire) : les mots de ce que la réponse consigne avec `npc_told` ou `record_fact` sont désormais écartés aussi (à revérifier) |

## 4. Fournisseurs jamais essayés en vrai

| Fournisseur | À vérifier |
|---|---|
| Anthropic (API Messages) | Schéma du MJ accepté par `output_config.format` ? Cache du préfixe ? Coût par tour |
| Codex (OpenAI) | Latence, schéma strict (`--output-schema`), limites d'usage |
| Claude Code | Outils MCP du monde (`rpg mcp world`) : le MJ s'en sert-il ? |
| Claude Sonnet / Opus | Partie complète pour comparer à Haiku |
