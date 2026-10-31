# RPG Solo

Jeu de rôle solo dans le navigateur, compatible 5E (règles du System Reference Document 5.2.1), en français et en anglais. Un modèle de langage (local ou en ligne) tient le rôle de maître du jeu ; un moteur de règles se charge des jets, du combat et de la progression.

*Solo roleplaying game in the browser, 5E compatible, in French and English.*

> En développement — voir [la feuille de route](docs/ROADMAP.md).

## Démarrer

Prérequis : SDK .NET 10, et un serveur LLM compatible OpenAI (par exemple [Ollama](https://ollama.com) ou [LM Studio](https://lmstudio.ai)).

```powershell
dotnet run --project src/Rpg.Server              # puis ouvrir http://localhost:5000 (sélecteur FR/EN en haut à droite)
dotnet run --project src/Rpg.Cli -- --help       # client en ligne de commande (--lang en pour l'anglais)
dotnet test Rpg.slnx
```

## Licence du contenu / Content license

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.
