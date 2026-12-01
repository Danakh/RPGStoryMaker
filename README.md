# Soroto — Solo Roleplaying Toolkit

Solo roleplaying game in the browser, designed for several rule systems. Available system: SRD 5.2.1 (5E compatible), see [systems/Srd521](systems/Srd521/README.md) and [docs/RULE_SYSTEMS.md](docs/RULE_SYSTEMS.md). A language model (local or online) plays the game master; a rules engine handles the rolls, combat and progression.

The game is in English, with a full French translation available as an option (FR/EN switch at the top right of the interface, `--lang fr` on the command line). *Le jeu est aussi entièrement disponible en français.*

> In development — see [the roadmap](docs/ROADMAP.md). To open a server to remote players (accounts, Soroto bridge, Soroto Server): [deployment guide](docs/DEPLOYMENT.md). For players: [getting started](docs/GETTING_STARTED.md).

## Try it

- **In the browser, nothing to install**: the [online demo](https://danakh.github.io/RPGStoryMaker/) runs the engine in the page, with a game master without AI that follows a short adventure written for it ("The Wisp Lantern"). Games stay in your browser.
- **At home, with your own model**: download `soroto` for your system from the [Releases](https://github.com/Danakh/RPGStoryMaker/releases/latest), unzip and run it: the browser opens, no account nor server to set up; it detects LM Studio, Ollama, Claude Code and Codex.

## Getting started (development)

Requirements: .NET 10 SDK, and an OpenAI-compatible LLM server (for example [Ollama](https://ollama.com) or [LM Studio](https://lmstudio.ai/download)).

```powershell
dotnet run --project src/Rpg.Server -- db migrate               # once: account database (src/Rpg.Server/data/soroto.db)
dotnet run --project src/Rpg.Server -- invite me@example.com --BaseUrl http://localhost:5000   # link to choose a password
dotnet run --project src/Rpg.Server              # then open http://localhost:5000 (EN/FR switch at the top right)
dotnet run --project src/Rpg.Cli -- --help       # command-line client (--lang fr for French)
dotnet test Rpg.slnx
```

## License

Soroto is licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE): free use, modification and redistribution for any noncommercial purpose, as long as this license is passed on with every copy. Commercial use is not permitted (including running a paid or ad-funded Soroto server). This is not an OSI "open source" license.

### Rule system content

Material taken from a rule system stays under its own license, which takes precedence over PolyForm for that material; see the system's folder under `systems/`.

#### SRD 5.2.1

The SRD 5.2.1 text and rules reproduced in this project remain under CC-BY-4.0 and may be reused under its terms, including commercially; only Soroto's own code and content are under the PolyForm Noncommercial License.

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.
