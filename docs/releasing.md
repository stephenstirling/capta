# Releasing Capta

Capta ships two ways, built from the same code:

| | Signed with | Installed by | Updates |
| --- | --- | --- | --- |
| **GitHub release** | Capta's own certificate ([signing-certificate.md](signing-certificate.md)) | Integra, or unzipping it | Integra; without it, Capta's optional daily check |
| **Microsoft Store** | Microsoft | the Store | the Store; Capta makes no network calls |

## A release has

`Capta-<version>-win-x64.zip`, `SHA256SUMS.txt`, `Capta-signing.cer` (only to compare with) and `integra-app.json`, which
tells Integra what to download, whose signature to expect, and how to close and register Capta.

## Cutting a release

1. Update `CHANGELOG.md`, the `<Version>` in `src/Capta/Capta.csproj` and the `Version` in `src/Capta/Package.appxmanifest`
   (`1.2.0.0` for 1.2.0). Merge to `main` once the checks are green.
2. Actions > **Nightly release** > Run workflow. Despite its name it never runs by itself. It tags that version, runs
   **Release** on the tag, and publishes the draft when all four files are there.

**Release** refuses a tag that isn't on `main`, doesn't match the versions, or has no signing secrets; a thumbprint that isn't in
`integra-app.json` and the README; and a build that doesn't start, logs an error or doesn't close on `--quit`. Started by hand
on a branch, it does all of that and publishes nothing.

The tag must be a plain version such as `v1.2.0`: Integra offers the newest release that isn't a pre-release.

## Try a change beside your own Capta

```powershell
.\tools\Build-Program.ps1 -Preview
```

`CaptaPreview.exe`, in the folder it names, has its own settings and recent captures in `%LocalAppData%\Capta Preview`. It
takes no shortcuts, never starts with Windows, moves nothing and doesn't update. Use its tray icon or toolbar. To remove it,
exit it and delete both folders.

## The 1.1 releases

1.1.x was a package inside a setup program (`installer/`, `tools/selfsign/`), with a new certificate for each release that
setup added to Windows' trusted list. Nothing builds it for release any more. The files stay because the tests use them, and
to fix 1.1 from its tag if that is ever needed.
