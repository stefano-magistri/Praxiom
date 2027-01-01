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
- Setup verifies the signed licence, recipient and provisioning signature before staging the original DIOL1 token for runtime validation.
- Installer reuses the installed service or creates it on a clean system and schedules `Praxiom.App.exe --online-backup`.
- Explicit restore requires a validated licence and a selected backup. Both copies of `restore_script.ps1` check the installed licence against the current machine and Windows user before touching the service or database.
- Automatic preservation of the local database remains enabled for trial and licensed installations unless a licensed user explicitly requests replacement.
- Uninstall preserves the local backup folder and also attempts an extra OneDrive copy when available.

## Installer decisions and diagnostics

- Choose **Ho già una licenza** and browse for the supplied file, **Richiedi una licenza** to save a JSON request, or **Prova gratuitamente Praxiom** to create a trial database. After exporting, close Setup or choose **Ho ricevuto la licenza**. Follow the [vendor verification instructions](vendor-quick-start.md).
- For trial conversion export a fresh request from the installed trial. Activation keeps the trial database and its key. For licensed maintenance choose **Aggiorna o ripara Praxiom** or **Aggiorna la licenza**. Uninstall through Windows Settings → Apps.
- **Mantieni il database esistente** is the default when local data exists. An existing licensed installation can explicitly choose **Crea un nuovo database** after confirmation. Setup keeps verified copies in `_db_backup` with a `_pre_new_` suffix outside automatic retention. Protect these copies. Only a verified licence enables **Ripristina da un backup**. Review the backup name, operation and destination before confirming replacement. For historical databases follow the [separate migration procedure](historical-migration.md).
- Use an offline backup with any matching WAL. Setup verifies a disposable copy with the supplied licence before installation, then checks the staged copy before stopping the service. Select another backup if preflight fails.
- **Mostra dettagli** shows approved phase messages only. Use **Nascondi dettagli** to collapse the history, **Copia dettagli** to copy it, or Ctrl+C to copy a selection. Do not forward raw logs or clinical files. If recovery is unverified or partial, keep the original backup and rollback directory intact and contact support. Verified file recovery covers the transaction's files and the original endpoint if previously running. It does not certify scheduled tasks, external downloads or a later failure during Windows installer registration.

## Restore regression checks

Run `.\Setup\test-restore.ps1` on Windows with Inno Setup 6. It compiles an isolated wizard with simulated validator results and checks page visibility, selection changes, failed revalidation, the execution decision and the automatic restore flag. It also checks export confirmation, payload reconstruction, process exit codes, toggling details during a wait and completion receipts. Verify dragging, animation, clipboard contents and high-DPI layout interactively. It does not install Praxiom.

### Windows Sandbox checks (including QA-008)

