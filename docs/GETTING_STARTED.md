# Getting started — Soroto

*[En français plus bas](#francais)*

Soroto is a solo roleplaying game: an AI model plays the game master (GM), a rules engine (SRD 5.2.1, 5E-compatible) arbitrates dice, hit points, items and fights. This guide goes from nothing to a first game: open the page, plug in a model, play.

## 1. My setup → what to choose

Soroto is played **in your browser**: open **[the Soroto page](https://www.ratzngodz.fr/soroto/)**, nothing to install, your games stay in your browser. Its game master is the model you plug in on the **LLM** page:

| Your setup | The model to plug in | GM quality |
|---|---|---|
| A **Claude** subscription | **Claude Code**, through the **Soroto bridge** (section 2) | The best measured (bench 3.4–3.5 / 5) |
| A **ChatGPT** subscription | **Codex**, through the **Soroto bridge** | Good |
| A graphics card with **16 GB** or more and **32 GB of RAM** | **LM Studio**: **Qwen4 35B A3B** (unsloth's UD-IQ3_XXS quantization, see below), 32k context | The best open model measured (3.0 / 5), ≈ 20 s per answer, free, offline |
| A graphics card with **16 GB** or more | **Ollama** or **LM Studio**: **Muse Glimmer 30B** or **Gemma 4 26B**, 32k context | Fair (2.7–2.9 / 5), free, offline |
| A graphics card with **10 to 16 GB** | **Ollama** or **LM Studio**: **Gemma 4 12B**, 32k context | Fair (2.6 / 5), more answers corrected |
| No graphics card, no subscription | An **OpenRouter** API key (free models, a few calls a day) | Depends on the model |
| Someone runs a **Soroto server** for you | The **Soroto bridge**, signed in to that server (section 8) | Depends on your model |

**Your games** stay in this browser, on this device: clearing the site's data deletes them, and the browser may do it by itself when the disk is full (or, with Safari, after a week without a visit), unless it agreed to keep them (**Games** page). Keep the games that matter in a file (**⬇** in the list); the same page takes them back, on another device too. If a message says that your last actions are not saved, do that before closing the page.

Rather an application on your computer? **Soroto** also exists for Windows, Linux and macOS (section 3): games in a folder, models found on their own.

## 2. Plug in your model (the Soroto page)

On the page, **LLM** → **"Plug in your model"**. The page calls the model itself: nothing goes through a Soroto server, and your settings and keys stay in your browser.

- **OpenRouter**: create a key at [openrouter.ai/keys](https://openrouter.ai/keys), choose "OpenRouter", paste the key, type a model id (ending with `:free` for free models), "Save and test".
- **Ollama**: `ollama pull <tag>` (for example `gemma4:12b`), then start Ollama so that it accepts the page and keeps a 32k context: `OLLAMA_ORIGINS=*` and `OLLAMA_CONTEXT_LENGTH=32768` (on Windows, as user environment variables, then restart Ollama). Choose "Ollama", type the tag, "Save and test".
- **LM Studio**: download the model, load it with a **32k context**, and in the "Developer" tab start the server and tick **"Enable CORS"**. Choose "LM Studio", type the model's id, "Save and test".
  - **Qwen4 35B A3B**: search `unsloth/Qwen4-35B-A3B-GGUF` and take the **UD-IQ3_XXS** quantization (29 GB; the catalog's Q4, 36 GB, does not fit with 32 GB of RAM). It needs the llama.cpp engine 2.86 or later (LM Studio's "Runtime" settings). Load it with a 32k context, about 12 of the 41 layers' experts on the CPU ("Number of layers for which to force MoE weights onto CPU"), speculative decoding off and, if offered, thinking off; its id is then `qwen4-35b-a3b`.
  - *Optional, if you lack RAM*: during a long game LM Studio's engine keeps up to 8 GB of past prompts in RAM (with Qwen4: from about 7 GB at load to 15 GB). To cap that cache at 3 GB, with no measured loss of speed, set the environment variable `LLAMA_ARG_CACHE_RAM` to `3072` (Windows, PowerShell: `[Environment]::SetEnvironmentVariable('LLAMA_ARG_CACHE_RAM', '3072', 'User')`), then quit LM Studio completely (including its notification area icon) and start it again. It applies to every model LM Studio loads.
- **Claude Code, Codex, the Anthropic API** — a web page cannot run them, the **Soroto bridge** lends them to the page:
  1. Download `soroto-bridge-<version>-<platform>.zip` from the [latest release](https://github.com/Danakh/RPGStoryMaker/releases/latest), unzip it and run `soroto-bridge` (same SmartScreen and Gatekeeper steps as in section 3).
  2. Install and sign in to your model: Claude Code ([claude.com/claude-code](https://claude.com/claude-code), then `claude` once in a terminal), or Codex (`npm install -g @openai/codex`, then `codex login`).
  3. In the bridge, "Detect" then "Test". Its **"Soroto web page"** section shows a key: "Copy the key".
  4. On the page, **LLM** → "The Soroto bridge": paste the key, "Connect". If the browser asks for access to devices on your local network, accept: that is the bridge (`http://localhost:5056`, on this computer only). Keep the bridge open while you play.

Then choose the model of each role ("Game master", and if you wish a lighter one for "Summaries") at the top of the LLM page. If a model does not answer, its line says what to check (the key, CORS, the server started).

**Portraits (optional, first version).** An image server can draw the portrait of your hero (during the character's creation, or in the game's sidebar) and of the NPCs (the journal's NPCs tab). The author model writes the picture's prompt, the image server draws it. Your portraits stay in your browser (or, with the downloaded Soroto, on your computer), apart from your games. In **LLM** → **"Assistant: image model (portraits)"**, which also explains the installation step by step (its "Install an image server on this computer" section, with the files to download, the recipes to copy and the command to start the server); the model chosen shows under **"AI models"**:
- **AUTOMATIC1111, Forge or SD.Next**: start the web UI with `--api --cors-allow-origins=*`, choose "Stable Diffusion web UI", "Save and test".
- **stable-diffusion.cpp** (recommended; its Vulkan build works on AMD, Intel and NVIDIA cards): download `sd-…-bin-win-vulkan-x64.zip` from its [releases](https://github.com/leejet/stable-diffusion.cpp/releases). Put the files of one or more models in its `models` folder and their **recipe** in `models/recipes` (the assistant gives both for Z-Image Turbo, DreamShaper XL Lightning and FLUX.1 schnell). Start it with `sd-server --model-dir models --listen-port 1235 --cors-origins <the page's address>` (LM Studio already uses port 1234). Choose "stable-diffusion.cpp": the server's models appear in a list, each with its own steps and settings; pick one. On a 16 GB card a portrait takes 6 to 15 seconds once the model is loaded; the first one after a change of model waits 30 to 90 seconds for the loading. Z-Image Turbo follows the description best (tusks, ears), DreamShaper is the fastest but draws humans more readily.
- **OpenAI**: your API key and the model `gpt-image-1`. Each portrait costs money.

With one graphics card, keep **"Free the graphics card while drawing"** ticked. Your LM Studio or Ollama model is then unloaded while the picture is drawn, then loaded again with the same context. The game waits meanwhile, so a portrait takes a minute or two.

**Portraits of the content.** The worlds, campaigns and adventures shipped with Soroto have a portrait for each of their named characters: nothing to install, they show in the library, in the journal once you know the person, and in fights. For **your own** worlds, campaigns and adventures, a **"Portraits of the characters"** panel shows once they are saved, and any day later at the bottom of the content's editor (**Library** → your content → **Edit**). With an image model, draw all the missing ones at once, or describe one and draw it again; without any, choose your own pictures. Games already started show them too.

The same image model can illustrate the stories of the **Tools** page (**Stories** tab): set **Pictures** (0 by default, 6 at most) before writing. Once the story is written, the pictures are drawn one by one and placed in the text; the arrows under a picture move it, × removes it. The people of a game keep the looks of the portraits you had drawn (hair, clothes; not exactly the same face). **Illustrate** does the same for a story already written.

**Creating an open campaign.** In the **Library**, "Open campaign, step by step" builds a campaign in a world of your choice: a town to live in, quests to pick, factions that move without you and a great goal far ahead. For each of the seven steps, choose one of the author model's ideas, leave it to the model, or write it yourself in a form. What the model writes stays hidden, since you are going to play it. The draft is kept between two sessions.

**Trying a fight.** The **Tools** page, **Fight** tab, plays a fight outside any game, without an AI model. Take the party of one of your games, add characters of the library, choose monsters of the glossary and how many, then "Start the fight". With the SRD the fight is on a grid (or ordinary); with LIH99 it is in JRPG formation. The fighters are copies: your games and characters do not change.

### On a phone

The page adapts to a phone: during a game, tabs at the top (Story, Fight, Sheet, Journal), your text at the bottom. The model must be one the phone can reach: an **OpenRouter** key works; a model on your computer does not (the page only calls `https://` addresses and the device it runs on).

To have Soroto as an application, with its icon and the whole screen: on Android, the browser's menu → "Install app" or "Add to Home screen"; on an iPhone, Safari's share button → "Add to Home Screen"; on a computer, the install icon in the address bar of Chrome or Edge. Once opened with a network, it also opens without one, to read your games or try a fight. **On an iPhone the application does not see the games of Safari**: save them to a file first (**⬇** in the list) and open them in the application.

## 3. Or: Soroto on your computer

1. On the [latest release](https://github.com/Danakh/RPGStoryMaker/releases/latest), download `soroto-<version>-<platform>.zip`: `win-x64` (Windows), `linux-x64` (Linux), `osx-arm64` (Mac with Apple silicon), `osx-x64` (Intel Mac).
2. Unzip it anywhere and run `soroto` (`soroto.exe` on Windows). Nothing to install: it is one folder.
   - **Windows**: the packages are not signed yet, SmartScreen may say "Windows protected your PC": **More info → Run anyway**.
   - **macOS**: Gatekeeper blocks unsigned downloads; once, in a terminal, in the unzipped folder: `xattr -dr com.apple.quarantine .` then `./soroto`.
   - **Linux**: `./soroto`; the notification icon depends on the desktop (GNOME needs the AppIndicator extension).
3. Your browser opens on Soroto (an address like `http://127.0.0.1:5055`). Soroto stays in the notification area: its window lists your models, starts Soroto with your session if you wish, and tells when a new version is out. Closing the browser does not stop it: **Quit** from the icon.
4. **LLM** page → **"Assistant: which model to choose?"**: it reads your graphics card, recommends the models above and adds the one you pick (Claude Code, Codex, OpenRouter, LM Studio, Ollama: no CORS to allow, no bridge needed). The Soroto window ("Models") also adds, edits and tests models; "Detect" finds Claude Code, Codex, LM Studio and Ollama.
5. For pictures with **stable-diffusion.cpp** (see "Portraits" above), do not start the server yourself: in the Soroto window, section **"Pictures"**, choose its folder (the one with `sd-server` or `bin`, and `models`). Soroto starts the server each time, stops it when you quit, and picks a first model (change it on the LLM page). The model is loaded at the first drawing, not when Soroto starts: it would take the graphics card from the game master.

Your games, characters and settings stay on your computer: `%APPDATA%\Soroto\local` on Windows, `~/.config/Soroto/local` on Linux and macOS.

Soroto keeps the GM's prompt within the model's context (it reads LM Studio's; give it for Ollama in the model's settings): when it does not fit, the least useful parts are left out first. If the server still cuts the prompt, a warning says so: load the model with a larger context.

## 4. A character

**Games** page → "Create a character": species, class, background, abilities, equipment, one question at a time, with the sheet as a preview. Suggestions are already filled in where they help (a name, where the scores go, skills and spells of the class): keep them or change them. The "?" beside a choice explains what it is for. Four **pregenerated** characters are ready to play: Thorin (Fighter), Elora (Wizard), Pip (Rogue), Mira (Cleric).

## 5. The first game

**Games** page → "New game":

- The **campaign** "Willow Vale Chronicles": five adventures from level 1 to level 5. The recommended way to start.
  Or the **open world** "The Highcairn Guild" (levels 1 to 5): between two adventures you live in the town of Highcairn (shops, inn, rumors), then pick a quest on the Adventurers' Guild board or go down one more level of the Undercairn dungeon — tell the GM, or use the "In town, set off for" buttons. Four companions wait in town (at the guild, the market and the inn): up to three may join you. The board follows your party's strength: alone, you are offered easier quests. The vale does not wait for you: your renown grows with your deeds, some duties are forced on you, and something stirs under the hill. The journal's "World" tab shows where you stand.
- **A companion** is recommended: the campaign's fights are written for a character and one companion (alone, they get very hard from level 2). Tick another of your characters (a pregenerated one will do: Thorin, or Korga with a fighter).
- Or a single adventure, a world to explore freely, or nothing: the GM improvises.

## 6. Playing

- **Write what your character does**, in the first person: "I ask Bertha what happened to her son." Several actions in one sentence are handled in order.
- **The GM's ideas** (buttons under the input) send an action in one click; what the GM left for later is there too.
- **Rolls**: when the GM asks for a check, the engine rolls once you confirm, then the GM narrates what follows.
- **Fights** are played turn by turn with the encounter's buttons (attack, spells, movement…); the GM narrates the decisive moments.
- **The sheet** (one tab per party member): equip, drink a potion, light a torch; level choices show up when the character gains one.
- **Engine** box: undo the GM's last answer, or move on a scene that drags.
- **A goal of your own**: in a free game, between two quests, "🎯 Set myself a goal" ("find my brother"), or simply say it to the GM. You are shown what the quest will be, with what it assumes about your character: confirm it, correct it in a sentence or drop it. Nothing begins before that. Nobody pays for such a goal, but it earns the experience of a quest.
- **Solo play tools** (off by default, ticked in the new game form or in the "Solo play tools" panel of the play page): the oracle and random events (the engine draws an unforeseen event the GM must make happen, at the start of scenes and on the oracle's doubles). "Roll the dice automatically" makes the rolls the GM asks for without waiting for your click. The arrow beside an option shows what it does.
- **The oracle** (once turned on: 🔮 button beside the input, or an input starting with `?`): a yes-or-no question about the world ("Is the guard corrupt?") answered by the dice, with the likelihood you choose (`?+` likely, `?-` unlikely…) or, with the "Likelihood judged by the GM" option, left to the GM (a plain `?`; `?=` is a sure 50/50), sometimes with a twist ("yes, but…") or a random event; the GM must tell the story with that answer, which becomes a fact of the world.
- **Save points and branches** (option): name a save point before a risky choice, then go on from it in a new game (a branch) — the original stays as it is. In the console: `/point <name>`, `/points`, `/branch [n] <title>`.
- **Tactical combat on a map** (option, SRD only): fights played like a miniatures game, on a gridded map drawn from the place's description by the author model, once per place (one more call; without it, the engine draws one). You play the turn of every member of the party and of the creatures they summon: click a square to go there (orange squares let an enemy strike you on the way, and ask you to confirm), click a token to see what you can do to it. An area spell (Fireball, a breath) is aimed at a square: the map shows what it covers and names who is caught, your friends included — then click to cast; with a finger, tap once to see and again to confirm. "Leave to their tactics" has a companion play alone until you take them back. Doors open and close (free, once a turn), a locked one is broken down, fog hides, webs burn, and a shove can send an enemy into a pit. Whoever flies can go up, out of reach of swords, and falls when knocked out of the air. In the console: `move e5`, `open e5`, `cast fireball e5`, `delegate Pip`, `command Pip`.
- **Drawing your own maps**: in the editor of a world or an adventure, a place or a planned fight can have its map (one character per square, drawn as you type), with the squares each side starts on and what the place is known by. Without one, the game draws it.
- **Reactions in fights** (SRD): on the sheet of each member of the party, the "Reactions in fights" section says when they take one: automatic, never, **ask me** (the fight stops and you decide), or only from so much damage, so high a spell or so few Hit Points left. In the console: `reaction shield ask`, `reaction shield 50`, `reaction Mira opportunity-attack never`.
- **Isekai**: when you create a character, you choose which world they come from: this one, or ours, with its knowledge but none of its objects. From ours, they are **reincarnated** (born again here, with a family), **transported** (as they were, in a place you choose) or **summoned** (you say by whom and why; meant for a dedicated campaign, playable anywhere). At the start of the game, the AI writes the records of their family or summoner (also for a hero of this world): they stay in the world, in your glossary, for the whole campaign. In LIH99, a hero from our world has bonus points: the "Character Reset" panel, under their sheet, spreads them again whenever you like outside a fight.
- **Fights in formation** (option, LIH99 only): JRPG-style fights — two rows of three on each side, a reserve that waits for a free place, everyone in turn, and you choose the action of every member of the party (or leave a companion to their tactics). The two sides face each other with their portraits (every monster has its picture); below, the menus: Attack, Skills, Magic, Items, Equipment (another weapon, shield or accessory, once a turn), Tactics. Choose an action, then its target on the portraits.
- **Correctable memory** (option): the « GM's memory » panel lists what the GM remembers of the game (facts, notes, summaries); correct what is wrong or forget it, and the GM takes your correction as the truth. In the console: `/memory`.
- **Story events** (option, on in the open worlds): people met in town, during a quest or in the dungeon — someone wounded, a call for help — and what comes of it later. A hero alone meets them more often at first: they may become your first companion. Your first proposal settles the event; you may always refuse.
- **Threats and reputation** (option): the world's factions pursue their goals whether you act or not — time passing and your failures bring them closer, and the GM shows what you can see of it —, and your reputation with each faction changes how its members receive you.
- **Session zero** (same options): the tone (dark, heroic, light), the pace (fights, exploration, dialogue), your lines (subjects that never appear) and veils (off screen only), the lethality (the rules' death, or captured, left for dead, story mode where the hero never dies) and the difficulty of fights (easier or harder: fewer or more foes). You can change them during the game.
- **Map**: the "Map" button at the top of the game (or the journal's Map tab, `/map` in the CLI) shows the places your character knows. Choose one, choose a pace, then **"Set out"**: the GM tells the departure, the engine counts the hours and what happens on the way (`/travel` in the CLI). A world you create with your model comes with its map.
- **X card** (option): a ✖ button (or `/x`) has the GM rewrite its last narration without what bothered you, and that subject does not come back. **Another telling** (🔁 or `/another`): the GM tells its last narration again, differently, the facts unchanged. **Iron mode** (option, final): no undo and no other telling.
- **Resuming a game**: Soroto opens on the game you played last; the others are on the Games page. With several rule systems, the one chosen at the top of the page is kept, and Soroto opens on its last game; "Previously…" sums up what happened. After a look at another page, the Games tab brings you back to the game you were playing ("← Games" goes to the list).
- If the model fails (server stopped, timeout), **the game does not change**: the message says what to do, then send your action again.

## 7. Keeping games, updates, reporting a problem

- **A game in a file**: on the Games page, ⬇ saves a game to a file; "Go on with a game saved to a file" takes it back, here or in another Soroto (the web page included).
- **Updates**: the web page is always the latest. Soroto and the bridge look for a new version once a day on GitHub (it can be turned off in their window) and offer the download. Your data stays where it is.
- **A problem, a GM mistake, a fight too hard, a wrong translation**: under the game, **Export a diagnostic** makes a zip (versions, models without addresses nor keys, the game, the logs): open it, check it, then attach it to a [new issue](https://github.com/Danakh/RPGStoryMaker/issues/new/choose). Nothing is ever sent automatically. In the web page, attach the game saved to a file (⬇) instead.

## 8. Playing on a Soroto server (the bridge)

A Soroto server runs no model: you lend it yours through the **Soroto bridge** (`soroto-bridge-<version>-<platform>.zip` on the releases, or from the server's LLM page).

1. Sign in to the site (invitation link from the administrator).
2. Run the bridge (a single folder, nothing to install; same SmartScreen and Gatekeeper steps as above).
3. In the bridge: server address, e-mail, password, "Sign in".
4. "Detect" finds Claude Code, Codex, LM Studio and Ollama; add the model, then "Test": the form says what to do if something is missing. Its "context" field takes the model's context (0 = found on LM Studio).
5. The site's **LLM** page: choose the GM's model (and, if you wish, a lighter one for summaries). Keep the bridge open while you play (it hides in the notification area).

## From the command line

The `rpg` CLI (from the sources, .NET 10 SDK) plays without server or bridge, with the same models:

```powershell
dotnet run --project src/Rpg.Cli -- character list
dotnet run --project src/Rpg.Cli -- play new Mira --companions Thorin --campaign willow-vale-chronicles --preset claude-code --model sonnet --timeout 600
dotnet run --project src/Rpg.Cli -- play new Thorin --companions auto --campaign willow-vale-chronicles --preset lmstudio --model gemma-4-12b --context 32768
dotnet run --project src/Rpg.Cli -- play continue mira
```

`/help` in a game lists the commands (`/sheet`, `/party`, `/glossary`, `/equip`…). `--quality low|medium` sets what the engine asks of the GM: `low` (default with LM Studio, Ollama and OpenAI-compatible servers) keeps the prompt short for a local model, `medium` (default with Claude Code, the Anthropic API and Codex) adds reminders and a check of the planned checks. `--context <tokens>` gives the model's context when the server does not tell it. On the server: `Game:Quality` in `appsettings.json` (default `medium`).

---

<a id="francais"></a>
## Français

Soroto est un jeu de rôle en solo : un modèle d'IA tient le rôle de maître du jeu (MJ), un moteur de règles (SRD 5.2.1, compatible 5E) arbitre les dés, les points de vie, les objets et les combats. Ce guide mène de zéro à une première partie : ouvrir la page, brancher un modèle, jouer.

### 1. Ma machine → quoi choisir

Soroto se joue **dans votre navigateur** : ouvrez **[la page de Soroto](https://www.ratzngodz.fr/soroto/)**, rien à installer, vos parties restent dans votre navigateur. Son maître du jeu est le modèle que vous branchez dans la page **LLM** :

| Votre situation | Le modèle à brancher | Qualité du MJ |
|---|---|---|
| Un abonnement **Claude** | **Claude Code**, par le **pont Soroto** (section 2) | Le meilleur mesuré (banc 3,4–3,5 / 5) |
| Un abonnement **ChatGPT** | **Codex**, par le **pont Soroto** | Bon |
| Une carte graphique de **16 Go** ou plus et **32 Go de mémoire vive** | **LM Studio** : **Qwen4 35B A3B** (quantification UD-IQ3_XXS d'unsloth, voir plus bas), 32k de contexte | Le meilleur modèle libre mesuré (3,0 / 5), ≈ 20 s par réponse, gratuit, hors ligne |
| Une carte graphique de **16 Go** ou plus | **Ollama** ou **LM Studio** : **Muse Glimmer 30B** ou **Gemma 4 26B**, 32k de contexte | Correct (2,7–2,9 / 5), gratuit, hors ligne |
| Une carte graphique de **10 à 16 Go** | **Ollama** ou **LM Studio** : **Gemma 4 12B**, 32k de contexte | Correct (2,6 / 5), plus de réponses corrigées |
| Ni carte graphique ni abonnement | Une clé d'API **OpenRouter** (modèles gratuits, quelques appels par jour) | Selon le modèle |
| Quelqu'un fait tourner un **serveur Soroto** pour vous | Le **pont Soroto**, connecté à ce serveur (section 8) | Selon votre modèle |

**Vos parties** restent dans ce navigateur, sur cet appareil : effacer les données du site les supprime, et le navigateur peut le faire de lui-même quand le disque est plein (ou, avec Safari, après une semaine sans visite), sauf s'il a accepté de les garder (page **Parties**). Gardez dans un fichier celles qui comptent (**⬇** dans la liste) ; la même page les reprend, sur un autre appareil aussi. Si un message dit que vos dernières actions ne sont pas sauvegardées, faites-le avant de fermer la page.

Vous préférez une application sur votre ordinateur ? **Soroto** existe aussi pour Windows, Linux et macOS (section 3) : parties dans un dossier, modèles trouvés tout seuls.

### 2. Brancher votre modèle (la page de Soroto)

Dans la page, **LLM** → **« Brancher votre modèle »**. La page appelle le modèle elle-même : rien ne passe par un serveur Soroto, et vos réglages et vos clés restent dans votre navigateur.

- **OpenRouter** : créez une clé sur [openrouter.ai/keys](https://openrouter.ai/keys), choisissez « OpenRouter », collez la clé, saisissez un identifiant de modèle (finissant par `:free` pour les modèles gratuits), « Enregistrer et tester ».
- **Ollama** : `ollama pull <tag>` (par exemple `gemma4:12b`), puis lancez Ollama pour qu'il accepte la page et garde 32k de contexte : `OLLAMA_ORIGINS=*` et `OLLAMA_CONTEXT_LENGTH=32768` (sous Windows, en variables d'environnement utilisateur, puis relancez Ollama). Choisissez « Ollama », saisissez le tag, « Enregistrer et tester ».
- **LM Studio** : téléchargez le modèle, chargez-le avec **32k de contexte**, et dans l'onglet « Developer » démarrez le serveur et cochez **« Enable CORS »**. Choisissez « LM Studio », saisissez l'identifiant du modèle, « Enregistrer et tester ».
  - **Qwen4 35B A3B** : cherchez `unsloth/Qwen4-35B-A3B-GGUF` et prenez la quantification **UD-IQ3_XXS** (29 Go ; la Q4 du catalogue, 36 Go, ne tient pas avec 32 Go de mémoire vive). Il lui faut le moteur llama.cpp 2.86 ou plus (réglages « Runtime » de LM Studio). Chargez-le avec 32k de contexte, les experts d'environ 12 des 41 couches sur le processeur (« Number of layers for which to force MoE weights onto CPU »), le décodage spéculatif coupé et, si c'est proposé, la réflexion coupée ; son identifiant est alors `qwen4-35b-a3b`.
  - *Facultatif, si la mémoire vive manque* : au fil d'une longue partie, le moteur de LM Studio garde jusqu'à 8 Go de prompts passés en mémoire vive (avec Qwen4 : d'environ 7 Go au chargement à 15 Go). Pour plafonner ce cache à 3 Go, sans perte de vitesse mesurée, donnez la valeur `3072` à la variable d'environnement `LLAMA_ARG_CACHE_RAM` (Windows, PowerShell : `[Environment]::SetEnvironmentVariable('LLAMA_ARG_CACHE_RAM', '3072', 'User')`), puis quittez complètement LM Studio (icône de la zone de notification comprise) et relancez-le. Cela vaut pour tous les modèles que charge LM Studio.
- **Claude Code, Codex, l'API Anthropic** — une page web ne peut pas les lancer, le **pont Soroto** les prête à la page :
  1. Téléchargez `soroto-bridge-<version>-<plateforme>.zip` sur la [dernière version](https://github.com/Danakh/RPGStoryMaker/releases/latest), décompressez-le et lancez `soroto-bridge` (mêmes étapes SmartScreen et Gatekeeper qu'à la section 3).
  2. Installez votre modèle et connectez-vous : Claude Code ([claude.com/claude-code](https://claude.com/claude-code), puis `claude` une fois dans un terminal), ou Codex (`npm install -g @openai/codex`, puis `codex login`).
  3. Dans le pont, « Détecter » puis « Tester ». Sa section **« Page web Soroto »** montre une clé : « Copier la clé ».
  4. Dans la page, **LLM** → « Le pont Soroto » : collez la clé, « Connecter ». Si le navigateur demande l'accès aux appareils de votre réseau local, acceptez : c'est le pont (`http://localhost:5056`, sur cet ordinateur seulement). Gardez le pont ouvert pendant la partie.

Choisissez ensuite le modèle de chaque rôle (« Maître du jeu », et si vous voulez un plus léger pour « Résumés ») en haut de la page LLM. Si un modèle ne répond pas, sa ligne dit quoi vérifier (la clé, le CORS, le serveur démarré).

**Portraits (facultatif, première version).** Un serveur d'images peut dessiner le portrait de votre héros (pendant la création du personnage, ou dans la colonne de la partie) et ceux des PNJ (onglet PNJ du journal). Le modèle auteur écrit la consigne de l'image, le serveur d'images la dessine. Vos portraits restent dans votre navigateur (ou, avec le Soroto téléchargé, sur votre ordinateur), à part de vos parties. Dans **LLM** → **« Assistant : modèle d'image (portraits) »**, qui explique aussi l'installation pas à pas (sa partie « Installer un serveur d'images sur cet ordinateur », avec les fichiers à télécharger, les recettes à copier et la commande qui lance le serveur) ; le modèle choisi s'affiche sous **« Modèles d'IA »** :
- **AUTOMATIC1111, Forge ou SD.Next** : lancez la web UI avec `--api --cors-allow-origins=*`, choisissez « Stable Diffusion web UI », « Enregistrer et tester ».
- **stable-diffusion.cpp** (conseillé ; sa version Vulkan marche avec les cartes AMD, Intel et NVIDIA) : téléchargez `sd-…-bin-win-vulkan-x64.zip` dans ses [versions](https://github.com/leejet/stable-diffusion.cpp/releases). Mettez les fichiers d'un ou plusieurs modèles dans son dossier `models` et leur **recette** dans `models/recipes` (l'assistant donne les deux pour Z-Image Turbo, DreamShaper XL Lightning et FLUX.1 schnell). Lancez-le avec `sd-server --model-dir models --listen-port 1235 --cors-origins <l'adresse de la page>` (LM Studio prend déjà le port 1234). Choisissez « stable-diffusion.cpp » : les modèles du serveur s'affichent dans une liste, chacun avec ses étapes et ses réglages ; choisissez-en un. Avec une carte de 16 Go, un portrait prend 6 à 15 secondes une fois le modèle chargé ; le premier après un changement de modèle attend son chargement, 30 à 90 secondes. Z-Image Turbo suit le mieux la description (défenses, oreilles), DreamShaper est le plus rapide mais dessine plus volontiers des humains.
- **OpenAI** : votre clé d'API et le modèle `gpt-image-1`. Chaque portrait est payant.

Avec une seule carte graphique, laissez cochée **« Libérer la carte graphique pendant l'image »**. Votre modèle de LM Studio ou d'Ollama est alors déchargé le temps du dessin, puis rechargé avec le même contexte. La partie attend pendant ce temps : comptez une à deux minutes par portrait.

**Les portraits du contenu.** Les mondes, campagnes et aventures livrés avec Soroto ont un portrait pour chacun de leurs personnages nommés : rien à installer, on les voit dans la bibliothèque, dans le journal une fois la personne connue, et dans les combats. Pour **vos propres** mondes, campagnes et aventures, un cadre **« Portraits des personnages »** apparaît dès l'enregistrement, puis à tout moment en bas de l'éditeur du contenu (**Bibliothèque** → votre contenu → **Éditer**). Avec un modèle d'image, dessinez d'un coup tous ceux qui manquent, ou décrivez un personnage et redessinez-le ; sans modèle, choisissez vos propres images. Les parties déjà commencées les montrent aussi.

Le même modèle d'image peut illustrer les histoires de la page **Outils** (onglet **Récits**) : réglez **Images** (0 par défaut, 6 au plus) avant d'écrire. Une fois l'histoire écrite, les images sont dessinées une à une et placées dans le texte ; les flèches sous une image la déplacent, × la retire. Les personnages d'une partie gardent l'apparence des portraits que vous avez fait dessiner (cheveux, vêtements ; pas exactement le même visage). **Illustrer** fait de même pour une histoire déjà écrite.

**Créer une campagne ouverte.** Dans la **Bibliothèque**, « Campagne ouverte, étape par étape » construit une campagne dans le monde de votre choix : une ville où vivre, des quêtes à choisir, des factions qui avancent sans vous et un grand but au loin. Pour chacune des sept étapes, choisissez une idée du modèle auteur, laissez-le faire, ou écrivez-la vous-même dans un formulaire. Ce que le modèle écrit reste caché, puisque c’est vous qui allez y jouer. Le brouillon est gardé d’une séance à l’autre.

**Essayer un combat.** La page **Outils**, onglet **Combat**, joue un combat hors de toute partie, sans modèle d'IA. Reprenez le groupe d'une de vos parties, ajoutez des personnages de la bibliothèque, choisissez des monstres du glossaire et leur nombre, puis « Lancer le combat ». Avec le SRD, le combat est sur une grille (ou ordinaire) ; avec LIH99, il est en formation JRPG. Les combattants sont des copies : vos parties et vos personnages ne changent pas.

#### Sur un téléphone

La page s'adapte au téléphone : pendant une partie, des onglets en haut (Récit, Combat, Fiche, Journal) et votre texte en bas. Le modèle doit être joignable depuis le téléphone : une clé **OpenRouter** convient ; un modèle qui tourne sur votre ordinateur, non (la page n'appelle que des adresses `https://` et l'appareil où elle tourne).

Pour avoir Soroto comme une application, avec son icône et tout l'écran : sur Android, le menu du navigateur → « Installer l'application » ou « Ajouter à l'écran d'accueil » ; sur iPhone, le bouton de partage de Safari → « Sur l'écran d'accueil » ; sur ordinateur, l'icône d'installation dans la barre d'adresse de Chrome ou d'Edge. Une fois ouverte avec le réseau, elle s'ouvre aussi sans, pour relire vos parties ou essayer un combat. **Sur iPhone, l'application ne voit pas les parties de Safari** : enregistrez-les d'abord dans un fichier (**⬇** dans la liste) et rouvrez-les dans l'application.

### 3. Ou : Soroto sur votre ordinateur

1. Sur la [dernière version](https://github.com/Danakh/RPGStoryMaker/releases/latest), téléchargez `soroto-<version>-<plateforme>.zip` : `win-x64` (Windows), `linux-x64` (Linux), `osx-arm64` (Mac Apple silicon), `osx-x64` (Mac Intel).
2. Décompressez-le où vous voulez et lancez `soroto` (`soroto.exe` sous Windows). Rien à installer : c'est un seul dossier.
   - **Windows** : les paquets ne sont pas encore signés, SmartScreen peut afficher « Windows a protégé votre ordinateur » : **Informations complémentaires → Exécuter quand même**.
   - **macOS** : Gatekeeper bloque les téléchargements non signés ; une fois, dans un terminal, dans le dossier décompressé : `xattr -dr com.apple.quarantine .` puis `./soroto`.
   - **Linux** : `./soroto` ; l'icône de notification dépend du bureau (GNOME demande l'extension AppIndicator).
3. Votre navigateur s'ouvre sur Soroto (une adresse comme `http://127.0.0.1:5055`). Soroto reste dans la zone de notification : sa fenêtre liste vos modèles, lance Soroto avec votre session si vous le voulez, et signale une nouvelle version. Fermer le navigateur ne l'arrête pas : **Quitter** depuis l'icône.
4. Page **LLM** → **« Assistant : quel modèle choisir ? »** : il lit votre carte graphique, recommande les modèles ci-dessus et ajoute celui que vous choisissez (Claude Code, Codex, OpenRouter, LM Studio, Ollama : pas de CORS à autoriser, pas de pont). La fenêtre de Soroto (« Modèles ») ajoute, modifie et teste aussi les modèles ; « Détecter » trouve Claude Code, Codex, LM Studio et Ollama.
5. Pour les images avec **stable-diffusion.cpp** (voir « Portraits » plus haut), ne lancez pas le serveur vous-même : dans la fenêtre de Soroto, rubrique **« Images »**, choisissez son dossier (celui qui contient `sd-server` ou `bin`, et `models`). Soroto lance le serveur à chaque démarrage, l'arrête quand vous quittez, et choisit un premier modèle (changez-le dans la page LLM). Le modèle se charge au premier dessin, pas au démarrage de Soroto : il prendrait la carte graphique au maître du jeu.

Vos parties, personnages et réglages restent sur votre ordinateur : `%APPDATA%\Soroto\local` sous Windows, `~/.config/Soroto/local` sous Linux et macOS.

Soroto tient le prompt du MJ dans le contexte du modèle (il lit celui de LM Studio ; pour Ollama, indiquez-le dans les réglages du modèle) : quand il ne tient pas, le moins utile est laissé de côté d'abord. Si le serveur coupe quand même le prompt, un avertissement le dit : chargez le modèle avec un contexte plus grand.

### 4. Un personnage

Page **Parties** → « Créer un personnage » : espèce, classe, historique, caractéristiques, équipement, une question à la fois, avec la fiche en aperçu. Des suggestions sont proposées là où elles aident (un nom, où placer les valeurs, les compétences et les sorts de la classe) : gardez-les ou changez-les. Le « ? » à côté d’un choix explique à quoi il sert. Quatre personnages **prétirés** sont prêts à jouer : Thorin (Guerrier), Elora (Magicienne), Pip (Roublard), Mira (Clerc).

### 5. La première partie

Page **Parties** → « Nouvelle partie » :

- **Campagne** « Chroniques du Val des Saules » : cinq aventures du niveau 1 au niveau 5. C'est la partie conseillée pour commencer.
  Ou le **monde ouvert** « La Guilde de Hautcairn » (niveaux 1 à 5) : entre deux aventures, vous vivez à Hautcairn (boutiques, auberge, rumeurs), puis vous choisissez une quête au tableau de la Guilde des aventuriers ou descendez un niveau de plus dans le donjon du Sous-Cairn — dites-le au MJ, ou utilisez les boutons « En ville, partir pour ». Quatre compagnons attendent en ville (à la guilde, au marché et à l'auberge) : jusqu'à trois peuvent vous rejoindre. Le tableau suit la force de votre groupe : seul, on vous propose des quêtes plus faciles. Le val ne vous attend pas : votre renom grandit avec vos actes, certains devoirs vous sont imposés, et quelque chose remue sous la colline. L'onglet « Monde » du journal montre où vous en êtes.
- **Un compagnon** est conseillé : les combats de la campagne sont écrits pour un personnage et un compagnon (seul, ils deviennent très durs dès le niveau 2). Cochez un autre de vos personnages (un prétiré convient : Thorin, ou Korga avec un guerrier).
- Ou une aventure seule, un monde à explorer librement, ou rien : le MJ improvise.

### 6. Jouer

- **Écrivez ce que fait votre personnage**, à la première personne : « Je demande à Berthe ce qui est arrivé à son fils. » Plusieurs actions dans une phrase sont traitées dans l'ordre.
- **Les idées** du MJ (boutons sous la saisie) envoient une action en un clic ; ce que le MJ a laissé pour plus tard y figure aussi.
- **Les jets** : quand le MJ demande un test, le moteur lance les dés après votre confirmation, puis le MJ raconte la suite.
- **Les combats** se jouent au tour par tour avec les boutons de la rencontre (attaque, sorts, déplacement…) ; le MJ raconte les moments décisifs.
- **La fiche** (onglet par membre du groupe) : équiper, utiliser une potion, allumer une torche ; les choix de niveau apparaissent quand le personnage en gagne un.
- Encadré **Moteur** : annuler la dernière réponse du MJ, ou faire avancer une scène qui s'éternise.
- **Un but à vous** : en partie libre, entre deux quêtes, « 🎯 Me fixer un but » (« retrouver mon frère »), ou dites-le simplement au MJ. On vous montre ce que sera la quête, avec ce qu'elle suppose de votre personnage : confirmez, corrigez en une phrase ou laissez tomber. Rien ne commence avant. Personne ne paie un tel but, mais il rapporte l'expérience d'une quête.
- **Outils de jeu solo** (désactivés par défaut, à cocher dans le formulaire de nouvelle partie ou dans le panneau « Outils de jeu solo » de la page de jeu) : l'oracle et les événements aléatoires (le moteur tire un imprévu que le MJ doit faire survenir, au début des scènes et sur les doubles de l'oracle). « Lancer les dés automatiquement » fait les jets demandés par le MJ sans attendre votre clic. La flèche à côté d'une option montre ce qu'elle fait.
- **L'oracle** (une fois activé : bouton 🔮 à côté de la saisie, ou une saisie qui commence par `?`) : une question fermée sur le monde (« Le garde est-il corrompu ? ») tranchée aux dés, avec la probabilité que vous choisissez (`?+` probable, `?-` improbable…) ou, avec l'option « Probabilité estimée par le MJ », laissée au MJ (un simple `?` ; `?=` pour un pile ou face), parfois nuancée (« oui, mais… ») ou accompagnée d'un événement aléatoire ; le MJ doit raconter avec cette réponse, qui devient un fait du monde.
- **Points de sauvegarde et branches** (option) : nommez un point avant un choix risqué, puis repartez-en dans une nouvelle partie (une branche) — l'originale reste telle quelle. En console : `/point <nom>`, `/points`, `/branche [n] <titre>`.
- **Combat tactique sur carte** (option, SRD seulement) : des combats joués comme un jeu de figurines, sur une carte quadrillée que le modèle auteur dessine d’après la description du lieu, une fois par lieu (un appel de plus ; à défaut, le moteur en tire une). Vous jouez le tour de chaque membre du groupe et des créatures qu’il invoque : cliquez une case pour y aller (les cases orange laissent un ennemi vous frapper au passage et demandent confirmation), un pion pour voir ce que vous pouvez lui faire. Un sort de zone (Boule de feu, un souffle) se vise sur une case : la carte montre ce qu’il couvre et nomme ceux qui sont pris, vos alliés compris — cliquez alors pour lancer ; au doigt, touchez une fois pour voir, une seconde pour confirmer. « Confier à sa tactique » laisse un compagnon jouer seul jusqu’à ce que vous le repreniez. Les portes s’ouvrent et se ferment (gratuitement, une fois par tour), une porte verrouillée s’enfonce, le brouillard cache, les toiles brûlent, et une poussée peut envoyer un ennemi dans un trou. Qui vole peut prendre de la hauteur, hors de portée des épées, et tombe si on l’abat en plein vol. En console : `aller e5`, `ouvrir e5`, `lancer boule de feu e5`, `confier Pip`, `reprendre Pip`.
- **Dessiner ses cartes** : dans l’éditeur d’un monde ou d’une aventure, un lieu ou un combat prévu peut avoir sa carte (un caractère par case, dessinée à mesure que vous tapez), avec les cases de départ de chaque camp et ce qu’on nomme dans le lieu. Sans carte, le jeu la dessine.
- **Réactions en combat** (SRD) : sur la fiche de chaque membre du groupe, la section « Réactions en combat » dit quand la prendre : automatique, jamais, **me demander** (le combat s’arrête et vous décidez), ou seulement à partir de tant de dégâts, d’un sort de tel niveau ou quand il reste peu de points de vie. En console : `réaction bouclier demander`, `réaction bouclier 50`, `réaction Mira opportunity-attack jamais`.
- **Combats en formation** (option, LIH99 seulement) : des combats façon JRPG — deux rangées de trois dans chaque camp, une réserve qui attend qu'une place se libère, chacun à son tour, et vous choisissez l'action de chaque membre du groupe (ou laissez un compagnon suivre sa tactique). Les deux camps se font face avec leurs portraits (chaque monstre a son image) ; en dessous, les menus : Attaquer, Compétences, Magie, Objets, Équipement (une autre arme, un bouclier ou un accessoire, une fois par tour), Tactique. Choisissez une action, puis sa cible sur les portraits.
- **Isekai** : à la création d’un personnage, vous choisissez de quel monde il vient : celui-ci, ou le nôtre, dont il a les connaissances mais aucun objet. Venu du nôtre, il est **réincarné** (né de nouveau ici, avec une famille), **transfuge** (tel qu’il était, dans un lieu que vous choisissez) ou **invoqué** (vous dites par qui et pourquoi ; prévu pour une campagne dédiée, jouable partout). Au début de la partie, l’IA écrit les fiches de sa famille ou de qui l’a invoqué (aussi pour un héros de ce monde) : elles restent dans le monde, et dans votre glossaire, toute la campagne. Dans LIH99, un héros venu du nôtre a des points bonus : le panneau « Réinitialisation du personnage », sous sa fiche, les répartit à nouveau quand vous voulez, hors combat.
- **Mémoire corrigeable** (option) : le panneau « Mémoire du MJ » montre ce que le MJ retient de la partie (faits, notes, résumés) ; corrigez ce qui est faux ou faites-le oublier, et le MJ tient votre correction pour vraie. En console : `/memoire`.
- **Événements scénarisés** (option, active dans les mondes ouverts) : des gens rencontrés en ville, pendant une quête ou au donjon — un blessé, un appel à l’aide — et ce qui en découle plus tard. Un héros seul en rencontre plus souvent à ses débuts : ils peuvent devenir votre premier compagnon. La première proposition dénoue l’événement ; vous pouvez toujours refuser.
- **Menaces et réputation** (option) : les factions du monde poursuivent leurs buts que vous agissiez ou non — le temps qui passe et vos échecs les en rapprochent, et le MJ vous en montre ce que vous pouvez voir —, et votre réputation auprès de chacune change l'accueil de ses membres.
- **Session zéro** (mêmes options) : le ton (sombre, héroïque, léger), le rythme (combats, exploration, dialogues), vos lignes (sujets qui n'apparaissent jamais) et voiles (hors champ seulement), la létalité (la mort des règles, ou capturé, laissé pour mort, mode histoire où le héros ne meurt jamais) et la difficulté des combats (plus faciles ou plus difficiles : moins ou plus d'adversaires). Vous pouvez les changer en cours de partie.
- **Carte** : le bouton « Carte » en haut de la partie (ou l'onglet Carte du journal, `/carte` en ligne de commande) montre les lieux que votre personnage connaît. Choisissez un lieu, une allure, puis **« Partir »** : le MJ raconte le départ, le moteur compte les heures et ce qui arrive en route (`/voyager` en ligne de commande). Un monde créé avec votre modèle vient avec sa carte.
- **Carte X** (option) : un bouton ✖ (ou `/x`) fait réécrire au MJ sa dernière narration sans ce qui vous a gêné, et ce sujet ne revient plus. **Autre narration** (🔁 ou `/autre`) : le MJ raconte de nouveau sa dernière narration, autrement, sans changer les faits. **Mode fer** (option, définitif) : ni annulation ni autre narration.
- **Reprendre une partie** : Soroto s'ouvre sur la dernière partie jouée ; les autres sont sur la page Parties. Avec plusieurs systèmes de règles, celui choisi en haut de la page est gardé, et Soroto s'ouvre sur sa dernière partie ; « Précédemment… » résume ce qui s'est passé. Après un détour par une autre page, l'onglet Parties vous ramène à la partie en cours (« ← Parties » mène à la liste).
- Si le modèle échoue (serveur arrêté, délai dépassé), **la partie ne change pas** : le message dit quoi faire, puis renvoyez votre action.

### 7. Garder ses parties, mises à jour, signaler un problème

- **Une partie dans un fichier** : sur la page Parties, ⬇ enregistre une partie dans un fichier ; « Reprendre une partie enregistrée dans un fichier » la reprend, ici ou dans un autre Soroto (la page web comprise).
- **Mises à jour** : la page web est toujours la dernière version. Soroto et le pont cherchent une nouvelle version une fois par jour sur GitHub (désactivable dans leur fenêtre) et proposent le téléchargement. Vos données restent où elles sont.
- **Un problème, une erreur du MJ, un combat trop dur, une traduction fausse** : sous la partie, **Exporter un diagnostic** produit un zip (versions, modèles sans adresse ni clé, la partie, les journaux) : ouvrez-le, vérifiez-le, puis joignez-le à un [nouveau ticket](https://github.com/Danakh/RPGStoryMaker/issues/new/choose). Rien n'est jamais envoyé automatiquement. Dans la page web, joignez plutôt la partie enregistrée dans un fichier (⬇).

### 8. Jouer sur un serveur Soroto (le pont)

Un serveur Soroto ne fait tourner aucun modèle : vous lui prêtez le vôtre par le **pont Soroto** (`soroto-bridge-<version>-<plateforme>.zip` dans les versions publiées, ou depuis la page LLM du serveur).

1. Connectez-vous au site (lien d'invitation reçu de l'administrateur).
2. Lancez le pont (un seul dossier, rien à installer ; mêmes étapes SmartScreen et Gatekeeper que plus haut).
3. Dans le pont : adresse du serveur, e-mail, mot de passe, « Se connecter ».
4. « Détecter » trouve Claude Code, Codex, LM Studio et Ollama ; ajoutez le modèle, puis « Tester » : le formulaire dit quoi faire si quelque chose manque. Son champ « contexte » prend le contexte du modèle (0 = lu sur LM Studio).
5. Page **LLM** du site : choisissez le modèle du MJ (et, si vous voulez, un modèle plus léger pour les résumés). Gardez le pont ouvert pendant la partie (il se range dans la zone de notification).

### En ligne de commande

Le CLI `rpg` (depuis les sources, SDK .NET 10) joue sans serveur ni pont, avec les mêmes modèles (voir les commandes plus haut, avec `--lang fr`). `/aide` dans une partie liste les commandes (`/fiche`, `/groupe`, `/glossaire`, `/équiper`…). `--quality low|medium` règle ce que le moteur demande au MJ : `low` (défaut avec LM Studio, Ollama et les serveurs compatibles OpenAI) garde le prompt court pour un modèle local, `medium` (défaut avec Claude Code, l'API Anthropic et Codex) ajoute des rappels et un contrôle des tests prévus. `--context <tokens>` donne le contexte du modèle quand le serveur ne le dit pas. Sur le serveur : `Game:Quality` dans `appsettings.json` (défaut `medium`).
