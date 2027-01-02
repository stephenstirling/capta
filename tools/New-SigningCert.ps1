<#
  Makes Capta's self-signed code-signing certificate and gives it to GitHub. Run this ONCE, on your own PC, from the
  Capta folder (docs/signing-certificate.md is the guide):
    powershell -ExecutionPolicy Bypass -File tools\New-SigningCert.ps1 -SetSecrets

  It creates, outside the project (never committed):
    %USERPROFILE%\CaptaSigning\Capta-signing.pfx   the PRIVATE key + certificate, protected by a random password
    %USERPROFILE%\CaptaSigning\Capta-signing.cer   the PUBLIC certificate (safe to share; goes in the releases)
    Documents\Capta-signing-password.txt           the password (move it into your password manager, then delete it)

  The password is never shown on screen. The certificate is made in memory: it is never put in any of Windows'
  certificate stores, not even for a moment, and nothing is marked as trusted. At the end the script checks that.

  GitHub secrets, two ways:
    -SetSecrets   sends both to GitHub for you with the GitHub CLI (`gh`), nothing printed or pasted
    (default)     walks you through pasting them on the GitHub website
  -FilesOnly makes the files and stops: for a throwaway certificate (Build-Release.ps1 -TestCertificate).
#>
param(
    [switch] $SetSecrets,
    [switch] $FilesOnly,
    [string] $Repo = 'stephenstirling/capta',
    [string] $Folder = (Join-Path $env:USERPROFILE 'CaptaSigning'),
    [string] $PasswordFile = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Capta-signing-password.txt')
)
$ErrorActionPreference = 'Stop'

$pfx = Join-Path $Folder 'Capta-signing.pfx'
$cer = Join-Path $Folder 'Capta-signing.cer'
if (Test-Path $pfx) { throw "$pfx already exists. Keep it - making a new certificate changes Capta's signing identity. Move it away first if you really want a new one." }
if (Test-Path $PasswordFile) { throw "$PasswordFile already exists. Move it into your password manager (or rename it) first." }
if ($SetSecrets) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'The GitHub CLI (gh) is not installed. Run again without -SetSecrets to paste the secrets on the GitHub website.' }
    cmd /c 'gh auth status >nul 2>&1'
    if ($LASTEXITCODE -ne 0) { throw 'The GitHub CLI is not signed in. Run "gh auth login" first, or run again without -SetSecrets.' }
}
New-Item -ItemType Directory -Force $Folder | Out-Null

# A random 28-character password (letters and digits only, so it pastes cleanly).
$chars = [char[]]([char]'a'..[char]'z' + [char]'A'..[char]'Z' + [char]'0'..[char]'9')
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
$password = -join $(for ($i = 0; $i -lt 28) {
        $byte = New-Object byte[] 1
        $random.GetBytes($byte)
        if ($byte[0] -lt 248) { $chars[$byte[0] % 62]; $i++ }   # 248 = 4 x 62: every character equally likely
    })

