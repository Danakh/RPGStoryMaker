# ORACLE — Open Roleplaying AI, Campaign & Lore Engine

Jeu de rôle solo dans le navigateur, en français et en anglais, prévu pour plusieurs systèmes de règles. Système disponible : SRD 5.2.1 (compatible 5E), voir [systems/Srd521](systems/Srd521/README.md) et [docs/RULE_SYSTEMS.md](docs/RULE_SYSTEMS.md). Un modèle de langage (local ou en ligne) tient le rôle de maître du jeu ; un moteur de règles se charge des jets, du combat et de la progression.

*Solo roleplaying game in the browser, in French and English, designed for several rule systems (currently SRD 5.2.1, 5E compatible).*

> En développement — voir [la feuille de route](docs/ROADMAP.md). Pour ouvrir un serveur à des joueurs à distance (comptes, pont ORACLE, ORACLE Server) : [guide de déploiement](docs/DEPLOYMENT.md).

## Démarrer

Prérequis : SDK .NET 10, et un serveur LLM compatible OpenAI (par exemple [Ollama](https://ollama.com) ou [LM Studio](https://lmstudio.ai/download)).

```powershell
dotnet run --project src/Rpg.Server -- db migrate               # une fois : base des comptes (src/Rpg.Server/data/oracle.db)
dotnet run --project src/Rpg.Server -- invite moi@example.com --BaseUrl http://localhost:5000   # lien pour choisir son mot de passe
dotnet run --project src/Rpg.Server              # puis ouvrir http://localhost:5000 (sélecteur FR/EN en haut à droite)
dotnet run --project src/Rpg.Cli -- --help       # client en ligne de commande (--lang en pour l'anglais)
dotnet test Rpg.slnx
```

## Licence du contenu / Content license

Chaque système de règles a sa propre licence ; voir son dossier dans `systems/`. / Each rule system has its own license; see its folder under `systems/`.

### SRD 5.2.1

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.
