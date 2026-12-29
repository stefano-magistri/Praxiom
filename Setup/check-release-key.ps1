# Exact UTF-8 compatibility with the v_0.9.0 default (2fb3212). This public
# fingerprint prevents accidental changes. It cannot make an exposed key secret.
$ErrorActionPreference = 'Stop'
$key = $env:PRAXIOM_ENCRYPTION_KEY
if ([string]::IsNullOrWhiteSpace($key)) {
    throw 'The required release database encryption secret is missing or blank.'
}
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $digest = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))
    if ([BitConverter]::ToString($digest).Replace('-', '') -cne 'D4524DC7A0BBDF9342670D4206850D7DC545503D5624F0AEB4B5E36E5FB007E5') {
        throw 'The release database encryption secret is incompatible with historical databases.'
    }
} finally {
    $sha.Dispose()
}
