# Getting started — Soroto

*[En français plus bas](#francais)*

Soroto is a solo roleplaying game: an AI model plays the game master (GM), a rules engine (SRD 5.2.1, 5E-compatible) arbitrates dice, hit points, items and fights. This guide goes from nothing to a first game.

## 1. An AI model

The Soroto server runs no model: you bring your own through the **Soroto bridge**.

| Choice | For whom | Setup |
|---|---|---|
| **Claude Code** (Claude subscription) | Simplest, and the best GM observed | Install Claude Code, run `claude` once to sign in |
| **Codex** (ChatGPT subscription) | ChatGPT subscribers | `npm install -g @openai/codex`, then `codex login` |
| **Anthropic API** | Pay as you go | Create a key in the Anthropic console |
| **LM Studio / Ollama** (local) | A GPU with 12 GB or more | Install LM Studio, download **Qwen3-14B**, start the server (`lms server start`) and load the model with a 24k context, fully on the GPU: `lms load qwen3-14b --context-length 24576 --gpu max --parallel 1` (16k is not enough at level 5 with a companion) |

A local model works, but follows the scenario less faithfully and answers more slowly (30 s to a few minutes per turn); see [GM_ISSUES.md](GM_ISSUES.md).

## 2. The Soroto bridge

1. Sign in to the site (invitation link from the administrator).
2. **Tools** page: download the bridge for your system and run it (a single file, nothing to install).
3. In the bridge: server address, e-mail, password, "Sign in".
4. "Detect" finds Claude Code, Codex, LM Studio and Ollama; add the model, then "Test": the form says what to do if something is missing.
5. The site's **Tools** page: choose the GM's model (and, if you wish, a lighter one for summaries). Keep the bridge open while you play (it hides in the notification area).

## 3. A character

**Games** page → "Create a character": species, class, background, abilities, equipment, one question at a time, with the sheet as a preview. Four **pregenerated** characters are ready to play: Thorin (Fighter), Elora (Wizard), Pip (Rogue), Mira (Cleric).

## 4. The first game

**Games** page → "New game":

- The **campaign** "Willow Vale Chronicles": five adventures from level 1 to level 5. The recommended way to start.
- **A companion** is recommended: the campaign's fights are written for a character and one companion (alone, they get very hard from level 2). Tick another of your characters (a pregenerated one will do: Mira with a fighter or a rogue, Thorin with a spellcaster).
- Or a single adventure, a world to explore freely, or nothing: the GM improvises.

## 5. Playing

- **Write what your character does**, in the first person: "I ask Bertha what happened to her son." Several actions in one sentence are handled in order.
- **The GM's ideas** (buttons under the input) send an action in one click; what the GM left for later is there too.
- **Rolls**: when the GM asks for a check, the engine rolls once you confirm, then the GM narrates what follows.
- **Fights** are played turn by turn with the encounter's buttons (attack, spells, movement…); the GM narrates the decisive moments.
- **The sheet** (one tab per party member): equip, drink a potion, light a torch; level choices show up when the character gains one.
- **Resuming a game**: open it again from the Games page; "Previously…" sums up what happened.
- If the model fails (server stopped, timeout), **the game does not change**: the message says what to do, then send your action again.

## From the command line

The `rpg` CLI plays without server or bridge, with the same models:

```powershell
dotnet run --project src/Rpg.Cli -- character list
dotnet run --project src/Rpg.Cli -- play new Mira --companions Thorin --campaign willow-vale-chronicles --preset claude-code --model sonnet --timeout 600
dotnet run --project src/Rpg.Cli -- play new Thorin --companions auto --campaign willow-vale-chronicles --preset lmstudio --model qwen3-14b
dotnet run --project src/Rpg.Cli -- play continue mira
```

`/help` in a game lists the commands (`/sheet`, `/party`, `/glossary`, `/equip`…). `--quality low|medium` sets what the engine asks of the GM: `low` (default with LM Studio, Ollama and OpenAI-compatible servers) keeps the prompt short for a local model in a 24k context, `medium` (default with Claude Code, the Anthropic API and Codex) adds reminders and a check of the planned checks. On the server: `Game:Quality` in `appsettings.json` (default `medium`).

---

<a id="francais"></a>
## Français

Soroto est un jeu de rôle en solo : un modèle d'IA tient le rôle de maître du jeu (MJ), un moteur de règles (SRD 5.2.1, compatible 5E) arbitre les dés, les points de vie, les objets et les combats. Ce guide mène de zéro à une première partie.

### 1. Un modèle d'IA

Le serveur Soroto ne fait pas tourner de modèle : vous apportez le vôtre par le **pont Soroto**.

| Choix | Pour qui | Mise en route |
|---|---|---|
| **Claude Code** (abonnement Claude) | Le plus simple, et le meilleur MJ observé | Installez Claude Code, lancez `claude` une fois pour vous connecter |
| **Codex** (abonnement ChatGPT) | Abonnés ChatGPT | `npm install -g @openai/codex`, puis `codex login` |
| **API Anthropic** | Paiement à l'usage | Créez une clé dans la console Anthropic |
| **LM Studio / Ollama** (local) | Carte graphique de 12 Go ou plus | Installez LM Studio, téléchargez **Qwen3-14B**, démarrez le serveur (`lms server start`) et chargez le modèle avec 24k de contexte, entièrement sur la carte : `lms load qwen3-14b --context-length 24576 --gpu max --parallel 1` (16k ne suffit pas au niveau 5 avec un compagnon) |

Un modèle local fonctionne, mais suit le scénario moins fidèlement et répond plus lentement (30 s à quelques minutes par tour) ; voir [GM_ISSUES.md](GM_ISSUES.md).

### 2. Le pont Soroto

1. Connectez-vous au site (lien d'invitation reçu de l'administrateur).
2. Page **Outils** : téléchargez le pont pour votre système et lancez-le (un seul fichier, rien à installer).
3. Dans le pont : adresse du serveur, e-mail, mot de passe, « Se connecter ».
4. « Détecter » trouve Claude Code, Codex, LM Studio et Ollama ; ajoutez le modèle, puis « Tester » : le formulaire dit quoi faire si quelque chose manque.
5. Page **Outils** du site : choisissez le modèle du MJ (et, si vous voulez, un modèle plus léger pour les résumés). Gardez le pont ouvert pendant la partie (il se range dans la zone de notification).

### 3. Un personnage

Page **Parties** → « Créer un personnage » : espèce, classe, historique, caractéristiques, équipement, une question à la fois, avec la fiche en aperçu. Quatre personnages **prétirés** sont prêts à jouer : Thorin (Guerrier), Elora (Magicienne), Pip (Roublard), Mira (Clerc).

### 4. La première partie

Page **Parties** → « Nouvelle partie » :

- **Campagne** « Chroniques du Val des Saules » : cinq aventures du niveau 1 au niveau 5. C'est la partie conseillée pour commencer.
- **Un compagnon** est conseillé : les combats de la campagne sont écrits pour un personnage et un compagnon (seul, ils deviennent très durs dès le niveau 2). Cochez un autre de vos personnages (un prétiré convient : Mira avec un guerrier ou un roublard, Thorin avec un lanceur de sorts).
- Ou une aventure seule, un monde à explorer librement, ou rien : le MJ improvise.

### 5. Jouer

- **Écrivez ce que fait votre personnage**, à la première personne : « Je demande à Berthe ce qui est arrivé à son fils. » Plusieurs actions dans une phrase sont traitées dans l'ordre.
- **Les idées** du MJ (boutons sous la saisie) envoient une action en un clic ; ce que le MJ a laissé pour plus tard y figure aussi.
- **Les jets** : quand le MJ demande un test, le moteur lance les dés après votre confirmation, puis le MJ raconte la suite.
- **Les combats** se jouent au tour par tour avec les boutons de la rencontre (attaque, sorts, déplacement…) ; le MJ raconte les moments décisifs.
- **La fiche** (onglet par membre du groupe) : équiper, utiliser une potion, allumer une torche ; les choix de niveau apparaissent quand le personnage en gagne un.
- **Reprendre une partie** : rouvrez-la depuis la page Parties ; « Précédemment… » résume ce qui s'est passé.
- Si le modèle échoue (serveur arrêté, délai dépassé), **la partie ne change pas** : le message dit quoi faire, puis renvoyez votre action.

### En ligne de commande

Le CLI `rpg` joue sans serveur ni pont, avec les mêmes modèles (voir les commandes plus haut, avec `--lang fr`). `/aide` dans une partie liste les commandes (`/fiche`, `/groupe`, `/glossaire`, `/équiper`…). `--quality low|medium` règle ce que le moteur demande au MJ : `low` (défaut avec LM Studio, Ollama et les serveurs compatibles OpenAI) garde le prompt court pour un modèle local en 24k de contexte, `medium` (défaut avec Claude Code, l'API Anthropic et Codex) ajoute des rappels et un contrôle des tests prévus. Sur le serveur : `Game:Quality` dans `appsettings.json` (défaut `medium`).
