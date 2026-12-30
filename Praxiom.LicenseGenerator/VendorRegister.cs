using System.Security.Cryptography;
using System.Text;
using static Praxiom.LicenseGenerator.ProvisioningCommands;

namespace Praxiom.LicenseGenerator;

internal sealed record Customer(string Name, Guid CustomerId, Guid KeyId);

// The encrypted, signed recovery files remain authoritative. The local address book
// only adds display names and pins the two identifiers for subsequent operations.
internal sealed class VendorRegister(string primary, string backup, RSA signer, RSA recovery)
{
    private readonly Dictionary<Guid, ProvisioningPayload> entries = Register(primary, signer, recovery);
    private readonly Dictionary<Guid, ProvisioningPayload> copies = Register(backup, signer, recovery);

    internal bool MissingBackup => entries.Keys.Except(copies.Keys).Any();

    internal static string FriendlyName(string value)
    {
        var name = string.Join(' ', value.Normalize(NormalizationForm.FormKC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length is 0 or > 100 || name.Any(char.IsControl))
            throw new OperatorError("Enter a short customer name.");
        return name;
    }

    internal Customer[] Check(Customer[] known, Func<Guid, string>? label = null, bool repairBackup = false)
    {
        if (known.Any(c => !entries.TryGetValue(c.CustomerId, out var entry) || entry.Data.DatabaseKeyId != c.KeyId)
            || copies.Any(pair => !entries.TryGetValue(pair.Key, out var entry) || pair.Value != entry))
            throw new OperatorError("Missing or conflicting primary records. Restore the correct register before continuing.");

        var customers = known.ToList();
        foreach (var (id, entry) in entries)
        {
            if (customers.All(c => c.CustomerId != id))
            {
                if (label == null) throw new OperatorError("Unlabelled registration. Run Configure Vendor Environment.");
                customers.Add(new(FriendlyName(label(id)), id, entry.Data.DatabaseKeyId));
            }
        }
        if (customers.Select(c => FriendlyName(c.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
            throw new OperatorError("Duplicate customer name. Choose distinct labels.");

        foreach (var (id, entry) in entries)
        {
            if (copies.ContainsKey(id)) continue;
            if (!repairBackup) throw new OperatorError("Missing recovery copy. Run Verify Customer Recovery Archives.");
            StoreVerified(backup, entry, signer, recovery);
            copies.Add(id, entry);
        }
        return customers.ToArray();
    }

    internal (Customer Customer, LicenseContainer Package) Issue(Customer[] known, string name,
        bool reissue, ActivationRequest request, RSA license)
    {
        var customers = Check(known);
        name = FriendlyName(name);
        var existing = customers.SingleOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null && !reissue) throw new OperatorError("Already registered. Choose Reissue Customer Licence.");
        if (entries.Values.Any(e => e.Data.RequestId == request.Data.RequestId && e.Data.CustomerId != existing?.CustomerId))
            throw new OperatorError("Request already registered to another customer.");
        if (reissue)
        {
            if (existing == null) throw new OperatorError("Select an existing customer.");
            return (existing, Provisioning.Reissue(request, existing.CustomerId, existing.KeyId,
                license.ExportPkcs8PrivateKeyPem(), signer, recovery, entries[existing.CustomerId]));
        }

        var id = Guid.NewGuid();
        var issued = Provisioning.Issue(request, id, license.ExportPkcs8PrivateKeyPem(), signer, recovery);
        var keyId = issued.Archive.Data.DatabaseKeyId;
        if (entries.Values.Any(e => e.Data.DatabaseKeyId == keyId))
            throw new OperatorError("Database key ID already registered.");
        StoreVerified(primary, issued.Archive, signer, recovery);
        StoreVerified(backup, issued.Archive, signer, recovery);
        return (new Customer(name, id, keyId), issued.Container);
    }
}
