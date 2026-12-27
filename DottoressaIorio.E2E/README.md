# DottoressaIorio.E2E

Playwright + xUnit end-to-end coverage for the running application.

## Checking the Guide

Use the isolated demo database described below. Open `/guide` in an authorized browser context and check **Chiaro** and **Scuro** at 1440 × 1000 and 320 × 760. Check that each thumbnail opens its matching full-size image and that the mobile menu closes with **Esc**. Follow the [capture notes](../docs/README.md) for replacement images.

## What the fixture does

- loads settings from `appsettings.json` plus environment variables
- loads `DottoressaIorio.App.dll` from the matching configuration and target framework
- creates a temporary database root
- seeds `Demo/app_unencrypted.db` when available
- generates a temporary signed local license tied to the current Windows machine/user
- starts the app with:
  - `ASPNETCORE_ENVIRONMENT=Development`
  - `Authentication__UseNegotiate=false`
  - `Authentication__AllowedUsername=<current Windows user>`
  - `DatabaseRootPath=<temp folder>`
  - `LocalLicense__LicensePath=<temp license path>`
  - `LocalLicense__PublicKeyPemBase64=<temp public key>`
- launches Playwright Chromium, installing it on demand if missing

## Requirements

- Windows
- .NET SDK 10.x
- built app output available locally

Windows is required because the temporary license uses the real Windows identity and registry `MachineGuid`.

## Configuration

Defaults live in `DottoressaIorio.E2E/appsettings.json`.

Environment variables can override them:

- `E2E__BaseUrl`
- `E2E__Headless`
- `E2E__Login__Username`
- `E2E__Login__Password`

If `E2E__BaseUrl` uses port `0`, the fixture replaces it with a free loopback port.

## Run locally

```powershell
dotnet restore DottoressaIorio.slnx
dotnet build DottoressaIorio.slnx -c Release --no-restore
pwsh DottoressaIorio.E2E/bin/Release/net10.0/playwright.ps1 install --only-shell chromium
dotnet test DottoressaIorio.E2E -c Release --no-build --filter "Category=E2ESmoke"
dotnet test DottoressaIorio.E2E -c Release --no-build --filter "Category=E2E"
```

Smoke selects five of the 38 E2E cases. All inherit `OS=Windows` and `Category=E2E`. Windows CI runs the entire solution, including these tests. The [suite guide](../README.md#tests) covers the fast and integration commands and release checks.

The collection shares its browser and local host. Individual tests get fresh browser contexts. Trial scenarios start separate hosts and database roots. Clinic settings and process state require serial execution within this collection.

For headed runs install full Chromium first.

```powershell
pwsh DottoressaIorio.E2E/bin/Release/net10.0/playwright.ps1 install chromium
```

Run headed:

```powershell
$env:E2E__Headless = "false"
dotnet test DottoressaIorio.E2E -c Release --no-build
```

## Diagnostics

Use a loopback URL with port zero, a local HTTPS development certificate and synthetic demo data. If the host fails to start, check the test log, the app output under `DottoressaIorio.App/bin/Release/net10.0` and access to `MachineGuid`. Browser installation and tests must share the same browser path.

The Windows CI script stages a masked screenshot and a text trace at page teardown, then copies evidence for failed methods into `artifacts/tests/Windows`. Parameterised cases of the same method can share a failure report. A closed browser or a failure before the main UI loads can leave only a trace or the test log. The trace contains timings, navigation events, resource types and status codes. Raw network payloads, credentials, cookies and DOM snapshots are excluded.

For a local investigation set `E2E_DIAGNOSTICS` to a fresh disposable folder before running a filtered command. Direct test runs leave evidence for all selected cases in that folder. Unset it afterwards. Only use this option with the isolated test host and synthetic data.
