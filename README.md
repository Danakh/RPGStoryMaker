# RPG Solo

Jeu de rôle solo dans le navigateur, sur les règles du System Reference Document 5.2. Un modèle de langage (local ou en ligne) tient le rôle de maître du jeu ; un moteur de règles se charge des jets, du combat et de la progression.

> En développement — voir [la feuille de route](docs/ROADMAP.md).

## Démarrer

Prérequis : SDK .NET 10, et un serveur LLM compatible OpenAI (par exemple [Ollama](https://ollama.com) ou [LM Studio](https://lmstudio.ai)).

```powershell
dotnet run --project src/Rpg.Server        # puis ouvrir http://localhost:5000
dotnet run --project src/Rpg.Cli -- --help # client en ligne de commande
dotnet test Rpg.slnx
```

## Licence du contenu

Ce projet utilise le System Reference Document 5.2 (« SRD 5.2 ») de Wizards of the Coast LLC, disponible sur https://www.dndbeyond.com/srd. Le SRD 5.2 est placé sous licence Creative Commons Attribution 4.0 International, disponible sur https://creativecommons.org/licenses/by/4.0/legalcode.
