---
name: release
description: Release a new Soroto version (e.g. "/release 0.1.3", "sors une version 0.2.0"): validate locally (build + tests), tag v<version>, push to GitHub (packages, GitHub Release, GitHub Pages), watch the workflows, then upload the page to ratzngodz.fr/soroto with deploy-ovh.ps1.
---

# Release a Soroto version

Argument: the version, `X.Y.Z` (or `X.Y.Z-beta` for a pre-release). Without one, propose the next patch after the latest tag
(`git tag --sort=-v:refname | head -1`) and ask. Details of the release machinery: `docs/DEPLOYMENT.md`, section "Releasing Soroto".
The version is not stored in any file: `Directory.Build.props` keeps `0.0.0-dev`, the workflows and `deploy-ovh.ps1` take it from the tag.

Talk to the user in French. Stop and report at the first failure: never tag a commit whose build or tests fail, never move or
delete a pushed tag without asking.

## 1. Checks

- On `main`, working tree clean (`git status`); otherwise ask (commit first, or stop). Commits go directly to `main`.
- `git fetch`; `main` must not be behind `origin/main`.
- The tag `v<version>` must not exist locally nor on origin (`git ls-remote --tags origin v<version>`).
- Show the commits since the previous tag (`git log --oneline <previous tag>..HEAD`); if there are none, ask whether to go on.

## 2. Local validation

```bash
dotnet build Rpg.slnx -c Release
dotnet test Rpg.slnx -c Release --no-build
```

Run the tests in the background (they take several minutes). Any warning is an error (TreatWarningsAsErrors). On failure: report
the failing tests with their output, do not fix and release in the same breath unless the user asks.

## 3. GitHub

```bash
git push origin main
git tag v<version>
git push origin v<version>
```

The tag starts two workflows: `release.yml` (tests, `soroto` and `soroto-bridge` packages for win-x64, linux-x64, osx-x64,
osx-arm64, GitHub Release) and `pages.yml` (the page on https://danakh.github.io/RPGStoryMaker/). Watch them:

```bash
gh run list --limit 5
gh run watch <run id> --exit-status     # in the background, one per workflow
```

Meanwhile, go on with step 4 (independent). When they end, check `gh release view v<version>` (8 zips expected).
If a workflow fails: `gh run view <id> --log-failed`, report it.

## 4. Soroto's site (OVH)

PowerShell, from the repository root (needs `deploy/secret.ini`, ignored by git; never print its content):

```powershell
.\deploy\deploy-ovh.ps1 -Version <version>
```

It publishes `src/Rpg.Web.Demo` into `publish/ovh`, uploads it over SFTP to `www/soroto` and deletes stale remote files. Several
minutes: run it in the background. If it fails after the build, `-SkipBuild` uploads again without publishing.

`curl: (79) Error in the SSH layer` can be transient (release 0.1.2: two failures in a row, then the same upload went through a few
minutes later, while small and 6.5 MB test uploads worked). Retry with `-SkipBuild` after a few minutes before suspecting the
hosting; the live site keeps working meanwhile (the files of the previous version are only deleted after a full upload). Only
if it keeps failing: the hosting refuses writes (disk space or state, OVH Control Panel, see DEPLOYMENT.md).

Then check that https://www.ratzngodz.fr/soroto/ answers and shows the version (e.g. `curl -s` on the page and on
`_framework/` is not enough for the version, which is rendered by Blazor: at least check HTTP 200 on the page).

## 5. Wrap up

- Update the example version in `CLAUDE.md` (Commands, "Release" lines) only if it is useful; no commit needed for the release
  itself.
- Report: tag, GitHub Release link, workflow results, site upload result.
