# Deploying a Soroto server

This guide installs a Soroto server open to remote players, on a Windows machine. It relies on two applications:

- **Soroto Server** (`soroto-server`), on the server's machine: database, accounts, Server Test Model, publishing and running the game server (`Rpg.Server`).
- **The Soroto bridge** (`soroto-bridge`), at each player's: it lends the server the AI models of their machine (LM Studio, Ollama, Claude Code, Codex, Anthropic API, OpenAI…).

Decisions and architecture: [SERVER.md](SERVER.md).

## Requirements

- Windows 10 or 11 (Soroto Server has only been tried on Windows).
- [.NET 10 SDK](https://dotnet.microsoft.com/download) and [git](https://git-scm.com), in the `PATH`.
- Optional: [LM Studio](https://lmstudio.ai/download), to offer **Server Test Model** (the model loaded in LM Studio, shared by every player). It is the only model that runs on the server.
- A port open to the Internet (7019 by default): Windows firewall rule and, behind a router, port forwarding.

## First installation

1. Clone the repository, for example into `C:\Soroto`:
   ```
   git clone https://github.com/Danakh/RPGStoryMaker.git C:\Soroto
   ```
2. Build Soroto Server into `publish\manager` (its own folder: it cannot replace its executable while it runs) and open it (`--port 7019` optionally sets the port for good):
   ```
   cd C:\Soroto
   dotnet publish src\Rpg.ServerManager\Rpg.ServerManager.csproj -c Release -o publish\manager
   publish\manager\soroto-server.exe --port 7019
   ```
3. In Soroto Server, **Database** tab: click "Create the database". It is created in `publish\data\soroto.db`; the location can be changed in the Settings tab. Soroto Server then publishes the game server (`publish\server`) and starts it.
4. **Settings** tab:
   - set the **public address**, the one players use, for example `http://soroto.example.com:7019`. It is used for invitation links;
   - create the **firewall rule** with the provided button (administrator rights) or the command shown;
   - tick "Start Soroto Server when the session opens" if the machine must restart on its own.
5. **Accounts** tab: invite yourself (e-mail only), copy the `…/invite#…` link, open it and choose your password. Do the same for each player and send them their link (single use, 7 days).
6. Publish the bridge for the players: **Settings** tab, "Soroto bridge" section, "Publish the bridge" button (or `publishBridge.bat`). The self-contained executables go into `publish\bridge\<platform>` (Windows, Linux, macOS Intel and Apple). The site's **Tools** page offers them for download right away, without a restart. The option "Publish the bridge again when an update arrives" is ticked by default: Soroto Server then rebuilds the bridge at opening after each new commit, once the server has started.

### Saves from before accounts

Games and characters made with the `rpg` command line in the same saves folder belong to no account. To give them to one, in the Accounts tab, select the account then click "Attach the older saves".

## Player side

1. The site's **Tools** page: download the bridge for your system and run it (a single file, nothing to install).
2. In the bridge: server address, e-mail, password, then "Sign in". "Remember me" keeps the credentials encrypted on the machine.
3. Add a model: "Detect" finds Claude Code, Codex (OpenAI, with a ChatGPT subscription: `npm install -g @openai/codex` then `codex login`), LM Studio and Ollama. Then click "Test"; the form says what to do if something is missing.
4. On the Tools page, choose the model of the GM, of the summaries and of the author. Keep the bridge open (it hides in the notification area) while you play.

## HTTPS

Two options:

- **Certificate on the server.** Get a `.pfx` certificate, for example with [win-acme](https://www.win-acme.com) (Let's Encrypt). Then, in the Settings tab, set the HTTPS port (443 or 7443), the path of the `.pfx` and its password, which is stored encrypted. HTTP then redirects to HTTPS, and HSTS is sent.
- **Reverse proxy** (IIS, Caddy, nginx) that handles HTTPS itself and forwards to the server's HTTP port. Leave the HTTPS port at 0 and enter the proxy's address in "Reverse proxy addresses". Only that proxy is trusted for the clients' real address. Caddy example:
  ```
  soroto.example.com {
      reverse_proxy 127.0.0.1:7019
  }
  ```

Set the public address to `https://…` so that invitation links use HTTPS. The bridge accepts both.

## Updates

1. Quit Soroto Server ("Quit" in the tray menu): it stops the game server, whose files would otherwise be locked.
2. Update the repository and rebuild Soroto Server, then open it again:
   ```
   cd C:\Soroto
   git pull --ff-only
   dotnet publish src\Rpg.ServerManager\Rpg.ServerManager.csproj -c Release -o publish\manager
   publish\manager\soroto-server.exe
   ```

Soroto Server then sees the new commit. It makes a **dated full backup** (database and players' saves), publishes the server again and restarts it. If the database has pending migrations, the Database tab offers to apply them, with a dated copy of the database first.

## Backups and restore

- **Database** tab, "Full backups" section. Each archive (`backups\soroto-backup-YYYY-MM-DD-HHMMSS-<reason>.zip`, next to the database) holds a consistent copy of the database and of the `saves` folder (its `saves.db` database copied the same way).
- A backup is made before each update; the last 10 are kept. The "Back up now" button adds one on demand.
- "Restore the chosen backup…" stops the server, first backs up the current state (`before-restore`), replaces the database and the `saves` folder, then starts the server again.
- Copy the `backups` folder to another disk from time to time.

## Day-to-day operation

- **Activity tab**:
  - open game pages, connected bridges (account, machine, number of models) and model calls in progress;
  - latest errors (unreachable models, unexpected errors);
  - **trace of the model calls** (prompts and raw answers, in memory only). Turn it on only for a diagnosis: the prompts contain the players' games.
- **Log**: shown in the Server tab and written to `publish\data\logs\server-YYYY-MM-DD.log`. It holds sign-ins (web and bridge, refusals with their reason), created accounts, bridges connected or disconnected, errors and publications. No game content nor password.
- **Limits**:
  - quotas per account (games, characters, content), set in the Settings tab;
  - rate: 10 sign-ins per minute per address, 30 turns per minute and 20 content generations per hour per account. These values can be changed in the `Limits` section of `publish\server\appsettings.json` (file replaced at each publication) or on the server's command line.
- **Accounts**:
  - deactivation (immediate end of the sessions and bridge tokens);
  - revocation of bridge tokens;
  - deletion at the player's request (account, games, characters, content).
- **Server Test Model**: on or off for everyone, LM Studio URL, optional model. Taken into account without a restart.

## Troubleshooting

| Problem | What to do |
|---|---|
| The server does not start: "The Soroto database does not exist / is not up to date" | Database tab: create the database, or apply the updates |
| Players cannot reach the site | Firewall rule (Settings tab), router port forwarding, public address |
| "No AI model is available for your account" | The player starts their bridge and adds a model to it, or the administrator turns on Server Test Model with a model loaded in LM Studio |
| The bridge says "This bridge is too old for this server" | Publish the bridge again ("Publish the bridge" in the Settings tab, or `publishBridge.bat`); the player downloads the new version |
| 429 "Too many requests" | Rate limits, see "Day-to-day operation" |
| Publication fails | Log of the Server tab (output of `dotnet publish`); check the .NET 10 SDK |

## For development

The server also runs without Soroto Server:

```powershell
dotnet run --project src/Rpg.Server -- db migrate
dotnet run --project src/Rpg.Server -- invite me@example.com --BaseUrl http://localhost:5000
dotnet run --project src/Rpg.Server
```

The CLI (`rpg`) goes through neither accounts nor the bridge: it keeps every provider local.

## Releasing Soroto

A release lives in two places:

- **GitHub**, from the tag `v1.2.3`: `.github/workflows/release.yml` runs the tests and builds `soroto` and `soroto-bridge` for `win-x64`, `linux-x64`, `osx-x64` and `osx-arm64` (self-contained, unsigned zips, `soroto-<version>-<platform>.zip`) into a **GitHub Release**, the only place the packages are; the update notice of `soroto` and `soroto-bridge` reads the latest one once a day. `.github/workflows/pages.yml` publishes the page on **GitHub Pages** (https://danakh.github.io/RPGStoryMaker/) with the same version. A tag with a dash (`v1.3.0-beta`) is a pre-release.
- **Soroto's site**, https://www.ratzngodz.fr/soroto/, an OVH web hosting of 100 MB: the page alone (about 30 MB), uploaded over SFTP by `deploy/deploy-ovh.ps1` (base address set to the folder, `.htaccess` for the HTTP → HTTPS redirection, deep links and the precompressed files). Its "Download" link (`appsettings.json` of `Rpg.Web.Demo`, `Downloads`) goes to the latest GitHub Release. After the upload, the script deletes the files of the folder that the upload does not have (older fingerprinted files): the hosting has no room for them.

Both pages show their version at the top right.

```powershell
git tag v0.2.0; git push origin v0.2.0      # GitHub: tests, packages, GitHub Release, GitHub Pages
.\deploy\deploy-ovh.ps1 -Version 0.2.0      # the site (without -Version: the latest git tag)
.\deploy\deploy-ovh.ps1 -SkipBuild          # upload again what was built (publish\ovh)
```

Setup of the site, once: copy `deploy/secret.ini.example` to `deploy/secret.ini` (ignored by git) and fill in the FTP login from the OVH Control Panel (Hosting > FTP - SSH). The first upload pins the server's SSH key in `secret.ini`. It needs Git for Windows (its `curl` has SFTP). If every upload fails with `curl: (79) Error in the SSH layer` while listing works, the hosting refuses writes: check its disk space and state in the OVH Control Panel.