Use [Build Installer — Simulation](vendor-quick-start.md#simulation-build) and run `PraxiomSetup-SIMULATION.exe` in a disposable Sandbox. Use synthetic backups and issue the QA licence from the guest request using the matching QA identity.

1. Select a damaged `.dat` file. Double-click **Verifica licenza** and press Enter while verification runs. Expect one validation attempt, a moving activity bar and no available navigation or file controls. Dismiss the error and verify you can change the file and retry.
2. Retry with the valid licence. Choose restore and select a backup. Go back to the licence page, choose an invalid licence and verify setup blocks advancement. Retry with a valid file and verify the default is **Crea un nuovo database** or **Mantieni il database esistente** and the old backup path is cleared. Go back and select **Prova gratuitamente Praxiom** on a clean system. Verify trial installation skips both restore pages.
3. Install without a restore. Verify the moving progress bar during configuration, followed by file progress. Check that the finish page appears after configuration and the installed app opens.
4. Create a synthetic patient record. From elevated PowerShell, run the installed `restore_script.ps1 -BackupPath <test.db>` during trial and again with a damaged installed licence. Expect rejection before service interruption or a pre-restore snapshot. Confirm the record is unchanged and remove the damaged test licence.
5. Reinstall without a licence, then reinstall with a valid licence and choose **Mantieni il database esistente**. After each run verify the record, local backups and scheduled online backup task remain available. Check `_setup\install.log` for `skipAutoDbRestore=0`.
6. Reinstall with a valid destination licence and choose an encrypted test backup from another machine using the same encryption key. Verify the restore activity message, successful result, source records, pre-restore snapshot and running service. Confirm the login flow still works.

## Service URL

Setup uses `http://localhost:5000` by default. Use `PraxiomSetup.exe /PORT=5001` to request another local port, including on reinstall or upgrade. Without an override Setup keeps the installed localhost port. The service, web shortcuts and finish-page link use the same endpoint. If configuration fails, Setup restores the previous service command line and checks the original endpoint when the service was running.

In a clean disposable Windows Sandbox, run `test-service-url.ps1 -ExpectedSandbox $env:COMPUTERNAME -Installer C:\Lab\current.exe -Upgrade C:\Lab\newer.exe` with two versions built with the same test trust anchors. The test requires free ports 5000 and 5001. It leaves the recovered service running on 5001 for inspection.

## Recovery and qualification

Build with `Setup\build-installer.bat --qa 2.1.2` for a numeric test version. Omitting the argument uses the app project's version. The release job derives the same number from the Git tag. Publishing checks the assembly and executable, and compilation checks the installer version. Compare the installed uninstall entry's DisplayVersion with that number.

### Installer trust and offline provisioning

For routine operations use the [vendor quick start](vendor-quick-start.md).

Installer builds require .NET 10, PowerShell 7 and Inno Setup 6. Run from the repository root.

| Mode | Build from the repository root | Output |
|---|---|---|
| Production | **Build Installer — Production** in VS Code or `Setup\build-installer.bat` with approved production trust anchors | `Setup/Output/PraxiomSetup.exe` and `PraxiomMigration-PRODUCTION.exe` for customer distribution, also available from official GitHub Releases |
| Simulation | [Build Installer — Simulation](vendor-quick-start.md#simulation-build) locally on Windows after configuring the reusable QA vendor identity | `PraxiomSetup-SIMULATION.exe` and `PraxiomMigration-SIMULATION.exe` in the QA profile’s `Installers` folder |
| Disposable QA | CI runs `Setup\build-installer.bat --qa`. Run the same command locally for diagnostics. | `Setup/Output/PraxiomSetup-QA.exe` |

Both batch commands accept an optional numeric version. No build prompts for a database key. For licensing, activation, migration and recovery tests, use Simulation in disposable Windows Sandboxes with synthetic data only.

Disposable QA generates fresh trust anchors in memory and discards the private halves. It cannot accept licences issued by the reusable QA identity. Production recovery keys cannot recover disposable QA trials. **Never distribute either test build or use customer data with it.**

#### Production approval and release

1. Obtain explicit approval before generating production keys. On the isolated vendor workstation use an approved RSA key generator to generate two independent RSA key pairs of at least 3072 bits once. Use a signing key for provisioning and an encryption key for recovery. Preserve the separate DIOL1 signing key. Keep all private keys on access-controlled encrypted offline media and verify redundant recovery backups. Never generate production private keys in a build or upload them to GitHub.
2. Export each public half as a single SubjectPublicKeyInfo PEM (`BEGIN PUBLIC KEY`). For example, on the offline workstation use `openssl pkey -in <protected-private-key> -pubout -out <role>.pub`. Confirm the role and SHA-256 of each public DER export against the vendor record through a separate trusted channel. Test issuance, verification and recovery before approval.
3. Review and commit only `Setup/Trust/provisioning.pub` and `Setup/Trust/recovery.pub`. A reviewer must establish provenance. Format and key-size checks alone cannot prove approval. Reject test keys or unexpected substitutions. Never replace missing keys with generated defaults.
4. Run `pwsh -File Setup/installer-trust.ps1` and build from the reviewed commit. After release approval, use the existing numeric version tag convention. Tagged CI requires both tracked files, rejects QA mode and runs the regression gate. The build validates both anchors again, checks them in the bundled helper, and releases `PraxiomSetup.exe` together with the byte-identical copy of its setup helper named `PraxiomMigration-PRODUCTION.exe`. CI checks that the disposable QA executable exists and is non-empty without uploading it. The same customer installer accepts independently issued licences.

The GitHub Actions secret `PRAXIOM_ENCRYPTION_KEY` is obsolete. Its retirement requires separate approval. The old `PRAXIOM_SETUP_KEY` helper transport and historical database fingerprint gate are retired. Keep the existing development setting local to development. The publish check rejects development settings, nonempty database key settings and unexpected credential or database files. Installed instances use DPAPI. Existing databases and backup keys are unchanged.

Run `pwsh -File Setup/test-installer-trust.ps1` and `pwsh -File Setup/test-restore.ps1` to check release rejection, publishing and restore-wizard behaviour.

#### Installation and recovery

1. For a new licensed installation, select **Richiedi una licenza → Esporta richiesta di attivazione**. Send the JSON privately. Follow the [vendor quick start](vendor-quick-start.md#issue-or-reissue). An authenticated handoff requires no manual SHA-256 entry. Otherwise use independent verification. On the same computer and Windows account, choose **Ho ricevuto la licenza** or reopen Setup and choose **Ho già una licenza**. Select the supplied `license.dat`. For unattended operation use `/LICENSE="C:\path\license.dat"`.
2. For a new trial choose **Prova gratuitamente Praxiom**. Setup generates a random key and saves its signed, vendor-encrypted recovery request inside the DPAPI-protected installation metadata. Reopen Setup after installing and export that request. Keep an independent offline copy with database backups. A request exported before trial installation cannot convert that trial. Until exported, loss of the machine can also destroy its only recovery material.
3. To convert, use the exported trial request for first issuance. The vendor verifies the fingerprint and provisions the original key. Setup rejects an unrelated key or identity. On computer loss the vendor needs the escrow request or verified archive and a fresh replacement request. Register the original trial request before reissuing to the replacement machine.
4. For licensed repair choose **Aggiorna o ripara Praxiom** and keep the existing database. Before uninstalling, verify a separate encrypted backup. On reinstall confirm **Mantieni il database esistente** before continuing. Uninstall retains the secrets directory, installed token and local backups. Never delete these to force a reinstall. A missing secret with existing data requires supervised recovery. Legacy DPAPI installations keep their original key. The historically exposed shared key remains a risk until a separately approved conversion. Do not assign a fresh key to an old database.

Use only closed, trusted backup files. Keep a matching WAL beside the database if present. Setup and manual recovery verify copies, rebuild SHM and checkpoint WAL. A manual restore retains a verified pre-restore snapshot under `_db_backup`. If the installed database cannot be snapshotted, stop and preserve the database, sidecars and protected secret for supervised recovery. If automatic recovery itself fails, retain the indicated snapshot or setup directory. Do not retry over it. Power loss, storage failure and an unrelated writer are outside the process rollback guarantee.

On disposable Windows Sandbox instances only, run the following from elevated Windows PowerShell with synthetic data.

1. On a blank guest, run `test-installation.ps1 -ExpectedSandbox $env:COMPUTERNAME -Installer C:\Lab\PraxiomSetup-SIMULATION.exe`. It blocks the secret directory and occupies the service port. Both attempts must fail without a residual service or executable.
2. Install normally, seed synthetic records and use a valid guest licence. Run `test-recovery.ps1 -ExpectedSandbox $env:COMPUTERNAME`. It checks wrong-key and corruption rejection, injects one startup failure and verifies rollback and successful restore.
3. Run `test-repair.ps1` with the same version and a higher version while the script holds the original secret aside. Expect nonzero exits and unchanged installed version, helper, records, service and task. Repeat with the original secret and verify the record relationships and trial start.
4. Check that logs contain no key material. Never share raw logs. Run `test-restore.ps1` for wizard and secret transport checks.

## Notes for contributors

- Treat these files as behavior-sensitive deployment assets.
- Do not change argument names, exit-code meanings, or the service/install order casually; the Inno Setup script and helper tooling depend on them.

See the [controlled historical database migration and rollback checklist](historical-migration.md) for encrypted v_0.9.0 POC installations.
