<#
.SYNOPSIS
    Publishes Soroto in the browser (Rpg.Web.Demo) and uploads it to an OVH web hosting over SFTP. The packages of a release are
    not uploaded there: they are on GitHub Releases (.github/workflows/release.yml), where the page's "Download" link goes.

.DESCRIPTION
    1. dotnet publish of src/Rpg.Web.Demo into publish/ovh (static files only, no server needed), with the version the page
       shows at the top right: -Version, else the latest git tag (v1.2.3 -> 1.2.3).
    2. Sets the page's base address (<base href>) to the folder it is served from, and writes an .htaccess
       (HTTP -> HTTPS redirection, deep links -> index.html, .wasm/.dat types, precompressed .br/.gz files served as such).
    3. Uploads everything with curl (one connection, folders created as needed). OVH web hostings refuse FTPS
       (AUTH TLS: "500 This security scheme is not implemented"), hence SFTP (port 22) with Git for Windows' curl;
       the server's SSH key is read and pinned in secret.ini (hostkey) at the first upload.
    4. SFTP only: deletes the files and folders of the remote folder that this upload does not have (files of older
       versions, the downloads/ folder of 2026-12-06): the hosting is small (100 MB) and the page weighs about 30 MB.

    Credentials come from deploy/secret.ini, next to this script (ignored by git; copy secret.ini.example):

        [ftp]
        server   = ftp.clusterXXX.hosting.ovh.net
        user     = mylogin
        password = mypassword
        dir      = www/soroto      ; folder from the FTP login's home (www = the site's root)
        base     = /soroto/        ; optional: address of the folder on the site (default: dir without "www")
        protocol = sftp            ; optional: sftp (default), ftps, or ftp (password sent unencrypted)
        hostkey  = ...             ; written by the first SFTP upload: SHA256 of the server's RSA key

    A release: push its tag (git tag v1.2.3; git push origin v1.2.3: GitHub builds the packages into a GitHub Release and
    publishes its own copy of the page on GitHub Pages), then run this script with -Version 1.2.3.

.PARAMETER Version
    The version the page shows (1.2.3, or 1.3.0-beta). Default: the latest git tag.

.PARAMETER SkipBuild
    Uploads publish/ovh as it is, without publishing again.

.PARAMETER KeepStale
    Does not delete the remote files this upload does not have.

.EXAMPLE
    .\deploy\deploy-ovh.ps1 -Version 0.1.1
.EXAMPLE
    .\deploy\deploy-ovh.ps1 -SkipBuild
#>
param([switch]$SkipBuild, [string]$Version, [switch]$KeepStale)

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

if (-not $Version -and -not $SkipBuild) {
    $Version = git -C $root describe --tags --abbrev=0
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw 'No -Version, and no git tag to take it from.' }
    Write-Host "Version of the page: $Version (latest git tag)" -ForegroundColor Yellow
}
if ($Version) {
    $Version = $Version.TrimStart('v')
    if ($Version -notmatch '^\d+\.\d+(\.\d+)?(-[0-9A-Za-z.]+)?$') { throw "-Version: expected 1.2.3 or 1.3.0-beta (not '$Version')." }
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

    # HTTP -> HTTPS. OVH's load balancer ends TLS and says so in X-Forwarded-Proto (%{HTTPS} alone is not reliable there).
    # Games are kept in IndexedDB, per origin: one address only, else a player would see different games over http and https.
    RewriteCond %{HTTPS} !=on
    RewriteCond %{HTTP:X-Forwarded-Proto} !https
    RewriteRule ^ https://%{HTTP_HOST}%{REQUEST_URI} [R=301,L]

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
$connection = $config.ToString()   # what every curl call of this script needs: the login, the server's key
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

# --- Stale files -------------------------------------------------------------------------------------------------------
# The files of older versions have other fingerprinted names (Rpg.Game.<hash>.wasm…): delete what this upload does not have.
function Invoke-Curl([string]$extra) {
    $file = Join-Path ([IO.Path]::GetTempPath()) ("soroto-ftp-" + [Guid]::NewGuid().ToString('N') + '.txt')
    try {
        [IO.File]::WriteAllText($file, $connection + "silent`nshow-error`n" + $extra, $utf8)
        $output = & $curl --config $file
        if ($LASTEXITCODE -ne 0) { throw "curl failed (exit code $LASTEXITCODE)." }
        $output
    }
    finally { if (Test-Path $file) { Remove-Item -Force $file } }
}

if ($protocol -eq 'sftp' -and -not $KeepStale) {
    $localFiles = @{}
    $localDirs = @{}
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($site.Length).TrimStart('\').Replace('\', '/')
        $localFiles[$relative] = $true
        for ($dir = Split-Path $relative -Parent; $dir; $dir = Split-Path $dir -Parent) { $localDirs[$dir.Replace('\', '/')] = $true }
    }
    # Walk the remote folder (one listing per folder: "drwxr-xr-x 2 user users 6 Dec  6 14:40 name").
    $staleFiles = New-Object System.Collections.Generic.List[string]
    $staleDirs = New-Object System.Collections.Generic.List[string]
    $pending = New-Object System.Collections.Generic.Queue[string]
    $pending.Enqueue('')
    while ($pending.Count -gt 0) {
        $dir = $pending.Dequeue()
        $url = $urlRoot + $(if ($dir) { (($dir.Split('/') | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/') + '/' } else { '' })
        foreach ($line in Invoke-Curl ('url = ' + (ConvertTo-CurlString $url) + "`n")) {
            $parts = "$line" -split '\s+', 9
            if ($parts.Count -lt 9 -or $parts[8] -in '.', '..') { continue }
            $relative = if ($dir) { "$dir/$($parts[8])" } else { $parts[8] }
            if ($parts[0].StartsWith('d')) {
                $pending.Enqueue($relative)
                if (-not $localDirs.ContainsKey($relative)) { $staleDirs.Add($relative) }
            }
            elseif (-not $localFiles.ContainsKey($relative)) { $staleFiles.Add($relative) }
        }
    }
    if ($staleFiles.Count + $staleDirs.Count -gt 0) {
        Write-Host "=== Deleting $($staleFiles.Count) files and $($staleDirs.Count) folders of older versions ===" -ForegroundColor Cyan
        # Paths relative to the login's home; folders after their files, the deepest first.
        $quotes = New-Object System.Text.StringBuilder
        foreach ($relative in $staleFiles) { [void]$quotes.AppendLine('quote = ' + (ConvertTo-CurlString "rm `"$remoteDir/$relative`"")) }
        foreach ($relative in ($staleDirs | Sort-Object { $_.Length } -Descending)) { [void]$quotes.AppendLine('quote = ' + (ConvertTo-CurlString "rmdir `"$remoteDir/$relative`"")) }
        [void]$quotes.AppendLine('url = ' + (ConvertTo-CurlString $urlRoot))
        Invoke-Curl $quotes.ToString() | Out-Null
    }
}

Write-Host "Done: Soroto $Version is in $remoteDir, served at <your site>$base" -ForegroundColor Green
