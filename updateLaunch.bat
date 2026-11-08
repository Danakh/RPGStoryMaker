@echo off
rem ============================================================================
rem  ORACLE - update and launch ORACLE Server (deployment machine)
rem    1. stops ORACLE Server and the game server (their files are locked)
rem    2. git pull (fast-forward only)
rem    3. builds ORACLE Server into .\publish\manager (its own folder: it cannot
rem       replace its executable while it runs)
rem    4. launches ORACLE Server, which checks the database, publishes the game
rem       server when the sources changed (publish\server) and starts it
rem
rem  Kept between updates: .\saves (games, characters, player content) and
rem  .\publish\data (account database oracle.db, LLM and admin settings).
rem  Usage: updateLaunch.bat [port]   (sets ORACLE Server's port; else its own)
rem ============================================================================
setlocal

set "ROOT=%~dp0"
set "MANAGER=%ROOT%publish\manager"
set "PORT=%~1"

cd /d "%ROOT%"

echo.
echo === Stopping ORACLE Server and the game server ===
taskkill /IM oracle-server.exe /F >nul 2>&1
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
echo === Build ORACLE Server (Release) ===
dotnet publish src\Rpg.ServerManager\Rpg.ServerManager.csproj -c Release -o "%MANAGER%" --nologo -v minimal
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. ORACLE Server was not started.
    goto :fail
)

echo.
echo === Starting ORACLE Server ===
if "%PORT%"=="" (
    start "" "%MANAGER%\oracle-server.exe"
) else (
    start "" "%MANAGER%\oracle-server.exe" --port %PORT%
)
exit /b 0

:fail
pause
exit /b 1