# A key without a name lives only in this process; it is exported into the .pfx. ([NullString]: PowerShell would turn
# $null into an empty name, and Windows would then save the key in the user's profile.)
$parameters = New-Object Security.Cryptography.CngKeyCreationParameters
$parameters.ExportPolicy = [Security.Cryptography.CngExportPolicies]'AllowExport, AllowPlaintextExport'
$parameters.Parameters.Add((New-Object Security.Cryptography.CngProperty 'Length', ([BitConverter]::GetBytes(3072)), 'None'))
$key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::Rsa, [NullString]::Value, $parameters)
if (-not $key.IsEphemeral) { $key.Delete(); throw 'Windows would have saved the key on this PC. Nothing was made.' }
$rsa = New-Object Security.Cryptography.RSACng $key
$cert = $null
try {
    $request = New-Object Security.Cryptography.X509Certificates.CertificateRequest 'CN=Capta, O=Stephen Stirling', $rsa, 'SHA256', ([Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $codeSigning = New-Object Security.Cryptography.OidCollection
    [void]$codeSigning.Add((New-Object Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3'))
    $request.CertificateExtensions.Add((New-Object Security.Cryptography.X509Certificates.X509KeyUsageExtension 'DigitalSignature', $true))
    $request.CertificateExtensions.Add((New-Object Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension $codeSigning, $false))
    $request.CertificateExtensions.Add((New-Object Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension $request.PublicKey, $false))
    $now = [DateTimeOffset]::UtcNow
    $cert = $request.CreateSelfSigned($now.AddMinutes(-10), $now.AddYears(10))
    $thumbprint = $cert.Thumbprint
    [IO.File]::WriteAllBytes($pfx, $cert.Export('Pfx', $password))
    [IO.File]::WriteAllBytes($cer, $cert.Export('Cert'))
} finally {
    if ($cert) { $cert.Dispose() }
    $rsa.Dispose(); $key.Dispose()
}
# Written without a trailing newline, so it can be pasted or sent as-is.
[IO.File]::WriteAllText($PasswordFile, $password, (New-Object Text.UTF8Encoding $false))

# Nothing may be left in any certificate store, of this user or of the PC.
foreach ($location in 'CurrentUser', 'LocalMachine') {
    foreach ($name in 'My', 'CA', 'Root', 'TrustedPeople', 'TrustedPublisher', 'AuthRoot', 'AddressBook', 'Disallowed') {
        $store = New-Object Security.Cryptography.X509Certificates.X509Store $name, $location
        try {
            $store.Open('ReadOnly, OpenExistingOnly')
            if ($store.Certificates.Find('FindByThumbprint', $thumbprint, $false).Count) { throw "The certificate is in the $location\$name store, where it should never be. Remove it there." }
        }
        catch [Security.Cryptography.CryptographicException] { }   # no such store on this PC
        finally { $store.Close() }
    }
}

if ($FilesOnly) { Write-Host "Certificate $thumbprint in $Folder"; return }

Write-Host ''
Write-Host 'Certificate made. It is in no certificate store on this PC, and nothing trusts it.' -ForegroundColor Green
Write-Host "  Files:       $Folder"
Write-Host "  Password in: $PasswordFile   <- move it into your password manager, then delete the file"
Write-Host "  Thumbprint:  $thumbprint    <- public; goes in integra-app.json and the README"
Write-Host ''

$b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($pfx))
if ($SetSecrets) {
    # Values go to `gh` from a file on stdin: not on the command line, not on screen.
    $tmp = Join-Path $env:TEMP ('capta-secret-' + [guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($tmp, $b64, (New-Object Text.UTF8Encoding $false))
        cmd /c "gh secret set CAPTA_SIGNING_PFX_BASE64 -R $Repo < `"$tmp`""
        if ($LASTEXITCODE -ne 0) { throw 'Setting CAPTA_SIGNING_PFX_BASE64 failed.' }
        cmd /c "gh secret set CAPTA_SIGNING_PFX_PASSWORD -R $Repo < `"$PasswordFile`""
        if ($LASTEXITCODE -ne 0) { throw 'Setting CAPTA_SIGNING_PFX_PASSWORD failed.' }
    } finally {
        Remove-Item $tmp -Force -ErrorAction SilentlyContinue
    }
    Write-Host 'Both GitHub secrets are set.' -ForegroundColor Green
} else {
    Write-Host 'Now the two GitHub secrets. Open this page in your browser first:'
    Write-Host "  https://github.com/$Repo/settings/secrets/actions/new" -ForegroundColor Cyan
    Write-Host ''
    Set-Clipboard -Value $b64
    Write-Host 'SECRET 1 is on your clipboard.' -ForegroundColor Yellow
    Write-Host '  Name:   CAPTA_SIGNING_PFX_BASE64'
    Write-Host '  Secret: press Ctrl+V   (a very long block of letters - that is right)'
    Write-Host '  Then click "Add secret".'
    Read-Host 'Press Enter here once SECRET 1 is saved on GitHub' | Out-Null

    Set-Clipboard -Value $password
    Write-Host ''
    Write-Host 'SECRET 2 is on your clipboard.' -ForegroundColor Yellow
    Write-Host '  Click "New repository secret" again.'
    Write-Host '  Name:   CAPTA_SIGNING_PFX_PASSWORD'
    Write-Host '  Secret: press Ctrl+V'
    Write-Host '  Then click "Add secret".'
    Read-Host 'Press Enter here once SECRET 2 is saved on GitHub' | Out-Null
    Set-Clipboard -Value ' '   # don't leave the password sitting on the clipboard
}

Write-Host ''
Write-Host 'Done. Back up Capta-signing.pfx and the password somewhere safe and private' -ForegroundColor Green
Write-Host '(GitHub never shows a secret again, so these are the only copy of the key).'
Write-Host "Then send the thumbprint to whoever prepares the release: $thumbprint"
