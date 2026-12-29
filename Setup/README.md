# Setup

## Purpose

The `Setup` folder contains the publish, installer, uninstall, backup, and restore assets for the Windows deployment flow.

## Files

- `build-installer.bat`: builds the published app package, publishes the license helper, and invokes Inno Setup
- `install.bat`: installs or upgrades the app into `C:\ProgramData\Praxiom`
- `uninstall.bat`: removes the service and deployed files while preserving backups/logs
- `backup_script.ps1`: manual cold-copy backup fallback
- `restore_script.ps1`: restore helper for a selected backup file
- `PraxiomInstaller.iss`: Inno Setup wizard and orchestration

## Current behavior

- Installer writes the encryption key through the bundled helper into the installed secret file.
- Installer can validate `license.dat` before copying it.
- Installer reuses the installed service or creates it on a clean system and schedules `Praxiom.App.exe --online-backup`.
- Explicit restore requires a validated licence and a selected backup. Both copies of `restore_script.ps1` check the installed licence against the current machine and Windows user before touching the service or database.
- Automatic preservation of the local database remains enabled for trial and licensed installations unless a licensed user explicitly requests replacement.
- Uninstall preserves the local backup folder and also attempts an extra OneDrive copy when available.

## Restore regression checks

Run `.\Setup\test-restore.ps1` on Windows with Inno Setup 6. It compiles an isolated wizard with simulated validator results and checks page visibility, selection changes, failed revalidation, the execution decision and the automatic restore flag. It does not install Praxiom.

### Windows Sandbox checks (including QA-008)

Run `Output\PraxiomSetup.exe` in a disposable Sandbox. Use a test backup and a licence issued for the machine ID and Windows user shown in that session.

1. Select a damaged `.dat` file. Double-click **Avanti** and press Enter while verification runs. Expect one validation attempt, a moving activity bar and no available navigation or file controls. Dismiss the error and verify you can change the file and retry.
2. Retry with the valid licence. Choose restore and select a backup. Go back to the licence page, choose an invalid licence and verify setup blocks advancement. Retry with a valid file and verify the default is **No** and the old backup path is cleared. Go back and clear the licence. Verify trial installation skips both restore pages.
3. Install without a restore. Verify the moving progress bar during configuration, followed by file progress. Check that the finish page appears after configuration and the installed app opens.
4. Create a synthetic patient record. From elevated PowerShell, run the installed `restore_script.ps1 -BackupPath <test.db>` during trial and again with a damaged installed licence. Expect rejection before service interruption or a pre-restore snapshot. Confirm the record is unchanged and remove the damaged test licence.
5. Reinstall without a licence, then reinstall with a valid licence and choose **No**. After each run verify the record, local backups and scheduled online backup task remain available. Check `_setup\install.log` for `skipAutoDbRestore=0`.
6. Reinstall with a valid destination licence and choose an encrypted test backup from another machine using the same encryption key. Verify the restore activity message, successful result, source records, pre-restore snapshot and running service. Confirm the login flow still works.

## Service URL

Setup uses `http://localhost:5000` by default. Use `PraxiomSetup.exe /PORT=5001` to request another local port, including on reinstall or upgrade. Repeat the option to retain a nondefault port. The service, web shortcuts and finish-page link use the same endpoint. If configuration fails, Setup restores the previous service command line and checks the original endpoint when the service was running.

In a clean disposable Windows Sandbox, run `test-service-url.ps1 -ExpectedSandbox $env:COMPUTERNAME -Installer C:\Lab\current.exe -Upgrade C:\Lab\newer.exe` with two versions built using the same disposable key. The test requires free ports 5000 and 5001. It leaves the recovered service running on 5001 for inspection.

## Recovery and qualification

Build with `Setup\build-installer.bat 2.1.2` for a numeric test version. Omitting the argument uses the app project's version. The release job derives the same number from the Git tag. Publishing checks the assembly and executable, and compilation checks the installer version. Compare the installed uninstall entry's DisplayVersion with that number.

Tagged releases require the GitHub Actions repository secret `PRAXIOM_ENCRYPTION_KEY`. Configure it through GitHub's secret settings using the approved existing compatibility key. The release job checks its exact UTF-8 fingerprint against the historical v_0.9.0 default before regression. The build script checks again before publishing and the compiler wrapper checks before packaging. Missing, blank or incompatible values block the release. No development fallback is allowed for tags. Do not change the fingerprint to work around a rejection.

The historical default was publicly exposed. The fingerprint guards against accidental incompatibility only. Storing that value as a GitHub secret cannot restore confidentiality. Any long-term key replacement requires a separately reviewed database and backup migration plan.

For local development the standard VS Code task retains its environment-first, development-config fallback. The masked prompt task supplies an explicit value. CI uses a random disposable key and runs `Setup/test-release-key.ps1` to verify rejection without building an official installer.

The offline installer contains recoverable key material for compatibility with existing encrypted backups. Base64 is only a transport encoding. Restrict access to release builds, build environments and dumps. The existing development fallback is unsuitable as a confidential production secret. PR artifacts use independent random keys and **cannot** restore production data. The helper receives the value in its environment and writes only a DPAPI LocalMachine payload. Local administrators and processes with access to that payload on that machine are inside the trust boundary.

Use only closed, trusted backup files. Keep a matching WAL beside the database if present. Setup and manual recovery verify copies, rebuild SHM and checkpoint WAL. A manual restore retains a verified pre-restore snapshot under `_db_backup`. If the installed database cannot be snapshotted, stop and preserve the database, sidecars and protected secret for supervised recovery. If automatic recovery itself fails, retain the indicated snapshot or setup directory. Do not retry over it. Power loss, storage failure and an unrelated writer are outside the process rollback guarantee.

On disposable Windows Sandbox instances only, run the following from elevated Windows PowerShell with synthetic data.

1. On a blank guest, run `test-installation.ps1 -ExpectedSandbox $env:COMPUTERNAME -Installer C:\Lab\PraxiomSetup.exe`. It blocks the secret directory and occupies the service port. Both attempts must fail without a residual service or executable.
2. Install normally, seed synthetic records and use a valid guest licence. Run `test-recovery.ps1 -ExpectedSandbox $env:COMPUTERNAME`. It checks wrong-key and corruption rejection, injects one startup failure and verifies rollback and successful restore.
3. Repeat the same version and a higher version with a different disposable build key. Expect nonzero exits and unchanged installed version, helper, records, service and task. Repeat with the matching key and verify the record relationships and trial start.
4. Inspect Setup and install logs for the disposable canary and its encoded form without displaying either. Neither may appear. Run `test-restore.ps1` for wizard and secret transport checks.

## Notes for contributors

- Treat these files as behavior-sensitive deployment assets.
- Do not change argument names, exit-code meanings, or the service/install order casually; the Inno Setup script and helper tooling depend on them.
