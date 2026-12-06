<#
.SYNOPSIS
    Publishes Soroto in the browser (Rpg.Web.Demo) and uploads it to an OVH web hosting over SFTP; with -Version, also
    the packages of a release (soroto and soroto-bridge for each platform) into its downloads/ folder.

.DESCRIPTION
    1. dotnet publish of src/Rpg.Web.Demo into publish/ovh (static files only, no server needed).
    2. Sets the page's base address (<base href>) to the folder it is served from, and writes an .htaccess
       (deep links -> index.html, .wasm/.dat types, precompressed .br/.gz files served as such).
    3. Uploads everything with curl (one connection, folders created as needed). OVH web hostings refuse FTPS
       (AUTH TLS: "500 This security scheme is not implemented"), hence SFTP (port 22) with Git for Windows' curl;
       the server's SSH key is read and pinned in secret.ini (hostkey) at the first upload.

    Credentials come from deploy/secret.ini, next to this script (ignored by git; copy secret.ini.example):

        [ftp]
        server   = ftp.clusterXXX.hosting.ovh.net
        user     = mylogin
        password = mypassword
        dir      = www/soroto      ; folder from the FTP login's home (www = the site's root)
        base     = /soroto/        ; optional: address of the folder on the site (default: dir without "www")
        protocol = sftp            ; optional: sftp (default), ftps, or ftp (password sent unencrypted)
        hostkey  = ...             ; written by the first SFTP upload: SHA256 of the server's RSA key

    Files left by an older version are not deleted (harmless: the page only loads the files it names).

    A release (-Version 1.2.3): runs the tests, publishes soroto (local Soroto) and soroto-bridge for win-x64, linux-x64,
    osx-x64 and osx-arm64 (self-contained, unsigned, built into publish/packages/<version>), zips each one with Unix
    permissions (the executable stays executable on Linux and macOS once unzipped), then uploads them with the page under
    downloads/: the zips, index.html (the list to download from) and latest.json ({ "version" }: what the
    applications' update notice reads, UpdateCheck). A version with a dash (1.3.0-beta) is a pre-release: it is
    uploaded and listed, but the update notice of a release never offers it before its release.

.PARAMETER Version
    Also builds and uploads the packages of this release (1.2.3, or 1.3.0-beta).

.PARAMETER SkipTests
    With -Version: does not run the tests first.

.PARAMETER SkipBuild
    Uploads publish/ovh as it is, without publishing again.

.EXAMPLE
    .\deploy\deploy-ovh.ps1
.EXAMPLE
    .\deploy\deploy-ovh.ps1 -SkipBuild
.EXAMPLE
    .\deploy\deploy-ovh.ps1 -Version 0.1.0
#>
param([switch]$SkipBuild, [string]$Version, [switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot   # repository root (this script is in deploy/)
$secretFile = Join-Path $PSScriptRoot 'secret.ini'
$outDir = Join-Path $root 'publish\ovh'
$site = Join-Path $outDir 'wwwroot'

# --- secret.ini -------------------------------------------------------------------------------------------------------
if (-not (Test-Path $secretFile)) {
    throw "secret.ini not found. Copy secret.ini.example to secret.ini and fill in your OVH FTP credentials."
}
$ini = @{}
foreach ($line in Get-Content $secretFile -Encoding UTF8) {
    $text = $line.Trim()
    if ($text -eq '' -or $text.StartsWith(';') -or $text.StartsWith('#') -or $text.StartsWith('[')) { continue }
    $eq = $text.IndexOf('=')
    if ($eq -lt 1) { continue }
    $value = $text.Substring($eq + 1).Trim()
    # Inline comment after the value (" ; ..."), except inside the password.
    $key = $text.Substring(0, $eq).Trim().ToLowerInvariant()
    if ($key -ne 'password') { $value = ($value -replace '\s+;.*$', '').Trim() }
    $ini[$key] = $value
}
foreach ($required in 'server', 'user', 'password') {
    if (-not $ini[$required]) { throw "secret.ini: '$required' is missing." }
}
$server = $ini['server'] -replace '^\w+://', '' -replace '/+$', ''
$protocol = if ($ini['protocol']) { $ini['protocol'].ToLowerInvariant() } else { 'sftp' }
if ($protocol -notin 'sftp', 'ftps', 'ftp') { throw "secret.ini: protocol must be sftp, ftps or ftp (not '$protocol')." }
$remoteDir = if ($ini['dir']) { $ini['dir'].Trim('/') } else { 'www/soroto' }
$base = $ini['base']
if (-not $base) {
    $base = '/' + (($remoteDir -replace '^www(/|$)', '').Trim('/'))
}
if (-not $base.StartsWith('/')) { $base = '/' + $base }
if (-not $base.EndsWith('/')) { $base += '/' }

if ($Version) {
    $Version = $Version.TrimStart('v')
    if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { throw "-Version: expected 1.2.3 or 1.3.0-beta (not '$Version')." }
}

# --- Publish ----------------------------------------------------------------------------------------------------------
if (-not $SkipBuild) {
    Write-Host "=== Publishing Rpg.Web.Demo into $outDir ===" -ForegroundColor Cyan
    if (Test-Path $outDir) { Remove-Item -Recurse -Force $outDir }
    $versionArgs = @()
    if ($Version) { $versionArgs += "-p:Version=$Version" }
    dotnet publish (Join-Path $root 'src\Rpg.Web.Demo\Rpg.Web.Demo.csproj') -c Release -o $outDir --nologo -v minimal @versionArgs
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
}
if (-not (Test-Path (Join-Path $site 'index.html'))) { throw "Nothing to upload: $site\index.html is missing (run without -SkipBuild)." }

# --- Packages of a release -------------------------------------------------------------------------------------------
# Writes a zip whose entries say "made on Unix" with their permissions: 755 for the executable, 644 for the rest. A zip made on
# Windows carries none, and unzip / the macOS Archive Utility would then leave the executable without its x bit.
function New-PackageZip([string]$folder, [string]$rootName, [string]$zipPath, [string]$executable, [bool]$unix) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -Path $folder -Recurse -File -Force) {
            $relative = $file.FullName.Substring($folder.Length).TrimStart('\').Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, "$rootName/$relative", [IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $zip.Dispose() }
    if (-not $unix) { return }
    # Central directory: "version made by" host byte = 3 (Unix), external attributes = file mode << 16.
    $bytes = [IO.File]::ReadAllBytes($zipPath)
    $end = -1
    for ($i = $bytes.Length - 22; $i -ge 0; $i--) {
        if ([BitConverter]::ToUInt32($bytes, $i) -eq 0x06054b50) { $end = $i; break }
    }
    if ($end -lt 0) { throw "$zipPath`: end of central directory not found." }
    $count = [BitConverter]::ToUInt16($bytes, $end + 10)
    $offset = [int][BitConverter]::ToUInt32($bytes, $end + 16)
    for ($n = 0; $n -lt $count; $n++) {
        if ([BitConverter]::ToUInt32($bytes, $offset) -ne 0x02014b50) { throw "$zipPath`: bad central directory entry." }
        $nameLength = [BitConverter]::ToUInt16($bytes, $offset + 28)
        $extraLength = [BitConverter]::ToUInt16($bytes, $offset + 30)
        $commentLength = [BitConverter]::ToUInt16($bytes, $offset + 32)
        $name = [Text.Encoding]::UTF8.GetString($bytes, $offset + 46, $nameLength)
        $mode = if ($name -eq "$rootName/$executable") { 0x81ED } else { 0x81A4 }   # 0100755 / 0100644
        $bytes[$offset + 5] = 3
        [Array]::Copy([BitConverter]::GetBytes([uint32]($mode * 0x10000)), 0, $bytes, $offset + 38, 4)
        $offset += 46 + $nameLength + $extraLength + $commentLength
    }
    [IO.File]::WriteAllBytes($zipPath, $bytes)
}

$downloads = Join-Path $site 'downloads'
if ($Version) {
    $packages = Join-Path $root "publish\packages\$Version"
    $apps = @(
        @{ Project = 'src\Rpg.Local\Rpg.Local.csproj'; Name = 'soroto' },
        @{ Project = 'src\Rpg.Bridge\Rpg.Bridge.csproj'; Name = 'soroto-bridge' })
    $rids = 'win-x64', 'linux-x64', 'osx-x64', 'osx-arm64'
    if (-not $SkipBuild) {
        if (-not $SkipTests) {
            Write-Host "=== Testing ===" -ForegroundColor Cyan
            dotnet test (Join-Path $root 'Rpg.slnx') -c Release --nologo -v minimal
            if ($LASTEXITCODE -ne 0) { throw 'Tests failed: no release.' }
        }
        if (Test-Path $packages) { Remove-Item -Recurse -Force $packages }
        New-Item -ItemType Directory -Force $packages | Out-Null
        foreach ($app in $apps) {
            foreach ($rid in $rids) {
                Write-Host "=== Publishing $($app.Name) $Version for $rid ===" -ForegroundColor Cyan
                # Each application in its own folder: applications share the libraries' binaries and must never be published together.
                $out = Join-Path $packages "build\$($app.Name)-$rid"
                dotnet publish (Join-Path $root $app.Project) -c Release -r $rid -p:DebugType=None "-p:Version=$Version" -o $out --nologo -v minimal
                if ($LASTEXITCODE -ne 0) { throw "dotnet publish of $($app.Name) for $rid failed." }
                Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'NOTICE.md') $out
                $executable = if ($rid -like 'win-*') { "$($app.Name).exe" } else { $app.Name }
                New-PackageZip $out $app.Name (Join-Path $packages "$($app.Name)-$Version-$rid.zip") $executable ($rid -notlike 'win-*')
            }
        }
        Remove-Item -Recurse -Force (Join-Path $packages 'build')
    }
    $zips = @(Get-ChildItem -Path $packages -Filter '*.zip' -File -ErrorAction SilentlyContinue)
    if ($zips.Count -ne $apps.Count * $rids.Count) { throw "Packages of $Version missing in $packages (run without -SkipBuild)." }
    if (Test-Path $downloads) { Remove-Item -Recurse -Force $downloads }
    New-Item -ItemType Directory -Force $downloads | Out-Null
    Copy-Item $zips.FullName $downloads

    # The list to download from (both languages), and what the update notice reads.
    $platforms = [ordered]@{ 'win-x64' = 'Windows'; 'linux-x64' = 'Linux'; 'osx-arm64' = 'macOS (Apple silicon)'; 'osx-x64' = 'macOS (Intel)' }
    $rows = foreach ($app in $apps) {
        $label = if ($app.Name -eq 'soroto') { 'Soroto' } else { 'Soroto bridge / pont Soroto' }
        $links = foreach ($rid in $platforms.Keys) {
            "<a href=`"$($app.Name)-$Version-$rid.zip`">$($platforms[$rid])</a>"
        }
        "<tr><th>$label</th><td>$($links -join ' &middot; ')</td></tr>"
    }
    $downloadsPage = @"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Soroto $Version - downloads</title>
<style>
body { font-family: system-ui, sans-serif; max-width: 46rem; margin: 2rem auto; padding: 0 1rem; line-height: 1.5; color: #222; background: #fff; }
table { border-collapse: collapse; width: 100%; } th, td { text-align: left; padding: .5rem; border-bottom: 1px solid #ddd; vertical-align: top; }
@media (prefers-color-scheme: dark) { body { color: #ddd; background: #181818; } a { color: #8ab4f8; } th, td { border-color: #444; } }
</style>
</head>
<body>
<h1>Soroto $Version</h1>
<p><a href="../">Play in your browser / Jouer dans le navigateur</a></p>
<table>
$($rows -join "`n")
</table>
<p>Unsigned: Windows SmartScreen and macOS Gatekeeper ask for a confirmation on the first launch (see the getting started guide).<br>
Non signé : SmartScreen (Windows) et Gatekeeper (macOS) demandent une confirmation au premier lancement (voir le guide de démarrage).</p>
</body>
</html>
"@
    [IO.File]::WriteAllText((Join-Path $downloads 'index.html'), ($downloadsPage -replace "`r`n", "`n"), (New-Object System.Text.UTF8Encoding($false)))
    # No "url": the applications then send the player to this downloads/ folder of the site they know.
    $latest = '{ "version": "' + $Version + '" }'
    [IO.File]::WriteAllText((Join-Path $downloads 'latest.json'), $latest + "`n", (New-Object System.Text.UTF8Encoding($false)))
}

# --- Base address and .htaccess ---------------------------------------------------------------------------------------
$utf8 = New-Object System.Text.UTF8Encoding($false)
$indexPath = Join-Path $site 'index.html'
$index = [IO.File]::ReadAllText($indexPath)
$index = [regex]::Replace($index, '<base href="[^"]*"\s*/?>', "<base href=`"$base`" />")
[IO.File]::WriteAllText($indexPath, $index, $utf8)
# The published index.html.br/.gz still hold the old base address: drop them (the page is small, Apache serves it as is).
Remove-Item -Force -ErrorAction SilentlyContinue "$indexPath.br", "$indexPath.gz"

$htaccess = @"
# Soroto in the browser (Blazor WebAssembly) - written by deploy-ovh.ps1
Options -Indexes

# Types of the WebAssembly files, and precompressed files (x.wasm.br = application/wasm, encoding br)
AddType application/wasm .wasm
AddType application/octet-stream .dat .blat
AddType text/javascript .js .mjs
AddType application/json .json
RemoveType .br .gz
AddEncoding br .br
AddEncoding gzip .gz

<IfModule mod_rewrite.c>
    RewriteEngine On
    RewriteBase $base

    # Serve the .br (else .gz) version published next to a file when the browser accepts it. Never for index.html: its
    # compressed copies from older uploads may still be on the server, with the wrong base address.
    RewriteCond %{REQUEST_FILENAME} !index\.html$
    RewriteCond %{REQUEST_URI} !\.(br|gz)$
    RewriteCond %{HTTP:Accept-Encoding} br
    RewriteCond %{REQUEST_FILENAME}.br -f
    RewriteRule ^(.+)$ `$1.br [L]

    RewriteCond %{REQUEST_FILENAME} !index\.html$
    RewriteCond %{REQUEST_URI} !\.(br|gz)$
    RewriteCond %{HTTP:Accept-Encoding} gzip
    RewriteCond %{REQUEST_FILENAME}.gz -f
    RewriteRule ^(.+)$ `$1.gz [L]

    # Deep links (play/srd-5.2.1/...): no such file -> the application, which routes them
    RewriteCond %{REQUEST_FILENAME} !-f
    RewriteCond %{REQUEST_FILENAME} !-d
    RewriteRule ^ index.html [L]
</IfModule>

<IfModule mod_headers.c>
    <FilesMatch "\.(br|gz)$">
        Header append Vary Accept-Encoding
    </FilesMatch>
    # The page must be fetched again to see a new version; the other files are fingerprinted
    <FilesMatch "^(index\.html|.*\.json)$">
        Header set Cache-Control "no-cache"
    </FilesMatch>
</IfModule>
"@
[IO.File]::WriteAllText((Join-Path $site '.htaccess'), ($htaccess -replace "`r`n", "`n"), $utf8)

# --- Upload -----------------------------------------------------------------------------------------------------------
function ConvertTo-CurlString([string]$s) { '"' + ($s -replace '\\', '\\' -replace '"', '\"') + '"' }

# Tools shipped with Git for Windows: its curl has SFTP (Windows' own curl.exe does not), its ssh-keyscan reads OVH's keys.
function Find-GitTool([string]$relative) {
    $roots = @()
    $git = Get-Command git.exe -ErrorAction SilentlyContinue
    if ($git) { $roots += Split-Path (Split-Path $git.Source -Parent) -Parent }
    $roots += Join-Path $env:ProgramFiles 'Git'
    foreach ($r in $roots) {
        $path = Join-Path $r $relative
        if (Test-Path $path) { return $path }
    }
    throw "$relative not found: install Git for Windows (https://git-scm.com), or set protocol = ftp in secret.ini."
}

$config = New-Object System.Text.StringBuilder
if ($protocol -eq 'sftp') {
    $curl = Find-GitTool 'mingw64\bin\curl.exe'
    if (-not ((& $curl -V) -match '^Protocols:.*\bsftp\b')) { throw "$curl does not support SFTP." }
    $hostKey = $ini['hostkey']
    if (-not $hostKey) {
        # First upload: read the server's RSA key (the one curl's libssh2 checks), pin it in secret.ini.
        $keyscan = Find-GitTool 'usr\bin\ssh-keyscan.exe'
        $keygen = Find-GitTool 'usr\bin\ssh-keygen.exe'
        # ssh-keyscan writes "# host:22 SSH-2.0-..." on stderr: with 'Stop', Windows PowerShell 5.1 would take it for an error.
        $ErrorActionPreference = 'Continue'
        $key = & $keyscan -t rsa -T 15 $server 2>$null | Where-Object { $_ -and -not "$_".StartsWith('#') } | Select-Object -First 1
        $ErrorActionPreference = 'Stop'
        if (-not $key) {
            throw "Could not read the SSH key of $server (port 22). If the port does not answer, OVH may have blocked this IP for a while after failed logins; else check that SFTP is enabled for this login (OVH Control Panel > Hosting > FTP - SSH)."
        }
        $keyFile = Join-Path ([IO.Path]::GetTempPath()) ("soroto-hostkey-" + [Guid]::NewGuid().ToString('N') + '.pub')
        try {
            [IO.File]::WriteAllText($keyFile, $key + "`n")
            $hostKey = ((& $keygen -l -E sha256 -f $keyFile) -split ' ')[1] -replace '^SHA256:', ''
        }
        finally { Remove-Item -Force $keyFile -ErrorAction SilentlyContinue }
        if (-not $hostKey) { throw "Could not compute the fingerprint of $server's SSH key." }
        $existing = [IO.File]::ReadAllText($secretFile)
        $prefix = if ($existing.EndsWith("`n")) { '' } else { "`r`n" }
        [IO.File]::AppendAllText($secretFile, "$prefix; SSH key of the server, pinned at the first upload (RSA, SHA256)`r`nhostkey  = $hostKey`r`n", $utf8)
        Write-Host "First SFTP connection: server key RSA SHA256:$hostKey saved in secret.ini (hostkey)." -ForegroundColor Yellow
    }
    [void]$config.AppendLine('hostpubsha256 = ' + (ConvertTo-CurlString ($hostKey -replace '^SHA256:', '')))
    $urlRoot = "sftp://$server/~/$remoteDir/"
}
else {
    $curl = 'curl.exe'
    if ($protocol -eq 'ftps') { [void]$config.AppendLine('ssl-reqd') }
    else { Write-Host "Warning: plain FTP, the password is sent unencrypted." -ForegroundColor Yellow }
    $urlRoot = "ftp://$server/$remoteDir/"
}

$files = Get-ChildItem -Path $site -Recurse -File -Force
[void]$config.AppendLine('user = ' + (ConvertTo-CurlString ($ini['user'] + ':' + $ini['password'])))
[void]$config.AppendLine('connect-timeout = 30')
[void]$config.AppendLine('ftp-create-dirs')
[void]$config.AppendLine('show-error')
[void]$config.AppendLine('silent')
[void]$config.AppendLine('retry = 3')
[void]$config.AppendLine('fail-early')
foreach ($file in $files) {
    $relative = $file.FullName.Substring($site.Length).TrimStart('\').Replace('\', '/')
    $url = $urlRoot +(($relative.Split('/') | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/')
    [void]$config.AppendLine('url = ' + (ConvertTo-CurlString $url))
    [void]$config.AppendLine('upload-file = ' + (ConvertTo-CurlString ($file.FullName.Replace('\', '/'))))
}

$configFile = Join-Path ([IO.Path]::GetTempPath()) ("soroto-ftp-" + [Guid]::NewGuid().ToString('N') + '.txt')
try {
    [IO.File]::WriteAllText($configFile, $config.ToString(), $utf8)
    Write-Host "=== Uploading $($files.Count) files to $urlRoot (base $base) ===" -ForegroundColor Cyan
    & $curl --config $configFile
    if ($LASTEXITCODE -ne 0) { throw "Upload failed (curl exit code $LASTEXITCODE)." }
}
finally {
    if (Test-Path $configFile) { Remove-Item -Force $configFile }
}
Write-Host "Done: Soroto is in $remoteDir, served at <your site>$base" -ForegroundColor Green
if ($Version) { Write-Host "Release ${Version}: packages at <your site>${base}downloads/" -ForegroundColor Green }
