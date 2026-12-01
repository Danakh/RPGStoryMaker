# ORACLE — Open Roleplaying AI, Campaign & Lore Engine

Jeu de rôle solo dans le navigateur, en français et en anglais, prévu pour plusieurs systèmes de règles. Système disponible : SRD 5.2.1 (compatible 5E), voir [systems/Srd521](systems/Srd521/README.md) et [docs/RULE_SYSTEMS.md](docs/RULE_SYSTEMS.md). Un modèle de langage (local ou en ligne) tient le rôle de maître du jeu ; un moteur de règles se charge des jets, du combat et de la progression.

*Solo roleplaying game in the browser, in French and English, designed for several rule systems (currently SRD 5.2.1, 5E compatible).*

> En développement — voir [la feuille de route](docs/ROADMAP.md). Pour ouvrir un serveur à des joueurs à distance (comptes, pont ORACLE, ORACLE Server) : [guide de déploiement](docs/DEPLOYMENT.md).

## Essayer / Try it

- **Dans le navigateur, sans rien installer** : la [démo en ligne](https://danakh.github.io/RPGStoryMaker/) fait tourner le moteur dans la page, avec un maître du jeu sans IA qui suit une courte aventure écrite pour elle (« La lanterne des feux follets »). Les parties restent dans votre navigateur. / *In the browser, nothing to install: the [online demo](https://danakh.github.io/RPGStoryMaker/) runs the engine in the page, with a game master without AI that follows a short adventure written for it ("The Wisp Lantern"). Games stay in your browser.*
- **Chez soi, avec son propre modèle** : téléchargez `oracle` pour votre système dans les [Releases](https://github.com/Danakh/RPGStoryMaker/releases/latest), dézippez et lancez-le : le navigateur s’ouvre, sans compte ni serveur à monter ; il détecte LM Studio, Ollama, Claude Code et Codex. / *At home, with your own model: download `oracle` for your system from the [Releases](https://github.com/Danakh/RPGStoryMaker/releases/latest), unzip and run it: the browser opens, no account nor server to set up; it detects LM Studio, Ollama, Claude Code and Codex.*

## Démarrer (développement)

Prérequis : SDK .NET 10, et un serveur LLM compatible OpenAI (par exemple [Ollama](https://ollama.com) ou [LM Studio](https://lmstudio.ai/download)).

```powershell
dotnet run --project src/Rpg.Server -- db migrate               # une fois : base des comptes (src/Rpg.Server/data/oracle.db)
dotnet run --project src/Rpg.Server -- invite moi@example.com --BaseUrl http://localhost:5000   # lien pour choisir son mot de passe
dotnet run --project src/Rpg.Server              # puis ouvrir http://localhost:5000 (sélecteur FR/EN en haut à droite)
dotnet run --project src/Rpg.Cli -- --help       # client en ligne de commande (--lang en pour l'anglais)
dotnet test Rpg.slnx
```

## Licence / License

ORACLE est distribué sous la [PolyForm Noncommercial License 1.0.0](LICENSE) : utilisation, modification et redistribution libres et gratuites à des fins non commerciales, à condition de transmettre cette licence avec toute copie. Toute exploitation commerciale est interdite (y compris faire tourner un serveur ORACLE payant ou financé par la publicité). Ce n'est pas une licence « open source » au sens de l'OSI.

*ORACLE is licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE): free use, modification and redistribution for any noncommercial purpose, as long as this license is passed on with every copy. Commercial use is not permitted (including running a paid or ad-funded ORACLE server). This is not an OSI "open source" license.*

### Contenu des systèmes de règles / Rule system content

Le matériel issu d'un système de règles reste sous sa propre licence, qui prime sur la PolyForm pour ce matériel ; voir le dossier du système dans `systems/`. / Material taken from a rule system stays under its own license, which takes precedence over PolyForm for that material; see the system's folder under `systems/`.

#### SRD 5.2.1

Le texte et les règles du SRD 5.2.1 repris dans ce projet restent sous licence CC-BY-4.0 et peuvent être réutilisés selon ses termes, y compris commercialement ; seul le code et le contenu propres à ORACLE sont sous licence PolyForm Noncommercial. / The SRD 5.2.1 text and rules reproduced in this project remain under CC-BY-4.0 and may be reused under its terms, including commercially; only ORACLE's own code and content are under the PolyForm Noncommercial License.

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.
