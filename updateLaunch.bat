@echo off
rem ============================================================================
rem  Soroto - update and launch Soroto Server (deployment machine)
rem    1. stops Soroto Server and the game server (their files are locked)
rem    2. git pull (fast-forward only)
rem    3. builds Soroto Server into .\publish\manager (its own folder: it cannot
rem       replace its executable while it runs)
rem    4. launches Soroto Server, which checks the database, publishes the game
rem       server when the sources changed (publish\server) and starts it
rem
rem  Kept between updates: .\saves (games, characters, player content) and
rem  .\publish\data (account database soroto.db, LLM and admin settings).
rem  Usage: updateLaunch.bat [port]   (sets Soroto Server's port; else its own)
rem ============================================================================
setlocal

set "ROOT=%~dp0"
set "MANAGER=%ROOT%publish\manager"
set "PORT=%~1"

cd /d "%ROOT%"

echo.
echo === Stopping Soroto Server and the game server ===
taskkill /IM soroto-server.exe /F >nul 2>&1
taskkill /IM Rpg.Server.exe /F >nul 2>&1 && timeout /t 2 /nobreak >nul

echo.
echo === git pull ===
git pull --ff-only
if errorlevel 1 (
    echo.
    echo [ERROR] git pull failed: local changes or diverging history. Nothing was rebuilt.
    goto :fail
)

echo.
echo === Build Soroto Server (Release) ===
dotnet publish src\Rpg.ServerManager\Rpg.ServerManager.csproj -c Release -o "%MANAGER%" --nologo -v minimal
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. Soroto Server was not started.
    goto :fail
)

echo.
echo === Starting Soroto Server ===
if "%PORT%"=="" (
    start "" "%MANAGER%\soroto-server.exe"
) else (
    start "" "%MANAGER%\soroto-server.exe" --port %PORT%
)
exit /b 0

:fail
pause
exit /b 1
