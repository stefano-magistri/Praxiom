# Controlled migration from the v_0.9.0 POC

Use a maintenance window with the clinician present. This procedure replaces a database, it cannot merge two sets of edits. Keep both systems closed to clinical writes until sign-off. No automatic discovery takes place.

## Choose the matching utility

Keep the two executables from a single build together. Copy them to the target machine. Install and license Praxiom first. The migration tool runs directly without installing the .NET SDK.

| Environment | Build and output | Paired files |
| --- | --- | --- |
| Windows Sandbox | **Build Installer — Simulation** in VS Code, then open `%LOCALAPPDATA%\Praxiom\Vendor\QA\Installers` | `PraxiomSetup-SIMULATION.exe` and `PraxiomMigration-SIMULATION.exe` |
| Production | **Build Installer — Production** with the approved trust anchors, then open `Setup\Output` or obtain the matching release pair | `PraxiomSetup.exe` and `PraxiomMigration-PRODUCTION.exe` |

For a simulation that is already licensed, rebuild using the **same** QA profile and transfer the matching utility. Keep the existing registration and keys. A replacement machine needs a reissued licence. Directly publishing Praxiom.LicenseGenerator omits the installer trust configuration. The old standalone publish and disposable CI build are unsuitable for Customer C.

## Before cutover

1. Confirm the old installation location with Alessandra. Record row counts, a selection of notes and therapy relationships, archived records and expected template titles **locally**. Keep identifiers and clinical data out of tickets, transcripts and screenshots.
2. Exit the POC and stop all writers. Retain an immutable offline backup of the entire directory including any matching app.db-wal and app.db-shm files. Keep the historical password separately in approved offline custody. Never omit a WAL, mix files from different snapshots or delete a journal to make a check pass. A missing WAL cannot be detected reliably. Compare file sizes and SHA-256 hashes between the cold original and its transport copy.
3. Use the approved generic installer on the destination. Export an activation request, issue the customer's licence following the [provisioning instructions](README.md#installer-trust-and-offline-provisioning), verify the matching vendor recovery archive and its offline duplicate, then install with license.dat. Confirm the licensed user and machine, customer ID and database key ID. For a replacement machine reissue against the same register entry. Do not create a new customer. Keep the protected installation and vendor recovery material intact.
4. Check that the destination has no competing clinical work. Preserve any existing destination backup outside retention. Review backup and OneDrive destinations before running the existing backup script. Use an encrypted, access-restricted local working folder outside Git, sync folders and the app directory. Allow space for the cold input, staged copies, rollback and backups.
5. Transfer the cold set to the input directory below. Run elevated Windows PowerShell **as the licensed user**. Use the matching standalone executable from the same build. Supply only paths on the command line.

## Graphical migration

1. Run the matching **PraxiomMigration-SIMULATION.exe** or **PraxiomMigration-PRODUCTION.exe** without arguments as administrator under the licensed user's account. Keep the original file name. Setup, the migration tool and the installed public trust receipt must match.
2. Under **Database originale**, select the complete offline copy. **Cartella di destinazione** suggests a new sibling directory. Browse for another protected parent or enter an unused full directory path outside the installation. Avoid sync folders, links, shared and removable work areas.
3. Enter the original DottoressaIorio **EncryptionKey** in the masked field. Select **Avvia migrazione**. The utility obtains the customer's key from the licensed installation. **Mostra dettagli** displays phase names only.
4. Compare the verified patient, therapy and template totals, including archived rows. Select **Apri cartella** and note the location of the new `app.db`. If verification fails, stop and preserve the complete original. Never restore a partial output.
5. Back up the current installation before cutover. Reopen the paired installer and select **Aggiorna o ripara Praxiom → Ripristina da un backup**. Choose the verified output, review the summary and confirm replacement. Check the results and retain recovery copies as described below. Do not also execute the manual restore for the same cutover.

## Command-line alternative

