# Rpg.Desktop — shared Avalonia components

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code.

- `src/Rpg.Desktop`: Shared Avalonia 11 components of the desktop apps (UI in C#, no AXAML; windows rebuild their content and must call `ControlReuse.DetachFields(this)` first — a control kept in a field cannot have two parents —, `ErrorLog.Install` = unexpected UI errors to `errors.log` instead of a crash, fatal ones (other threads, `ErrorLog.Run` around `Main`) written there before it; `TrayMinimize` = minimized → hidden in the tray, the hiding posted after the minimize message; headless window tests in `tests/Rpg.Desktop.Tests`): `DesktopLanguage`, `ModelConfigView` (form: type first, name following type + model until edited, LM Studio types list its chat models with their loaded state through `ServerTestModelProvider.ChatModelsAsync` as soon as shown; "Test" through `Rpg.AI.LlmDiagnostics`)

- `src/Rpg.AI.Configuration` (no user interface; shared by the bridge, ORACLE Server and the local mode of the server): `SecretProtector` (DPAPI / AES key file), `JsonFile<T>`, `ModelSettings` (preset, URL/command, model, encrypted key → `LlmProviderOptions`), `ModelDetection`
