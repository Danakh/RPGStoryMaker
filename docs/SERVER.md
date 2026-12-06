# Public server, accounts and Soroto bridge

A Soroto server reachable remotely, where each player has an account and brings their own model through the **Soroto bridge** (`soroto-bridge`), a small application installed on their machine. On the server side, the **Soroto Server** application (`soroto-server`) manages the database, the accounts, Server Test Model, publishing and running the server.

The CLI is not concerned: it keeps every provider local (LM Studio, Ollama, Claude Code, Anthropic…), without an account.

**Deferred**: since 2026-12-06, Soroto is played without an account (the page, the downloaded Soroto, the CLI). This server keeps working, but its development (accounts, Server Test Model, Soroto Server) waits for milestone 7 of the [roadmap](ROADMAP.md).

Setup: [DEPLOYMENT.md](DEPLOYMENT.md). Done in phases S0 to S8 on 2026-11-08 (details in the git history of `docs/SERVER_ROADMAP.md`); what remains is in [ROADMAP.md](ROADMAP.md), milestone 3.

## Decisions (validated on 2026-11-08)

1. **No model runs on the server, except "Server Test Model"** (the model loaded in the LM Studio of the server's machine, `ServerTestModelProvider`). The server never runs `claude` anymore, never calls a URL given by a user and never stores a user's API key. The `OpenAiCompatible`, `Anthropic` and `ClaudeCode` providers stay in `Rpg.AI`, but only the CLI and the bridge use them.
2. **The bridge connects to the server, never the reverse.** The bridge opens an outgoing SignalR connection to the `/hubs/bridge` hub, and the server sends it the model calls (SignalR client results). This avoids port forwarding at the player's, CORS, local network access from an HTTPS page and a tab to keep open. The browser relays nothing.
3. **Windowed applications in Avalonia** (Windows, macOS and Linux with the same C# code): the bridge at the player's and Soroto Server on the server's machine. They share a component library (`Rpg.Desktop`), notably the configuration of a model.
4. **The bridge declares modules.** A module is a usable model, configured in the bridge: Claude Code, Codex (ChatGPT subscription), LM Studio, Ollama, llama.cpp, Anthropic API, OpenAI-compatible (OpenAI, OpenRouter…). The web page only offers **Server Test Model** (if loaded) and **the modules declared by the account's bridge**. The player picks a module for each role (GM, summaries, author).
5. **All model configuration and its instructions live in the bridge.** This includes presets, detection (Claude Code installed? LM Studio running? model loaded?), the connection test and the per-server troubleshooting steps (the `Steps` of `LlmStatus`). **API keys and local URLs stay on the player's machine**: they never go through the server.
6. **Bridge sign-in**: the player types their e-mail and password, which the bridge exchanges for a revocable **bridge token**. A **"Remember me"** option keeps the e-mail and password **encrypted on the player's machine** (DPAPI on Windows, the system keychain elsewhere; nothing is sent anywhere but to the server when signing in). On the next start, the bridge reconnects by itself with the token, or with the remembered credentials if the token was revoked or expired. Without the option, only the token is kept for the session.
7. **Accounts created only by the administrator, by invitation.** The administrator types only the player's e-mail. An invitation (single-use link with an expiry date) is created, and the player chooses their own password by opening the link. The account's identifier is the e-mail. There is no open sign-up. Accounts are deleted by hand by the administrator, at the player's request; deletion from the web page will come later.
8. **Player accounts in a SQLite database** (EF Core, a single file next to the server, shared by `Rpg.Server` and Soroto Server). The player's games, characters and content belong to each account. Saves are in another SQLite database, `saves.db` in the saves folder (`Rpg.Storage`, one space per account and system), backed up with it.
9. **The server is hardened.** Every API with no use left is removed (not just hidden), every remaining API requires an account and only touches that account's data, and administration (accounts, database, Server Test Model) goes through Soroto Server, on the server's machine.


## Architecture

```
Browser (Rpg.Web) ──cookie──▶ Rpg.Server ◀──bridge token── soroto-bridge (player's machine)
                                │  /api/*  (account required)        │ modules: Claude Code, LM Studio,
                                │  /hubs/game  (account required)    │ Ollama, Anthropic, OpenAI-compatible…
                                │  /hubs/bridge ◀── outgoing connection of the bridge
                                │  BridgeProvider : ILlmProvider ──▶ call sent to the account's bridge
                                │  ServerTestModelProvider ──▶ server's local LM Studio (only server model)
                                │
git pull + dotnet publish ─▶ soroto-server (same machine) ──publishes / starts / stops──┘
         └──────────────── SQLite: accounts, invitations, bridge tokens, module choices, server settings
```

- **`src/Rpg.Server.Data`** (EF Core SQLite): database model, migrations, account and invitation services. Used by `Rpg.Server` and Soroto Server.
- **`src/Rpg.Desktop`** (Avalonia, generic): localization of the windows (`Rpg.Localization`), local encrypted storage, configuration component of a model (preset, URL, model, key, detection, test, troubleshooting steps) shared by the bridge and Soroto Server.
- **`src/Rpg.Bridge`** (`soroto-bridge` application, generic: references no rule system): window, local configuration of the modules, SignalR client, running the calls with the providers of `Rpg.AI`. Published as a self-contained executable, downloadable from the web page.
- **`src/Rpg.ServerManager`** (`soroto-server` application): database, accounts, Server Test Model, publishing and running the server. Built into `publish\manager` after a `git pull` ([DEPLOYMENT.md](DEPLOYMENT.md)). References no rule system: it starts `Rpg.Server`, which ships them.
- **Bridge protocol** (DTOs in `Rpg.Contracts`, versioned): `BridgeHello` (protocol version, bridge version, modules), `BridgeModule` (id, name, kind, model, capabilities: streaming, JSON schema, state), `BridgeCall` (call id, module, serialized `LlmRequest`), complete answer or streaming fragments with the call id, error (`LlmFailure` + message). An incompatible version is refused with a clear message ("update the bridge").
- **`BridgeProvider : ILlmProvider`** (server): calls the account's bridge connection for the chosen module. Streaming comes back through a hub method, then is relayed to the player by `GameHub`. Bridge absent → `LlmException` (`Unreachable`) with a message pointing to the bridge; disconnection in the middle of a turn → turn cancelled, save intact (the usual behavior of a model failure).
- **Models per account** (`IAccountModels.For(account)` → `IModelSet` of `Rpg.AI`, one provider per role): a game's models are those of the owning account (bridge module per role, or Server Test Model). `LlmSettingsStore` is gone from the server: the configuration of Server Test Model is in the database, written by Soroto Server.


## Risks

| Risk | Mitigation |
|---|---|
| The prompt (adventure secrets included) goes through the player's machine | Accepted: it is their game. The bridge shows nothing, `ClaudeCodeProvider` keeps no trace |
| Remembered credentials stolen from the player's machine | Encrypted by the system for the user's Windows session (DPAPI); option off by default; tokens revocable in Soroto Server |
| Invitation link intercepted | Single use, short expiry, code stored hashed, can be resent, which cancels the old one |
| Bridge closed or machine asleep in the middle of a turn | Turn cancelled, save intact, "bridge disconnected" banner; automatic reconnection of the bridge |
| An account runs Server Test Model continuously | Rate limiting and quotas per account (S7); Server Test Model can be disabled in Soroto Server |
| Bridge and server versions out of sync | Protocol version announced, minimum bridge version published by the server |
| Corrupted database or failed migration | Dated copy before each migration and each update, integrity check when Soroto Server opens |
| Every player's data exposed by a forgotten route | Test that walks every route (S7) and isolation tests between accounts (S2) |
