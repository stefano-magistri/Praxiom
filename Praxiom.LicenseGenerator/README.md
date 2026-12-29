# Offline provisioning v1

This tool creates and verifies a **new customer** package. Use a separate working directory outside the checkout. Keep the resulting files away from the installed application. The current installer and application still consume raw DIOL1 licences. These commands do not activate a licence, write DPAPI storage, open a database or replace an installed key.

## Operator procedure

1. On the target Windows machine run the following from an elevated terminal. Use the intended account for the licence. The signed request contains the machine ID, username and public key. Treat it as private customer information. Keep the named CNG key on that machine.

   ```text
   Praxiom.LicenseGenerator activation-request --allowed-username "MACHINE\user" --output activation-request.json
   ```

2. On a trusted offline vendor machine, verify the customer's identity, machine and account. Confirm the printed SHA-256 through an independently authenticated channel. Proof of key possession alone does not establish customer identity. Assign one stable UUID to the customer in the vendor register. Check that this is a first issuance. Use the existing licence signer, a separate RSA provisioning signer and an independently verified recovery public key. New RSA roles require at least 3072 bits. Public PEM inputs must contain one SubjectPublicKeyInfo PUBLIC KEY. Keep the recovery private key offline and separate from the issuing machine.

   ```text
   Praxiom.LicenseGenerator provision --request activation-request.json --request-sha256 <confirmed-hex> --customer-id <uuid> --private-key <licence.pem> --provisioning-key <signer.pem> --recovery-public-key <recovery-public.pem> --archive-directory <existing-vendor-directory> --output license.dat
   ```

3. The vendor retains the signed, encrypted `<uuid>.recovery` archive and a copy of the issued package. Back them up separately from the recovery private key. Record the database key UUID. Verify custody before distribution. Only send the customer the package. Files are created exclusively, archive first. If a write fails, retain all outputs and reconcile against the vendor register. Never change directories or customer IDs to bypass a collision. This tool cannot perform renewal, reissue, recovery or conversion.
4. On the original Windows machine, elevated, use an independently trusted provisioning public key and customer UUID. The username is the expected licensed account, which can differ from the elevated operator.

   ```text
   Praxiom.LicenseGenerator verify-provisioning --license-file license.dat --customer-id <uuid> --allowed-username "MACHINE\user" --provisioning-public-key <signer-public.pem>
   ```

## Format and trust

The UTF-8 JSON container has `containerVersion` 1. Its `license` and `provisioning` objects are separately serializable. The original DIOL1 signature authenticates the licence claims. The RSA-PSS/SHA-256 provisioning signature binds the digest of the entire licence object (including both UUIDs), delivery purpose, request, recipient public-key fingerprint, algorithm, version and ciphertext. Verify both before trusting the association. V1 signatures use the domain, LF and the typed System.Text.Json UTF-8 representation in declaration order. Preserve this representation for future readers.

A fresh random 32-byte database key is wrapped twice with RSA-OAEP SHA-256. The recovery envelope has a distinct purpose and cannot be used as a delivery envelope. Machine key protection uses the Windows software KSP. It does not defend against a compromised privileged host. Restrict access to private PEM files, request files and archives. Neither the vendor register nor the offline key backup can be reconstructed from a lost customer machine.
