@echo off
rem ============================================================================
rem  ORACLE - update and launch the web server (deployment machine)
rem    1. git pull (fast-forward only)
rem    2. dotnet publish of the server + Blazor client (Release) into .\publish
rem    3. runs the server on http://0.0.0.0:%PORT% (all network interfaces)
rem
rem  Kept between updates: .\saves (games, characters, player content) and
rem  .\publish\data (account database oracle.db, LLM settings incl. API keys,
rem  admin settings).
rem  Usage: updateLaunch.bat [port]   (default 7019)
rem ============================================================================
setlocal

set "ROOT=%~dp0"
set "PUBLISH=%ROOT%publish"
set "SAVES=%ROOT%saves"
set "PORT=%~1"
if "%PORT%"=="" set "PORT=7019"

cd /d "%ROOT%"

echo.
echo === Stopping a previous ORACLE server (its files are locked while it runs) ===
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
echo === Build + publish (Release) ===
dotnet publish src\Rpg.Server\Rpg.Server.csproj -c Release -o "%PUBLISH%" --nologo -v minimal
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. The server was not started.
    goto :fail
)

echo.
echo === Account database (created on the first run, then migrated) ===
rem Until ORACLE Server exists (S5): the server refuses to start on a missing or outdated database.
"%PUBLISH%\Rpg.Server.exe" db migrate --contentRoot "%PUBLISH%"
if errorlevel 1 (
    echo.
    echo [ERROR] The account database could not be created or updated. The server was not started.
    goto :fail
)
echo     Invite a player:  "%PUBLISH%\Rpg.Server.exe" invite player@example.com --BaseUrl http://^<address^>:%PORT% --contentRoot "%PUBLISH%"
echo     List accounts:    "%PUBLISH%\Rpg.Server.exe" accounts --contentRoot "%PUBLISH%" --Saves "%SAVES%"
echo     Older saves:      "%PUBLISH%\Rpg.Server.exe" attach-saves you@example.com --contentRoot "%PUBLISH%" --Saves "%SAVES%"

echo.
echo === Starting ORACLE on port %PORT% (Ctrl+C to stop) ===
echo     Local:   http://localhost:%PORT%
echo     Network: http://^<this machine's address^>:%PORT%
echo     Saves:   %SAVES%
echo.

rem Production environment whatever the machine's settings (another app may set ASPNETCORE_ENVIRONMENT).
set "ASPNETCORE_ENVIRONMENT=Production"
rem The content root (data\ folder) is the publish folder; saves stay at the repository root.
cd /d "%PUBLISH%"
Rpg.Server.exe --urls "http://0.0.0.0:%PORT%" --Saves "%SAVES%"
set "EXITCODE=%ERRORLEVEL%"
cd /d "%ROOT%"
echo.
echo Server stopped (exit code %EXITCODE%).
pause
exit /b %EXITCODE%

:fail
pause
exit /b 1
