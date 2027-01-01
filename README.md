# <img src="Praxiom.App/wwwroot/praxiom-mark.png" width="36" height="36" alt=""> Praxiom Medical Management System

[Interactive demo](https://stefano-magistri.github.io/Praxiom/) · [Guida rapida in italiano](docs/README.md) · [Praxiom on the developer portfolio](https://stefano-magistri.github.io/#praxiom)

Praxiom is a private Windows-first medical management application for a single-doctor workflow. It manages patients, therapies, reusable therapy templates and printable PDFs.

## Using Praxiom

Use the arrow on the edge of the sidebar to switch between icons and the full menu. On small screens, open the menu beside the page title and close it with **Esc** or the close button. Choose **Sistema**, **Chiaro** or **Scuro** at the bottom of the menu or under **Impostazioni → Aspetto**. The browser remembers the selection. **Sistema** follows the device preference.

1. Open **Pazienti** and select a patient or choose **Nuovo Paziente**.
2. Choose **Scrivi terapia** in the patient record. Type the description or select a template under **Precompilato**. Manage templates under **Terapie**.
3. Choose **Salva** to return to the record. **Stampa** saves the therapy and opens the PDF in a new tab.

The online demo simulates these workflows with fictional data. Use fictional data only. Open **Guida** in the installed app for step-by-step instructions.

## Application screenshots

These 1440 × 1000 screenshots show the running application with demo data. Select an image to enlarge it.

| Patients · light | Compact sidebar · dark |
| --- | --- |
| ![Patient search and recent visits](Praxiom.App/wwwroot/guide/patients-list.png) | ![Patient list with the sidebar reduced to icons](docs/screenshots/patients-compact.png) |
| **Patient record** | **Therapy editor** |
| ![Patient details and therapy history](Praxiom.App/wwwroot/guide/patient-detail.png) | ![Writing a therapy from a template](Praxiom.App/wwwroot/guide/new-therapy.png) |
| **Therapy templates** | **Edit template** |
| ![Template search and actions](docs/screenshots/templates.png) | ![Formatting a reusable therapy description](Praxiom.App/wwwroot/guide/edit-template.png) |
| **Generated PDF** | **Settings** |
| ![Therapy PDF in the browser viewer](Praxiom.App/wwwroot/guide/print-view.png) | ![Theme selection and practice details](Praxiom.App/wwwroot/guide/settings-screen.png) |

## Windows installation & licensing

[Vendor quick start](Setup/vendor-quick-start.md) covers the five VS Code tasks for setup, simulation builds, issuance, reissuance and recovery verification.

Praxiom includes a Windows installer with machine- and user-bound licence validation, an optional database-restore step, and an application launch option at the end of installation. Choose [activation, request export or a free trial](Setup/README.md#installer-decisions-and-diagnostics). The [historical migration utility](Setup/historical-migration.md) runs separately after licensed installation.

These screenshots show the current Windows wizard with simulated licence and installation results. Select an image to enlarge it.

| Choose an activation option | Save a licence request |
| --- | --- |
| ![Choose an existing licence, request a licence or start a seven-day trial](docs/screenshots/installer-activation.png) | ![Saved activation request with its location and instructions for sending it to the vendor](docs/screenshots/installer-request.png) |

| Select the licence file | Choose the database |
| --- | --- |
| ![Browse for the licence file supplied for this computer](docs/screenshots/installer-licence.png) | ![Create a new database or restore a compatible backup](docs/screenshots/installer-database.png) |

| Review the installation | View progress |
| --- | --- |
| ![Summary of the operation, licence, database and destination](docs/screenshots/installer-summary.png) | ![Installation progress with technical details expanded](docs/screenshots/installer-progress.png) |

| Launch Praxiom | Update or repair an existing installation |
| --- | --- |
| ![Completion page showing licence, database and service status with Avvia Praxiom selected](docs/screenshots/installer-complete.png) | ![Maintenance options to update the licence, request a licence or repair Praxiom](docs/screenshots/installer-maintenance.png) |

To uninstall, use **Settings → Apps → Installed apps** in Windows. See [installation and recovery](Setup/README.md#installation-and-recovery) before removing or reinstalling Praxiom.

## Solution structure

- `Praxiom.App`: Blazor Server UI, startup wiring, auth/authz, HTTP endpoints, and app host.
- `Praxiom.Shared`: shared application code.
- `Praxiom.Models`: shared domain entities and validation attributes.
- `Praxiom.Data`: EF Core `ApplicationDbContext`, entity rules, and migrations.
- `Praxiom.Repositories`: persistence access and unit-of-work boundary.
- `Praxiom.Services`: encryption, licensing, PDF generation, backup, CSV export, and rich-text handling.
- `Praxiom.E2E`: Playwright end-to-end tests.
- `Praxiom.Repositories.Tests`, `Praxiom.Services.Tests`, `Praxiom.App.Tests`: unit and integration coverage.
- `Setup`: publish, installer, uninstall, backup, and restore flow.

## Prerequisites

- Windows for normal local development, installer work, and E2E runs
- .NET SDK 10.x
- Playwright Chromium for PDF generation and E2E tests
- Inno Setup 6 to build the installer

## Local development

Restore, build, and test the full solution:

```powershell
dotnet restore Praxiom.slnx
dotnet build Praxiom.slnx --no-restore
pwsh Praxiom.E2E/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium
dotnet test Praxiom.slnx --no-build
```

Run the app locally:

```powershell
dotnet run --project Praxiom.App
```

Useful startup flags:

- `--demo`: overwrites the target database with `Demo/app_old.db` for encrypted storage or `Demo/app_unencrypted.db` for unencrypted storage. Both fixtures ship in the standard Windows package. Never use demo mode on a customer installation. Use an isolated test directory only.
- `--online-backup`: runs one online backup and exits
- `--trial-active`: forces active trial mode
- `--trial-expired`: forces expired trial mode

## Configuration and auth behavior

Primary config files:

- `Praxiom.App/appsettings.json`
- `Praxiom.App/appsettings.Development.json`
- `Praxiom.App/appsettings.Production.json`

Relevant auth keys:

```json
{
  "Authentication": {
    "UseNegotiate": true,
    "AllowedUsername": "DOMAIN\\username"
  }
}
```

Current behavior is exactly:

- `Authentication:UseNegotiate=true`: Negotiate authentication is registered and `SpecificUserOnly` allows only the configured `Authentication:AllowedUsername`.
- `Authentication:UseNegotiate=false`: authentication middleware is not registered, `SpecificUserOnly` returns `true`, and the fallback policy also allows access.
- `Authentication:AllowedUsername`: used both by authorization and by local license validation.

This repository intentionally preserves the current limited auth/authz model. There is no separate application login screen, no roles, and no external identity provider flow.

## Database behavior

- The app uses SQLite through EF Core.
- Database files live under `DatabaseRootPath` when configured; otherwise the root is `AppContext.BaseDirectory` for Windows service runs and the app content root for normal runs.
- `dbContext.Database.Migrate()` runs automatically during startup before license initialization.
- `ApplicationDbContext` applies global soft-delete filters for `Patient`, `Therapy`, and `TherapyTemplate`.
- `TherapyTemplate.Title` is unique among non-deleted rows.
- `ClinicSettings` is treated as a singleton row and seeded with defaults.
- Entity normalization and validation run inside `SaveChanges` and `SaveChangesAsync`.

## Encryption key behavior

- Encryption is handled by `SqlLiteDbEncryptionService` plus `EncryptionKeyResolver`.
- In `Development`, the app accepts `EncryptionKey` from local configuration if present.
- Installed executables and the Windows service require the local DPAPI key even with development configuration.
- Default installed key path:

```text
C:\ProgramData\Praxiom\secrets\encryption-key.json
```

- Setup protects installed keys with DPAPI LocalMachine. See [installer trust, trial conversion and recovery](Setup/README.md#installer-trust-and-offline-provisioning).
- With a non-empty key the app uses `app.db` and applies `PRAGMA key`.
- In explicitly unencrypted non-installed environments the app uses `app_unencrypted.db`.

## Licensing and trial behavior

- Runtime license validation uses `Authentication:AllowedUsername` plus the local machine identifier.
- Default installed license path:

```text
C:\ProgramData\Praxiom\license.dat
```

- In plain `Development`, with no launch override, the app behaves as licensed.
- Outside that case, startup validates the local license file.
- If validation fails, the app falls back to trial mode and stores `TrialStartUtc` in `ClinicSettings`.
- Trial rules currently implemented:
  - 7-day trial
  - max 10 patients
  - max 10 therapy templates
  - therapy creation blocked only when the trial has expired

## PDF generation

- Therapy PDFs are generated with Playwright Chromium.
- Header and footer templates are loaded from `Praxiom.App/_pdf_therapy`.
- In Production on Windows, if `PLAYWRIGHT_BROWSERS_PATH` is not already set, the app uses:

```text
C:\ProgramData\Praxiom\ms-playwright
```

- Non-Production runs attempt Playwright browser installation on demand if Chromium is missing.

## Backup and restore

- Online backup runs through `OnlineBackupService`, which uses SQLite online backup rather than a stop-service cold copy.
- Backup triggers exist for:
  - scheduled task mode (`--online-backup`)
  - application startup
  - application shutdown
  - selected app actions such as PDF generation and data updates
- Local backup folder:

```text
C:\ProgramData\Praxiom\_db_backup
```

- Backup retention, debounce windows, and fallback recommendation logic are controlled by `OnlineBackupOptions`.
- When available, backups are also mirrored to OneDrive under `Praxiom\_db_backup`.
- `Setup/backup_script.ps1` remains the manual cold-copy fallback path.
- `Setup/restore_script.ps1` requires a valid installed licence, verifies a staged backup, stops the service and snapshots existing data before replacement. See [recovery precautions](Setup/README.md#installation-and-recovery).

## Tests

### Local workflow

Use .NET 10 and run from the repository root. Restore after dependency changes and build after editing code. The commands below use the Debug output from [Local development](#local-development). Add `-c Release` to both build and test to use Release binaries. Unit tests can run without installing Chromium.

| Selection | Cases | Dependencies |
| --- | ---: | --- |
| Unit | 200 | Isolated logic, configuration, test doubles and EF InMemory |
| Integration | 138 | Files, hosted endpoints, SQLite, SQLCipher, migrations, backup, trial persistence, environment changes and Chromium PDFs |
| E2E | 42 | Windows identity, temporary licence, local Blazor host and Chromium |
| E2ESmoke | 5 | Subset of E2E covering navigation, patients, therapies, templates and PDF settings |
| OS=Windows | 52 | All E2E cases plus DPAPI LocalMachine and CurrentUser, CNG and machine replacement |

Run the fast suite while editing. Use the integration and smoke selections before a broader regression run.

```powershell
dotnet test Praxiom.slnx --no-build --filter "Category=Unit"
dotnet test Praxiom.slnx --no-build --filter "Category=Integration"
dotnet test Praxiom.E2E --no-build --filter "Category=E2ESmoke"
dotnet test Praxiom.E2E --no-build --filter "Category=E2E"
dotnet test Praxiom.slnx --no-build --filter "OS=Windows"
dotnet test Praxiom.slnx --no-build
```

The unfiltered Windows run covers all 380 cases. Smoke and Windows selections overlap the primary categories. The integration suite includes ten Windows-only tests. On Ubuntu 24.04 run the unit command and these portable integration steps. Linux checks rejection of unsupported DPAPI data. It excludes the successful Windows key round trips and all E2E tests that require Windows identity and registry access.

```powershell
pwsh Praxiom.E2E/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium --with-deps
dotnet test Praxiom.slnx --no-build --filter "Category=Integration&OS!=Windows"
```

### CI and diagnostics

CI checks the PR head for PRs targeting `main` or `release/**`, and checks the pushed commit on those branches. Each test runner restores and builds once with its own NuGet package cache. Ubuntu runs the fast tests before installing Chromium, then the 128 portable integration cases. Windows runs the complete suite in one invocation, including all smoke tests. The existing installer build runs independently. For a `v*.*.*` release tag, both test runners must pass on that tag's SHA before the versioned installer is built and published. The tag run skips the separate unversioned installer.

The [CI test script](.github/scripts/Test-Suite.ps1) fails on nonzero exits, unexpected test totals, skips and category conflicts. When adding tests, update the inventory and verify filtered totals against the full suite. A green command with no matching tests is insufficient. To reproduce a job, build Release and run `pwsh .github/scripts/Test-Suite.ps1 -Suite Windows`, or run the `Unit` and `PortableIntegration` suites on Linux.

Download `tests-<OS>-<SHA>` from the Actions run within seven days. It contains per-project TRX results and `timings.csv` under each suite, plus available [E2E failure evidence](Praxiom.E2E/README.md#diagnostics). The job log contains failure details. Local CI script output goes to `artifacts/tests/<suite>`. For local raw TRX add `--logger trx --results-directory artifacts/local` to a test command. Keep those raw results private.

Run tests against synthetic data only. Leave the shared E2E fixture serial and keep environment-mutating tests in the nonparallel process environment collection. For missing browser errors, use the Playwright script matching your build and ensure installation and test execution use the same `PLAYWRIGHT_BROWSERS_PATH`.

## Publish and installer overview

Build the published app package:

```powershell
.\Praxiom.App\publish.bat
```

Choose a [build mode](Setup/README.md#installer-trust-and-offline-provisioning) for the intended use. No build receives a database encryption key.

| Mode | Installer | Use |
|---|---|---|
| Production | `PraxiomSetup.exe` | For customer distribution, use an official GitHub Release or **Build Installer — Production** in VS Code with approved production trust anchors. |
| Simulation | `PraxiomSetup-SIMULATION.exe` | Run **Build Installer — Simulation** locally on Windows with the reusable QA vendor identity. Test licensing, activation, migration and recovery in disposable Windows Sandboxes with synthetic data only. |
| Disposable QA | `PraxiomSetup-QA.exe` | CI checks compilation and verifies a non-empty executable without uploading it. For diagnostics run `Setup\build-installer.bat --qa`. Disposable trust anchors cannot validate licences issued by the reusable QA identity. |

1. Publish the app as self-contained `win-x64`.
2. Publish the license helper.
3. Build the Inno Setup installer.
4. Installer collects the current Windows user and machine id.
5. Installer validates both payloads of a provided `license.dat` or preserves an existing key. A fresh trial generates its own key.
6. Installer writes the encryption key secret into `C:\ProgramData\Praxiom\secrets`.
7. Installer deploys files, creates or updates the Windows service, installs Playwright Chromium, and creates the scheduled online-backup task.
8. For an explicit restore, Setup runs the restore script and checks service readiness before reporting success.

## Azure deployment (manual only)

The Azure trial has expired. Pushes no longer deploy to Azure. The [main workflow](.github/workflows/azure-main.yml) and [release workflow](.github/workflows/azure-release-praxiom.yml) both target the production slot of the `Praxiom` Azure Web App.

Before running either workflow, obtain cost approval and provision a .NET 10 Azure App Service Web App named `Praxiom` in an active subscription. Configure the app settings, deployment permissions and GitHub OIDC trust for the intended repository and branch. Set the client ID, tenant ID and subscription ID in the GitHub Actions secrets referenced by the selected workflow. The two workflows use different secret names.

In GitHub Actions, choose the appropriate workflow and verify the source branch and target before selecting **Run workflow**. GitHub Pages publishes the interactive demo independently.

## Troubleshooting

- Missing encryption key outside `Development`: verify `C:\ProgramData\Praxiom\secrets\encryption-key.json`.
- Trial mode unexpectedly active: verify `Authentication:AllowedUsername`, the installed `license.dat`, and the current Windows machine/user match.
- PDF generation fails on installed environments: verify Chromium exists under `C:\ProgramData\Praxiom\ms-playwright` or rerun Playwright install.
- Service start failures during install: check **Mostra dettagli**, the installed `_setup\install.log` if available and Windows Event Viewer.
- E2E startup failures: build `Praxiom.App` first and ensure Windows identity/registry access is available.

## Additional project notes

- [Praxiom.App/README.md](Praxiom.App/README.md)
- [Praxiom.Data/README.md](Praxiom.Data/README.md)
- [Praxiom.Repositories/README.md](Praxiom.Repositories/README.md)
- [Praxiom.Services/README.md](Praxiom.Services/README.md)
- [Praxiom.E2E/README.md](Praxiom.E2E/README.md)
- [Setup/README.md](Setup/README.md)
