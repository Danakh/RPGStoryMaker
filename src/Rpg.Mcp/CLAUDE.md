# Rpg.Mcp — MCP servers

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code.

- `src/Rpg.Mcp`: MCP servers (official `ModelContextProtocol` SDK). Content creation: `ContentTools` (`content_guide`, `list_content`, `get_content`, `validate_content`, `save_content` — player content only, no deletion) over `ContentAuthoring`/`SettingLibrary`; `ContentMcpServer.RunStdioAsync` (`rpg mcp`; nothing else may write to stdout) / `RunAsync(streams)`. Game world, read-only: `WorldTools` (`list_known`, `lookup_npc`, `lookup_location`, `find_route`, `search_facts`, and the past story behind the hierarchical memory: `search_story`, `read_chapter`; answers in the game's language, the save read on every call) / `WorldMcpServer` (`rpg mcp world <game>`). Tests: `tests/Rpg.Mcp.Tests`, JSON-RPC lines over pipes

