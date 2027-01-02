# Capta's signing certificate

Capta 1.2.0 and later are signed with one certificate that you make once. Integra checks every update against it, so it
must stay the same. Windows is never asked to trust it.

## Make it (once, about five minutes)

You need the GitHub CLI, signed in (`gh auth status` says so).

1. Open PowerShell. Not as administrator.
2. Go to the folder with Capta's source (`cd`), then run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\New-SigningCert.ps1 -SetSecrets
   ```

   It ends with "Both GitHub secrets are set" and the **thumbprint**, 40 letters and digits. The thumbprint is public.
3. Open `Documents\Capta-signing-password.txt`, save the password in your password manager, then delete the file and
   empty the Recycle Bin. If your Documents folder syncs to OneDrive, delete it there too.
4. Copy `Capta-signing.pfx` from `%USERPROFILE%\CaptaSigning` to a safe, private place, such as a USB stick you keep.
   GitHub never shows a secret again, so this file and the password are the only copy of the key.
5. Put the thumbprint in two places: `signerThumbprint` in `integra-app.json`, and "Check a download" in `README.md`.

Then try it without releasing: Actions > **Release** > Run workflow, on the branch. It signs with the real certificate,
checks everything and publishes nothing.

## What the script does, and doesn't

- It never shows the password.
- It makes the certificate in memory. The certificate is in no certificate store, not even for a moment, and the key is
  not saved in Windows. The script checks both, and stops if anything is there.
- It adds nothing to Windows' trusted lists and needs no administrator.
- It refuses to run again while the files are there, so it can't replace the certificate by accident.

## If something goes wrong

- **"The GitHub CLI is not signed in":** run `gh auth login`, then step 2 again. Nothing was made yet.
- **It made the certificate but couldn't set a secret:** the files are fine, so don't make a new certificate. Set the secrets
  from the files:

  ```powershell
  $pfx = "$env:USERPROFILE\CaptaSigning\Capta-signing.pfx"
  [Convert]::ToBase64String([IO.File]::ReadAllBytes($pfx)) | gh secret set CAPTA_SIGNING_PFX_BASE64 -R stephenstirling/capta
  cmd /c "gh secret set CAPTA_SIGNING_PFX_PASSWORD -R stephenstirling/capta < ""$([Environment]::GetFolderPath('MyDocuments'))\Capta-signing-password.txt"""
  ```
- **The key may have leaked, or is lost:** a new certificate is a new identity. Integra then refuses the update for everyone
  who has Capta, until they uninstall and install it again. Their settings stay.

The certificate lasts ten years.
