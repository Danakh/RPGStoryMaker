# Rpg.Bridge — soroto-bridge

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code.

- `src/Rpg.Bridge`: `soroto-bridge` (WinExe): `BridgeClient` (token exchange, hub connection with endless reconnection, `Hello`, answers `Complete` with `LlmProviderFactory` providers, `UpdateModules` after testing each module), `BridgeSettings` (`%APPDATA%\Soroto\bridge\bridge.json`), `MainWindow`, `ModuleWindow`, tray icon. Published by `publishBridge.bat` (single-file, self-contained) into `publish/bridge/<rid>`. Tests: `tests/Rpg.Bridge.Tests` (real client against `WebApplicationFactory<global::Program>`)
- Update notice: `App` creates an `UpdateCheck` (`update.json` of the bridge folder, `Program.Repository`) checked at start-up, shown in `MainWindow` through `Rpg.Desktop.UpdateNotice`; the "too old for this server" message gives the releases page. Module contexts: `BridgeModuleDto.ContextTokens` = the module's setting, else what its provider found on the last test (LM Studio).
