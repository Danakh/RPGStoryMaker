# Rpg.Bridge — oracle-bridge

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code.

- `src/Rpg.Bridge`: `oracle-bridge` (WinExe): `BridgeClient` (token exchange, hub connection with endless reconnection, `Hello`, answers `Complete` with `LlmProviderFactory` providers, `UpdateModules` after testing each module), `BridgeSettings` (`%APPDATA%\ORACLE\bridge\bridge.json`), `MainWindow`, `ModuleWindow`, tray icon. Published by `publishBridge.bat` (single-file, self-contained) into `publish/bridge/<rid>`. Tests: `tests/Rpg.Bridge.Tests` (real client against `WebApplicationFactory<global::Program>`)

