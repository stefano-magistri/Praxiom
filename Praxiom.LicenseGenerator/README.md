# Offline customer register and recovery

Run the generator on a trusted offline vendor workstation. Supply the v1 container to Setup. Setup validates both payloads and stages the DIOL1 token and DPAPI-protected key. Vendor commands do not change installed storage.

For routine issuance and reissuance, follow the [VS Code vendor quick start](../Setup/vendor-quick-start.md). Authenticated transfers need no manual fingerprint entry there. The low-level CLI examples below require an independently confirmed digest.

## Custody before issuance

- Maintain **one authoritative register** and a second copy on a separate encrypted, removable volume. Use dedicated, existing directories. Each signed `<customer-uuid>.recovery` is an immutable register entry containing both IDs and an encrypted key. Previous v1 archives work without conversion. Do not rename entries. Check the complete list against your offline customer records before issuing. An empty directory does not prove that a customer is new.
- Assign a random stable customer UUID once. Record the customer's identity, that UUID and the resulting database key UUID in a protected offline ledger. The software cannot identify the same person assigned a different UUID, detect two stale copies or prove that paths are on independent devices.
- Keep the existing licence signing key, provisioning signing key and recovery private key separate. Store private PEMs only on access-controlled encrypted media, outside source control and sync folders. Keep an independently tested second copy of the recovery private key in a separate secure location from the archives. Protect the trusted public keys against replacement. Use RSA of at least 3072 bits for new roles and single SubjectPublicKeyInfo PUBLIC KEY PEMs for public inputs.
- Only mount recovery key media during the offline operation. Private key arguments are file paths. Never pass key material, print a key, enable process dumps or make temporary PEM copies. The vendor host temporarily has access to private keys in memory. Restrict administrator access and disconnect media afterwards. Use one operator and one operation at a time.

## 1. Request on the target Windows computer

Prefer the installer’s **Esporta richiesta di attivazione** button. For an installed trial this is essential. It exports the signed v2 request with the existing key encrypted for the vendor and bound to that request. Use the same provision command as a new customer. A plain v1 request generates a different key and will be rejected during conversion.

For a clean machine only, the standalone alternative is below. Run elevated with the intended licensed account. The named delivery key stays on this computer.

```text
Praxiom.LicenseGenerator activation-request --allowed-username "MACHINE\user" --output activation-request.json
```

Transfer the request privately. Verify the customer, machine and account independently. Confirm the printed request SHA-256 over an authenticated channel. A self-signed request proves possession only. Use fresh output paths for each command.

## 2. First issuance only

On the offline workstation check both registers first (see section 3). For the first customer only, manually confirm that both empty directories are the correct new volumes. Use the confirmed fingerprint and the assigned UUID.

```text
Praxiom.LicenseGenerator provision --request activation-request.json --request-sha256 <confirmed-hex> --customer-id <uuid> --private-key <licence.pem> --provisioning-key <signer.pem> --recovery-public-key <recovery-public.pem> --recovery-private-key <recovery.pem> --archive-directory <primary> --backup-directory <secondary> --output license.dat
```

The tool checks matching registers and recovery key pair, generates 32 random bytes, checks recovered bytes against the original, then writes, reads, authenticates and decrypts both copies before writing the package. Record the two printed IDs. Only distribute the package after checking the ledger. No output is overwritten.

## 3. Check, back up or rebuild a register

```text
Praxiom.LicenseGenerator verify-recovery --archive-directory <primary> --provisioning-public-key <signer-public.pem> --recovery-private-key <recovery.pem>
Praxiom.LicenseGenerator backup-recovery --archive-directory <primary> --provisioning-public-key <signer-public.pem> --recovery-private-key <recovery.pem> --customer-id <uuid> --key-id <database-key-uuid> --backup-directory <secondary>
```

Verify each volume separately and compare **all** IDs with the ledger. Verification rejects an empty register. Backup copies one authenticated entry to an unused destination and checks decryption there. Repeat for each missing customer. To restore a lost volume use the verified surviving copy as source and fresh media as destination. Quarantine corrupted copies intact. Never overwrite or discard the last good archive. Store offline copies in separate physical locations. Rehearse verification periodically using the spare recovery key.

On any nonzero exit, withhold the package. An interruption can leave one complete archive, an incomplete file or both archives without a usable package. Preserve every file, check the volumes, reconcile the IDs, rebuild the redundant copy and use reissue with a fresh output path. If verification fails on every copy, stop. A new issuance cannot unlock existing data.

## 4. Reissue or replace a computer

Authenticate the customer and obtain a fresh request from the intended computer using section 1. Check the recorded IDs against a verified archive. Keep redundant copies even though reissue can work from a single surviving register.

```text
Praxiom.LicenseGenerator reissue --request activation-request.json --request-sha256 <confirmed-hex> --customer-id <uuid> --key-id <database-key-uuid> --private-key <licence.pem> --provisioning-key <signer.pem> --recovery-private-key <recovery.pem> --archive-directory <verified-register> --output license.dat
```

The tool authenticates the original recovery envelope and wraps the same key for the new recipient. It preserves both IDs and the original archive. An offline reissue cannot revoke a copy already on the previous computer. Secure or decommission that computer separately. Keep independent encrypted database backups. The recovery archive contains no clinical records.

## 5. Check the delivered package

On the target computer, elevated, use an independently trusted provisioning public key, the expected customer UUID and the intended licensed account.

```text
Praxiom.LicenseGenerator verify-provisioning --license-file license.dat --customer-id <uuid> --allowed-username "MACHINE\user" --provisioning-public-key <signer-public.pem>
```

Verification clears the unwrapped key without installing it. It does not establish database compatibility or restore records.

## Format and trust

The UTF-8 JSON container has `containerVersion` 1. Its `license` and `provisioning` objects serialize independently. The DIOL1 signature authenticates the licence claims. RSA-PSS/SHA-256 binds the digest of the licence object including both UUIDs, purpose, request, recipient fingerprint, algorithm, version and ciphertext. V1 signatures use the domain, LF and typed System.Text.Json UTF-8 representation in declaration order. RSA-OAEP SHA-256 wraps the database key separately for delivery and vendor recovery. Recovery retains the original issuance digest across reissues. The Windows software KSP cannot protect against a compromised privileged host.

## Optional synthetic qualification

On a disposable elevated Windows runner with Windows containers and a compatible Nano Server LTSC 2025 host, run the following after the Release build in a fresh PowerShell session. The optional image download is for QA only. Use a clean test output folder containing no customer files.

```powershell
$env:PRAXIOM_RECOVERY_QUALIFICATION = 'container'
dotnet test Praxiom.Services.Tests -c Release --no-build --filter FullyQualifiedName~WindowsReplacementRecoversAfterSourceCngKeyDeletion
```

The isolated source deletes its delivery key before reissue. A distinct Windows recipient verifies the synthetic licence and reads the SQLCipher database after the container exits. Routine Windows tests exercise both keys locally without Docker.
