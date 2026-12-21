# Locks your own wake word recordings so they can go on GitHub without anyone hearing them.
#
# 1. In this repo's folder make a folder "my-voice" with one folder per wake word, named like the phrase:
#      my-voice\Hey Gladdos\       (your recordings of "Hey Gladdos": any audio files, e.g. from a phone)
#      my-voice\Slave number two\
# 2. Run this script (right-click > Run with PowerShell, or: powershell -ExecutionPolicy Bypass -File tools\lock-my-voice.ps1)
#    and type a password. It makes my-voice.locked (my-voice itself never goes on GitHub: it's in .gitignore).
# 3. It saves the password as the VOICE_PASSWORD secret (with the GitHub CLI, if you have it; otherwise add it
#    yourself: repo Settings > Secrets and variables > Actions > New repository secret).
# 4. Commit and push my-voice.locked. Every run of "Make a wake word" then uses the folder matching its phrase.
#
# Needs: Windows 10 or newer (tar) and Git for Windows (openssl).

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$voice = Join-Path $repo 'my-voice'
$locked = Join-Path $repo 'my-voice.locked'
$tgz = Join-Path $env:TEMP 'my-voice.tgz'

if (-not (Test-Path $voice)) {
    Write-Host "Make a folder 'my-voice' in $repo first, with one folder per wake word inside (e.g. my-voice\Hey Gladdos)."
    exit 1
}
$folders = @(Get-ChildItem $voice -Directory)
if ($folders.Count -eq 0) {
    Write-Host "'my-voice' has no folders. Put your recordings in a folder named like the wake word, e.g. my-voice\Hey Gladdos."
    exit 1
}
foreach ($f in $folders) {
    $n = @(Get-ChildItem $f.FullName -File).Count
    Write-Host ("  {0}: {1} file(s)" -f $f.Name, $n)
}

$openssl = (Get-Command openssl -ErrorAction SilentlyContinue).Source
if (-not $openssl) { $openssl = 'C:\Program Files\Git\usr\bin\openssl.exe' }
if (-not (Test-Path $openssl)) { Write-Host 'openssl not found: install Git for Windows.'; exit 1 }

$p1 = Read-Host 'Password to lock them with' -AsSecureString
$p2 = Read-Host 'Same password again' -AsSecureString
$b1 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($p1)
$b2 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($p2)
try {
    $plain1 = [Runtime.InteropServices.Marshal]::PtrToStringAuto($b1)
    $plain2 = [Runtime.InteropServices.Marshal]::PtrToStringAuto($b2)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b1)
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b2)
}
if ($plain1 -ne $plain2 -or $plain1.Length -lt 8) {
    Write-Host 'The passwords differ or are shorter than 8 characters. Nothing was locked.'
    exit 1
}

try {
    $env:VOICE_PASSWORD = $plain1
    & "$env:SystemRoot\System32\tar.exe" -czf $tgz -C $voice .   # Windows' own tar (Git's would read C: as a host name)
    if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
    # same settings the workflow unlocks with
    & $openssl enc -aes-256-cbc -pbkdf2 -iter 200000 -md sha256 -salt -pass env:VOICE_PASSWORD -in $tgz -out $locked
    if ($LASTEXITCODE -ne 0) { throw 'openssl failed' }
    Write-Host "Locked: $locked"

    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if ($gh) {
        $plain1 | & gh secret set VOICE_PASSWORD --repo (& git -C $repo remote get-url origin)
        if ($LASTEXITCODE -eq 0) { Write-Host 'Saved the password as the VOICE_PASSWORD secret.' }
        else { Write-Host 'Could not save the secret: add VOICE_PASSWORD yourself (repo Settings > Secrets and variables > Actions).' }
    } else {
        Write-Host 'Now add the password as a secret named VOICE_PASSWORD (repo Settings > Secrets and variables > Actions).'
    }
    Write-Host 'Then commit and push my-voice.locked.'
} finally {
    Remove-Item Env:VOICE_PASSWORD -ErrorAction SilentlyContinue
    Remove-Item $tgz -ErrorAction SilentlyContinue
}
