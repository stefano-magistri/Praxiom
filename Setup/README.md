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
- Installer recreates the Windows service and schedules `DottoressaIorio.App.exe --online-backup`.
- Explicit restore requires a validated licence and a selected backup. Both copies of `restore_script.ps1` check the installed licence against the current machine and Windows user before touching the service or database.
- Automatic preservation of the local database remains enabled for trial and licensed installations unless a licensed user explicitly requests replacement.
- Uninstall preserves the local backup folder and also attempts an extra OneDrive copy when available.

## Restore regression checks

Run `.\Setup\test-restore.ps1` on Windows with Inno Setup 6. It compiles an isolated wizard with simulated validator results and checks page visibility, selection changes, failed revalidation, the execution decision and the automatic restore flag. It does not install Praxiom.

### Windows Sandbox checks (including QA-008)

Run `Output\PraxiomSetup.exe` in a disposable Sandbox. Use a test backup and a licence issued for the machine ID and Windows user shown in that session.

1. Select a damaged `.dat` file. Double-click **Avanti** and press Enter while verification runs. Expect one validation attempt, a moving activity bar and no available navigation or file controls. Dismiss the error and verify you can change the file and retry.
2. Retry with the valid licence. Choose restore and select a backup. Go back to the licence page, choose an invalid licence and verify setup blocks advancement. Retry with a valid file and verify the default is **No** and the old backup path is cleared. Go back and clear the licence. Verify trial installation skips both restore pages.
3. Install without a restore. Verify file progress switches to a moving bar during Windows service configuration. Check that the finish page appears after configuration and the installed app opens.
4. Create a synthetic patient record. From elevated PowerShell, run the installed `restore_script.ps1 -BackupPath <test.db>` during trial and again with a damaged installed licence. Expect rejection before service interruption or a pre-restore snapshot. Confirm the record is unchanged and remove the damaged test licence.
5. Reinstall without a licence, then reinstall with a valid licence and choose **No**. After each run verify the record, local backups and scheduled online backup task remain available. Check `_setup\install.log` for `skipAutoDbRestore=0`.
6. Reinstall with a valid destination licence and choose an encrypted test backup from another machine using the same encryption key. Verify the restore activity message, successful result, source records, pre-restore snapshot and running service. Confirm the login flow still works.

## Notes for contributors

- Treat these files as behavior-sensitive deployment assets.
- Do not change argument names, exit-code meanings, or the service/install order casually; the Inno Setup script and helper tooling depend on them.
