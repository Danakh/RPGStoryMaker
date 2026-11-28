# Limitations du MJ (LLM) — ORACLE

Ce que les modèles font mal en tenant le rôle de MJ, observé en parties réelles (humaines ou `rpg play auto`) : ce qui reste à corriger ou à vérifier. Le moteur arbitre ; quand un modèle se trompe, la parade est d'abord déterministe (champ de décision obligatoire, filet à un coup, consigne dans le rappel), jamais un calcul confié au modèle. Depuis le 2026-11-24, la v1 (jalon 1 de la [feuille de route](ROADMAP.md)) vise Claude en qualité medium ; une différence avec les modèles locaux en qualité low est acceptée, et leurs problèmes propres (Qwen3-14B seul dans la colonne « Modèle ») attendent le jalon 3.

Ce que le moteur demande au MJ dépend de la qualité (`GmQuality`, `--quality low|medium`) : `low` (défaut avec LM Studio et les serveurs compatibles OpenAI) pour Qwen3-14B en 24k de contexte, `medium` (défaut avec Claude Code, l'API Anthropic et Codex) pour Haiku et au-delà ; une correction qui alourdit le prompt ou renvoie plus de réponses va dans `medium`. Pour chiffrer un problème ou une correction : `rpg bench run all` puis `rpg bench compare` (rejets par filet, actions refusées, récompenses perdues, notes du juge, par modèle et par empreinte du prompt).

Une correction faite passe en section 2 ; une fois éprouvée en partie réelle, elle sort de cette page (son détail reste dans le message de commit). Les corrections antérieures au 2026-11-24 ont toutes tourné pendant les passes des 12 classes avec Haiku et Qwen3-14B : ce qui y est resté défaillant est en section 1. Les bancs et les passes en détail (chiffres par cas et par classe) sont dans l'historique de ce fichier.

## Modèles observés

| Modèle | Fournisseur | Dernières mesures | Bilan |
|---|---|---|---|
| **Qwen3-14B** (local, LM Studio Vulkan) | `lmstudio` | Banc du 2026-11-21, qualité low (juge Sonnet) : 2,4/5, 2,55 réponses renvoyées pour 10 entrées. Passe des 12 classes du 2026-11-21 au 2026-11-24 : 2 campagnes terminées, 5 morts, 5 parties arrêtées à 800 entrées dans une scène qui ne finit pas ; ~170 entrées par aventure | Suit le scénario de façon fragile, s'enlise dans une scène ; la plupart des filets viennent de lui. Médiane de 13 s par entrée entièrement sur la carte graphique |
| **gpt-oss-20b** (local, LM Studio Vulkan, effort de raisonnement low) | `lmstudio` | Banc du 2026-11-26, qualité low, empreinte `4c6222cfaa9d` (juge Sonnet) : 1,83/5 contre 2,07 pour Qwen3-14B sur la même empreinte, 2 réponses renvoyées pour 10 entrées ; effort medium 1,93 (dans le bruit) pour un temps doublé. Passe des 12 classes du 2026-11-26 au 2026-11-27 : 3 campagnes terminées, 9 morts, aucune partie enlisée (avancée forcée par le moteur 0 à 8 fois par partie) ; ~90 entrées par aventure | Avance dans le scénario mais perd des récompenses prévues (4 à 10 par partie : héros en retard d'un niveau, Vesper au niveau 1 dans l'aventure 2) ; les 9 morts sont dans des combats prévus que la simulation gagne à 90–100 %, presque toutes après la mort du compagnon (jamais relevé ensuite) ; combat de « Rupture du marché » lancé après une négociation réussie (Korga). Continuité faible (1/5 au banc), fautes de français. Médiane de 9 s par entrée, ≈ 50 jetons/s |
| **Claude Haiku** | `claude-code` | Bancs du 2026-11-20 : 3,3 à 3,5/5 (low et medium). Passe des 12 classes du 2026-11-21, qualité medium : 10 campagnes terminées, paladin et roublard morts dans des combats prévus (question d'équilibre) ; ~60 entrées par aventure, ≈ 1 réponse renvoyée pour 10 entrées | Bon suivi du scénario ; continuité faible ; laisse partir le joueur sans résoudre la scène. Médiane 9 s |
| **Claude Sonnet** | `claude-code` | Banc du 2026-11-20 : 3,6/5 (noté par Sonnet lui-même) | Le meilleur sur le scénario, la continuité et les PNJ ; décide encore des gestes du personnage. Médiane 7 s |
| Claude Opus, Anthropic (API), Codex, Ollama, OpenAI-compatible | — | Jamais en partie réelle | Voir section 3 |

« Non noté » = le modèle de la partie n'a pas été consigné (sans doute Qwen3-14B, la plupart des parties de ces jours-là).

**Bruit du juge** : les mêmes parties notées trois fois donnent 3,43, 3,57 et 3,50 ; un écart de moins de 0,2 entre deux bancs ne dit rien, juger sur les filets et les faits de la partie.

**Modèle local** : un MJ local demande 24k de contexte (en 16k, `harvest-siege-fr` dépasse dès la première requête), et le prompt monte jusqu'à ≈ 100 000 caractères en fin de campagne, au-delà des 24k : LM Studio renvoie alors la requête raccourcie sans erreur (449 fois pendant la passe Qwen3-14B, dont 445 dans les parties en français, sans lien avec les scènes qui ne finissent pas). Sur la machine de test (Radeon RX 9060 XT, 16 Go de VRAM), Qwen3-14B Q4_K_M en 24k tient entièrement sur la carte (environ 12 Go) avec `lms load … --gpu max --parallel 1` et, dans la configuration du modèle de LM Studio, `llm.load.llama.keepModelInMemory` et `llm.load.llama.tryMmap` à `false` : moins de 2 Go de RAM. Si le modèle est déchargé en cours de partie, la requête suivante le recharge avec la configuration par défaut (16k) : tout décharger (`lms unload --all`) et recharger en 24k. gpt-oss-20b (MXFP4) tient en 64k sur la même carte (14,2 Go ; 13,4 Go en 32k, la fenêtre glissante de la moitié des couches limite le cache) : 100 000 caractères font ≈ 26 000 jetons en français, aucune troncature pendant sa passe (prompt maximal 117 000 caractères). Son raisonnement arrive dans le champ `reasoning`, hors du `content` ; l'effort se règle dans LM Studio (`ext.virtualModel.customField.openai.gptOss20b.reasoningEffort`, low par défaut) : en high il dépasse `GmMaxTokens`.

## 1. Problèmes connus, non corrigés

### Suivi du scénario et narration

| Problème | Modèle | Piste |
|---|---|---|
| Reformule la question du joueur sans donner la réponse du PNJ | Qwen3-14B | Consigne « un PNJ interrogé répond » dans le rappel ; filet si la narration ne contient pas de réplique ? |
| Retient un indice que la scène dit « donné librement » | Qwen3-14B | Marquer les indices libres dans le contenu, les rappeler tant qu'ils ne sont pas donnés |
| Narration de départ qui décrit déjà le lieu suivant, autrement que ses notes | Qwen3-14B | Le rappel d'aventure dit déjà de s'arrêter au départ ; à renforcer si ça persiste |
| Issue prévue d'un test non respectée (raconte l'inverse du résultat ou du `PlannedOutcome`) | Qwen3-14B | Filet sur la narration qui suit un test prévu ? |
| Prompt au-delà du contexte, renvoyé tronqué par LM Studio sans erreur (voir « Modèle local » plus haut) | Qwen3-14B en 24k (LM Studio) | Budget de taille du prompt (jalon 3 de la feuille de route) |
| Combat improvisé à la place du combat prévu de la scène (10 méphites vaporeux au lieu de la vague du tocsin : Thorin et Mira tués) | Qwen3-14B (qualité low) | Dans une scène dont un combat prévu n'est pas encore livré, renvoyer un `start_combat` improvisé vers le combat prévu ; compter le nombre d'adversaires dans le budget |
| Narration qui décide à la place du joueur (gestes, pensées, serment, « vous comprenez que… », déplacements) | Tous (banc du 2026-11-20 : liberté 3, 3,6 et 3,2 pour Qwen3-14B, Haiku et Sonnet) | Consigne de la qualité medium (`GmPrompts.Freedom`, 2026-11-20) : sans effet mesurable au banc (Haiku 3,6 → 3,4) ; filet sur les déplacements du personnage non annoncés ? |
| Laisse partir le joueur d'une scène sans en résoudre l'objectif (descend dans la crypte sans libérer Tobie, quitte le marché sans le calice) : les récompenses prévues sont perdues | Claude Haiku (banc medium du 2026-11-20 : 5 récompenses perdues) | Les départs viennent souvent d'une suggestion du MJ menant vers la sortie : qualité medium, rappel des objectifs encore ouverts (`AdventureActions.OpenGoals` : la première suggestion mène vers l'un d'eux) ; ensuite 2 et 3 récompenses perdues, dont des objectifs ratés honnêtement (Persuasion et Intimidation d'Osric échouées) |
| Revient dans une scène déjà jouée : adversaires morts revenus, calice de nouveau au cou de Grisk, loup tué qui resurgit | Qwen3-14B (banc, `shrine-inn-fr`) | Rappeler dans la scène en cours les adversaires morts et les objets déjà pris ; refuser un combat prévu d'une scène déjà quittée |
| Éléments prévus d'une scène sautés : la fronde de Tobie jamais trouvée, la piste de grains de blé, Wenna jamais interrogée, le squelette en manteau tué sans que sa clé d'argent et sa carte soient trouvées | Qwen3-14B (qualité low) ; Claude en qualité medium : rappel « encore à découvrir » (`AdventureActions.ToDiscover`), Hedda toujours absente au banc | Indices (`clues`) : impossible de savoir lesquels sont découverts, faute de lien avec `record_fact` |
| État d'un objet contradictoire (fronde rangée dans le sac, puis serrée par Tobie) | Claude Haiku (banc) | — |
| Détails inventés hors du contenu (Pendentif d'argent donné par le moteur, allumettes + briquet, torche dans une scène en ténèbres) | Qwen3-14B (banc, `shrine-en`) | Filet sur un objet de valeur créé dans un lieu « meublé » ? |
| Sorties événementielles (« Les premiers morts émergent… ») jamais déclenchées par le MJ | Non noté (scène `tocsin` de `harvest-requiem`), Qwen3-14B (banc du 2026-11-19, `harvest-siege-fr` : 20 entrées sans quitter la scène d'ouverture, aucun des deux combats prévus) ; Claude : corrigé en qualité medium (`AdventureActions.FoesComing`) | Consigne générique sur les sorties déclenchées par un événement + indication dans la scène ; la consigne medium des combats prévus est à essayer en low sur Qwen3-14B ; l'avancée forcée du moteur propose désormais les combats prévus pas encore livrés |
| Combat raconté sans le moteur : coups portés et morts abattus en narration, sans jet ni combat, créature inventée (« mort-livide ») | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration de coups portés quand le joueur attaque sans que la réponse lance un combat ? |
| Test annoncé dans la narration (« Un test de Sagesse (Perception) est nécessaire ») sans le champ `check` : rien n'est lancé, trois fois de suite | Qwen3-14B (banc, `shrine-party-fr`) | Filet : nom d'une compétence + « test » dans la narration sans `check` |
| Passage de narration répété mot pour mot d'un tour à l'autre | Qwen3-14B (banc, `harvest-siege-fr`) | Filet sur une narration identique à la précédente ? |
| État d'un PNJ contradictoire (Tobie délié, puis « toujours ligoté » à l'auberge, puis délié ; « son père » pour Berthe ; Tobie qui a dix ou douze ans au lieu de quinze) | Qwen3-14B (qualité low) ; Claude : corrigé en qualité medium (`GmPrompts.PartyStates`) | La description du contenu reste figée (« ligoté et affamé ») : un état initial distinct de la description ? |
| Détour hors de l'aventure raconté dans la scène en cours (la cabane du passeur au sud du hameau, avec `--generate-scenes`) : « hors du cadre » jamais choisi, aucun `change_location`, et le personnage est de nouveau à l'auberge à l'entrée suivante | Claude Haiku (essai du 2026-11-21) | Proposer « hors du cadre » dans le rappel quand l'entrée nomme un lieu inconnu de l'aventure et du monde ? |
| Combat prévu qui s'ouvre sur un groupe blessé ou déjà au contact au lieu de « proche » : 4 des 5 morts de la passe dans des combats que la simulation gagne à 97–99 % (Varek, ossuaire) | Qwen3-14B (qualité low) | Rappeler l'état du groupe avant un combat prévu, proposer un repos court ; distance de départ d'un combat prévu donnée par le contenu ? |
| Téléportations entre lieux, indices et objets inventés (un calice dans les ronces, des parchemins) | Qwen3-14B (banc du 2026-11-21) | — |
| Fautes de français (« vous courrez », « Il faut que vous tiennent », « s'advance », « un grand cloche ») ; jetons chinois malgré le filet `foreignScript` (138 renvois dans la passe, tous en français) | Qwen3-14B | Limite du modèle |
| Narrations de moments décisifs presque identiques dans un long combat | Non noté | Passer au MJ ses dernières narrations de moments décisifs, demander de varier |
| Passe des niveaux 6 à 10 (Landes d'Ardoise, 2026-11-25) : 6 à 11 réponses rejetées par partie sur 80 à 120 entrées, aucune action refusée ; pas de problème de MJ nouveau relevé avant la fin des parties | Claude Haiku (passe, graine 1) | À relire quand les parties seront finies |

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

## 3. Fournisseurs jamais essayés en vrai

| Fournisseur | À vérifier |
|---|---|
| Anthropic (API Messages) | Schéma du MJ accepté par `output_config.format` ? Cache du préfixe ? Coût par tour |
| Codex (OpenAI) | Latence, schéma strict (`--output-schema`), limites d'usage |
| Claude Code | Outils MCP du monde (`rpg mcp world`) : le MJ s'en sert-il ? |
| Claude Sonnet / Opus | Partie complète pour comparer à Haiku |
