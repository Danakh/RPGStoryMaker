@echo off
rem ============================================================================
rem  ORACLE bridge (oracle-bridge) - self-contained executables per platform
rem  Output: .\publish\bridge\<platform>\ (served for download by the server)
rem  Usage: publishBridge.bat [platform...]   (default: win-x64 linux-x64 osx-x64 osx-arm64)
rem ============================================================================
setlocal
set "ROOT=%~dp0"
set "TARGETS=%*"
if "%TARGETS%"=="" set "TARGETS=win-x64 linux-x64 osx-x64 osx-arm64"
for %%R in (%TARGETS%) do (
    echo.
    echo === oracle-bridge for %%R ===
    dotnet publish "%ROOT%src\Rpg.Bridge\Rpg.Bridge.csproj" -c Release -r %%R --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "%ROOT%publish\bridge\%%R" --nologo -v minimal
    if errorlevel 1 (
        echo [ERROR] Publishing for %%R failed.
        exit /b 1
    )
)
echo.
echo Done: %ROOT%publish\bridge
exit /b 0
