# Vendor licensing quick start

Use a trusted Windows operator account and a reviewed Praxiom checkout. Open **Terminal → Run Task** in VS Code. Select **QA** or **Production** at each prompt. Never mix requests, licences or machines between environments.

## One-time setup

Run **Configure Vendor Environment**. Repeating setup verifies existing keys and registers. It does not rotate keys.

- **QA** — type `GENERATE QA` only to create the first reusable test identity. Windows DPAPI protects the three private keys for the current user. Keep using the same Windows account. Both QA registers are local test copies.
- **Production** — use the same [reviewed public trust anchors](README.md#installer-trust-and-offline-provisioning) as the released installer. Mount the primary register and a separate offline backup volume. Give the two existing folder paths and the three existing private PEM paths in licence, provisioning, recovery order. Keep all outside Git and sync folders on protected media. The generator checks each key against the corresponding public key. It never generates production keys. For each existing registration, match the displayed ID against vendor records before assigning its unique friendly name.

The address book and path settings are protected under `%LOCALAPPDATA%\Praxiom\Vendor\QA` or `Production`. Preserve the signed recovery registers, offline key backups and an independent name-to-ID record. DPAPI profiles are local conveniences and cannot replace offline custody.

## Issue or reissue

1. Ask the recipient to click **Richiedi una licenza** to export the activation request. For an existing trial, reopen Setup and export **after** installing the trial. Ask them to click **Copia codice SHA-256** and send the complete 64-character fingerprint through a separate trusted channel. Do not calculate the confirmation from the received file.
2. Mount the configured media. Use **Create Customer Licence** once for a genuinely new customer. Check the displayed list for aliases first. For renewal or a replacement computer use **Reissue Customer Licence**, select the customer number and use a fresh request from the target machine. Reissue keeps the original customer and database key IDs.
3. Paste or drag the request path into the terminal. By default enter the independently confirmed fingerprint. A mismatch stops issuance. Investigate before retrying. Only if you independently authenticated both the customer and the exact file transfer (for example an in-person handoff under continuous custody), type `TRUSTED`, then `AUTHENTICATED`. Ordinary email, a hash sent with the file or an embedded hash cannot establish this. The request JSON stays unchanged. Hashing the entire file including its own fingerprint would be circular.
4. Check the environment, name, machine, user and operation. **New customer** creates a new key. **Trial conversion** uses Create with the installed trial request and preserves its key. **Licence reissuance** uses the registered key. Type `YES` only for the expected operation. Use `NO` or Ctrl+C to cancel. Correct invalid selections and input at the prompt.
5. Send **only** the new `license.dat` from the printed outbox directory. First issuance writes and verifies both encrypted recovery copies before releasing the licence. Do not send the operator profile, keys or recovery files.

## Verify and back up

Run **Verify Customer Recovery Archives** with both volumes mounted. If prompted, type `BACKUP` to write and verify missing secondary copies. It never overwrites existing entries. Stop on conflicting, damaged or missing primary records and recover the correct original offline set. If issuance was interrupted after a register write, run setup to label the existing entry, repair any missing copy, then reissue. Never register again under another spelling. Disconnect backup media after verification.

## Simulation build

Run **Build Simulation Installer** once after QA setup. Use the marked `PraxiomSetup-SIMULATION.exe` under the QA profile’s `Installers` folder in fresh Windows Sandboxes only. Keep the matching `PraxiomMigration-SIMULATION.exe` beside it for [historical migration](historical-migration.md). The same installer serves multiple synthetic customers with separate registrations. The username guard alone cannot prove isolation. Never use production data. **Build: Disposable QA Installer** uses unrelated throwaway trust and cannot accept these licences.

For build verification without a persistent identity, run `pwsh -NoProfile -File Setup/build-simulation.ps1 -VerifyOnly`. It discards the test keys and installer. Neither simulation mode participates in CI or official releases.