~~~powershell
$ErrorActionPreference = 'Stop'
$app = 'C:\ProgramData\Praxiom'
$work = 'D:\ControlledMigration'
$tool = "$work\PraxiomMigration-PRODUCTION.exe"
# Inside Windows Sandbox use the following instead.
# $tool = "$work\PraxiomMigration-SIMULATION.exe"
& $tool --help
$inputDb = "$work\cold\app.db"
$verified = "$work\verified"
# The parent must exist. The verified directory must not exist.
& $tool migrate-historical $inputDb $verified
if ($LASTEXITCODE -ne 0) { throw 'Stop. No cutover authorized.' }
~~~

At the hidden console prompt enter the original `EncryptionKey` from the historical DottoressaIorio installation and press Enter. Check its `appsettings.json`, environment-specific settings and deployment overrides under authorised access. Do not assume a development key matches. If the original value is unavailable, stop and contact the authorised custodian. Escape cancels. Use a trusted console without recording, redirection or clipboard history. Never use arguments, files, environment variables or a script for the password. The target password comes from the locally provisioned, bound DPAPI secret after licence verification. The helper needs neither the vendor private keys nor a development setting. Secrets exist in process memory. Protect the host, crash dumps and paging files accordingly.

If the prompt never appears, check elevation, the licensed account, installed DPAPI material and the utility pairing. On new installations, compare `& $tool migration-trust` with `Get-Content "$app\_setup\migration-trust.sha256"`. These are public fingerprints of all three trust anchors. Older installations lack this receipt and still require a matching signed licence and bound DPAPI secret. Never replace a receipt or secret to resolve a mismatch.

The helper opens only the cold copy as a file, copies its WAL, rebuilds SHM on disposable storage and checks the checkpoint, database integrity, relationships and ordered migration history. It accepts the first three released migrations through PatientNotes and exact subsequent prefixes up to six. It refuses ambiguous WAL tails, unresolved journals, duplicate active titles and unexpected schema conditions. On failure retain the source set, check the matching password and obtain a consistent cold snapshot. Escalate duplicates for explicit clinical review. Never edit migration history or run the normal app on the old database.

The encrypted SQLCipher export is upgraded separately. The fourth migration adds the filtered unique index. No active templates should be retired. The fifth adds the seeded clinic row and the sixth adds a nullable trial start. Review seeded practice details with the clinician. Existing settings and timestamps are compared when present. All patient, therapy and template fields including notes, relationships and deleted flags are compared in primary key order. The result must reopen with the installed key and reject the historical one. Check the printed totals against the source including archived rows. A successful run publishes only verified\app.db. It never installs it. After an interruption quarantine any .migration-* folder and start again with a new destination.

## Cutover, validation and rollback

~~~powershell
& "$app\backup_script.ps1"
# Record the exact new backup path, copy it outside retention and verify it.
& "$app\restore_script.ps1" -BackupPath "$verified\app.db"
Get-Service Praxiom.App
~~~

Record the exact validated pre-restore snapshot printed by the restore script. Confirm service startup and sign in at the installed URL. Compare counts with matching filters, check archived exclusions, accented names, notes, linked therapies, templates, clinic settings, trial state where applicable, CSV and a representative PDF. Do not send exports or PDFs off the protected machine.

~~~powershell
& "$app\backup_script.ps1"
# On a separately licensed, isolated recovery installation provisioned for
# the SAME customer and database key, use the exact transported new backup.
$backup = Read-Host 'Full path of the verified post-migration backup'
& "$app\restore_script.ps1" -BackupPath $backup
~~~

Repeat the clinical checks after the restore drill. Keep a verified encrypted backup outside automated retention. Release the write freeze only after operator and clinician approval.

If conversion fails the installed database is unchanged. If installation of the converted copy fails, inspect the restore error and verify automatic rollback, service health and the original records. If manual rollback is needed and the original protected key is intact, run the following on the destination with the exact retained **destination-key** snapshot. Never restore a historical-key database through this command.

~~~powershell
$rollback = Read-Host 'Full path of the validated destination pre-restore snapshot'
& "$app\restore_script.ps1" -BackupPath $rollback
Get-Service Praxiom.App
~~~

If recovery fails, stop writes, retain all material and escalate. Resume the unchanged POC only after confirming no intervening writes or reconciling them under clinical supervision. Keep old backups protected separately because re-encryption does not protect historical copies. Dispose of staging copies under the approved retention policy after sign-off.
