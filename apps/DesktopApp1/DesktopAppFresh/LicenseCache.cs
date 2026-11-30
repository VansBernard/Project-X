using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DesktopAppFresh
{
    public enum TemporaryVoucherRedemptionStatus
    {
        Accepted,
        OutOfOrder,
        AlreadyAccepted,
        InvalidVoucher,
        SaveFailed
    }

    public sealed class TemporaryVoucherRedemptionResult
    {
        public TemporaryVoucherRedemptionStatus Status { get; init; }
        public int ExpectedSequence { get; init; }
        public DateTime? AccessUntilUtc { get; init; }
    }

    public static class LicenseCache
    {
        private static string CacheFilePath
        {
            get
            {
#if DEBUG
                var testPath = Environment.GetEnvironmentVariable("PROJECTX_LICENSE_CACHE_PATH");
                if (!string.IsNullOrWhiteSpace(testPath)) return Path.GetFullPath(testPath);
#endif
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ProjectX",
                    "licenses.json");
            }
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ProjectXLicenseCacheEntropy2026");

        public static LicenseData? FindLicense(string deviceId, string contractId, string licenseKey)
        {
            var normalizedKey = NormalizeLicenseKey(licenseKey);
            var enteredKeyHash = HashLicenseKey(normalizedKey);
            var cached = LoadCache();
            var entry = cached.FirstOrDefault(item =>
                string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.ContractId, contractId, StringComparison.OrdinalIgnoreCase) &&
                (!string.IsNullOrWhiteSpace(item.LicenseKeyHash)
                    ? string.Equals(item.LicenseKeyHash, enteredKeyHash, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(NormalizeLicenseKey(item.LicenseKey), normalizedKey, StringComparison.OrdinalIgnoreCase)));

            var license = entry?.ToLicenseData();
            if (license?.SignedPayload is not JsonElement signedPayload
                || !signedPayload.TryGetProperty("licenseKeyHash", out var signedKeyHash)
                || signedKeyHash.ValueKind != JsonValueKind.String
                || !string.Equals(signedKeyHash.GetString(), enteredKeyHash, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return license;
        }

        public static bool LicenseKeysMatch(string? first, string? second)
        {
            return !string.IsNullOrWhiteSpace(first)
                && !string.IsNullOrWhiteSpace(second)
                && string.Equals(NormalizeLicenseKey(first), NormalizeLicenseKey(second), StringComparison.OrdinalIgnoreCase);
        }

        public static bool LicenseKeyMatchesSignedPayload(LicenseData? license, string? licenseKey)
        {
            if (license?.SignedPayload is not JsonElement signedPayload
                || string.IsNullOrWhiteSpace(licenseKey)
                || !signedPayload.TryGetProperty("licenseKeyHash", out var hashElement)
                || hashElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var expectedHash = HashLicenseKey(NormalizeLicenseKey(licenseKey));
            return string.Equals(hashElement.GetString(), expectedHash, StringComparison.OrdinalIgnoreCase);
        }

        public static LicenseData? FindLatestActiveLicense(string deviceId, string? contractId)
        {
            var cached = LoadCache();
            var candidates = cached.Where(item =>
                string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(contractId) || string.Equals(item.ContractId, contractId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var permanent = candidates.FirstOrDefault(item => string.Equals(item.LicenseType, "permanent", StringComparison.OrdinalIgnoreCase));
            if (permanent != null)
            {
                return permanent.ToLicenseData();
            }

            var temporary = candidates
                .Where(item => item.ExpiresAt == null || item.ExpiresAt > AntiTamperingService.GetTrustedUtcNow())
                .OrderByDescending(item => item.ExpiresAt ?? DateTime.MaxValue)
                .FirstOrDefault();

            return temporary?.ToLicenseData();
        }

        public static IReadOnlyList<LicenseData> GetCachedLicenses(string deviceId, string? contractId)
        {
            var licenses = new List<LicenseData>();
            foreach (var item in LoadCache().Where(item =>
                string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(contractId) || string.Equals(item.ContractId, contractId, StringComparison.OrdinalIgnoreCase))))
            {
                try
                {
                    licenses.Add(item.ToLicenseData());
                }
                catch
                {
                    // Ignore malformed entries; callers verify each remaining signed payload.
                }
            }

            return licenses;
        }
        private static string NormalizeLicenseKey(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : value.Replace("-", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
        }

        public static bool SaveLicense(LicenseData license)
        {
            if (license == null || license.SignedPayload == null || string.IsNullOrWhiteSpace(license.Signature)
                || !LicenseKeyMatchesSignedPayload(license, license.LicenseKey))
            {
                return false;
            }

            var cached = LoadCache();
            var payloadJson = JsonSerializer.Serialize(license.SignedPayload.Value, JsonOptions);
            var entry = cached.FirstOrDefault(item =>
                string.Equals(item.Id, license.Id, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(item.DeviceId, license.DeviceId, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(item.ContractId, license.ContractId, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(item.LicenseKey, license.LicenseKey, StringComparison.OrdinalIgnoreCase)));

            if (entry == null)
            {
                entry = new CachedLicense();
                cached.Add(entry);
            }

            entry.Id = license.Id;
            entry.DeviceId = license.DeviceId ?? string.Empty;
            entry.ContractId = license.ContractId ?? string.Empty;
            entry.LicenseKey = license.LicenseKey ?? string.Empty;
            entry.LicenseType = license.LicenseType ?? "temporary";
            entry.SignedPayloadJson = payloadJson;
            entry.Signature = license.Signature;
            entry.IssuedAt = license.IssuedAt;
            entry.ExpiresAt = license.ExpiresAt;
            entry.SequenceNumber = ReadPositiveInt(license.SignedPayload.Value, "sequenceNumber");
            entry.DurationDays = ReadPositiveInt(license.SignedPayload.Value, "durationDays");
            entry.CachedAt = DateTime.UtcNow;

            return SaveCache(cached);
        }

        public static bool SaveOfflineVoucher(LicenseData license)
        {
            if (license?.SignedPayload == null || string.IsNullOrWhiteSpace(license.Signature)
                || !license.SignedPayload.Value.TryGetProperty("licenseKeyHash", out var hashElement)
                || string.IsNullOrWhiteSpace(hashElement.GetString()))
            {
                return false;
            }

            var cached = LoadCache();
            var entry = cached.FirstOrDefault(item => string.Equals(item.Id, license.Id, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                entry = new CachedLicense();
                cached.Add(entry);
            }

            entry.Id = license.Id;
            entry.DeviceId = license.DeviceId ?? string.Empty;
            entry.ContractId = license.ContractId ?? string.Empty;
            entry.LicenseKey = string.Empty;
            entry.LicenseKeyHash = hashElement.GetString()!;
            entry.LicenseType = license.LicenseType ?? "temporary";
            entry.SignedPayloadJson = JsonSerializer.Serialize(license.SignedPayload.Value, JsonOptions);
            entry.Signature = license.Signature;
            entry.IssuedAt = license.IssuedAt;
            entry.ExpiresAt = license.ExpiresAt;
            entry.SequenceNumber = ReadPositiveInt(license.SignedPayload.Value, "sequenceNumber");
            entry.DurationDays = ReadPositiveInt(license.SignedPayload.Value, "durationDays");
            entry.CachedAt = DateTime.UtcNow;
            return SaveCache(cached);
        }

        public static TemporaryVoucherRedemptionResult RedeemTemporaryVoucher(
            LicenseData license,
            DateTime nowUtc,
            DateTime? initialAccessUntilUtc)
        {
            if (license?.SignedPayload == null
                || !string.Equals(license.LicenseType, "temporary", StringComparison.OrdinalIgnoreCase))
            {
                return new TemporaryVoucherRedemptionResult { Status = TemporaryVoucherRedemptionStatus.InvalidVoucher };
            }

            var sequenceNumber = ReadPositiveInt(license.SignedPayload.Value, "sequenceNumber");
            var durationDays = ReadPositiveInt(license.SignedPayload.Value, "durationDays");
            if (!sequenceNumber.HasValue || !durationDays.HasValue)
            {
                return new TemporaryVoucherRedemptionResult { Status = TemporaryVoucherRedemptionStatus.InvalidVoucher };
            }

            var cached = LoadCache();
            var entry = cached.FirstOrDefault(item =>
                string.Equals(item.Id, license.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.DeviceId, license.DeviceId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.ContractId, license.ContractId, StringComparison.OrdinalIgnoreCase));
            if (entry == null || entry.SequenceNumber != sequenceNumber || entry.DurationDays != durationDays)
            {
                return new TemporaryVoucherRedemptionResult { Status = TemporaryVoucherRedemptionStatus.InvalidVoucher };
            }

            var matchingEntries = cached.Where(item =>
                string.Equals(item.DeviceId, license.DeviceId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.ContractId, license.ContractId, StringComparison.OrdinalIgnoreCase)).ToList();
            var latestAccepted = matchingEntries
                .Where(item => item.AcceptedSequenceNumber.HasValue && item.AccessUntilUtc.HasValue)
                .OrderByDescending(item => item.AcceptedSequenceNumber)
                .FirstOrDefault();
            var expectedSequence = TemporaryVoucherCreditPolicy.GetNextExpectedSequence(
                matchingEntries.Where(item => item.AcceptedSequenceNumber.HasValue)
                    .Select(item => item.AcceptedSequenceNumber!.Value));

            if (entry.AcceptedAtUtc.HasValue)
            {
                return new TemporaryVoucherRedemptionResult
                {
                    Status = TemporaryVoucherRedemptionStatus.AlreadyAccepted,
                    ExpectedSequence = expectedSequence,
                    AccessUntilUtc = latestAccepted?.AccessUntilUtc
                };
            }

            if (!TemporaryVoucherCreditPolicy.CanAcceptSequence(sequenceNumber.Value, expectedSequence))
            {
                return new TemporaryVoucherRedemptionResult
                {
                    Status = TemporaryVoucherRedemptionStatus.OutOfOrder,
                    ExpectedSequence = expectedSequence,
                    AccessUntilUtc = latestAccepted?.AccessUntilUtc
                };
            }

            var now = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
            var accessUntil = TemporaryVoucherCreditPolicy.CalculateAccessUntilUtc(
                now,
                latestAccepted?.AccessUntilUtc,
                initialAccessUntilUtc,
                durationDays.Value);
            entry.AcceptedAtUtc = now;
            entry.AcceptedSequenceNumber = sequenceNumber;
            entry.AccessUntilUtc = accessUntil;

            if (!SaveCache(cached))
            {
                entry.AcceptedAtUtc = null;
                entry.AcceptedSequenceNumber = null;
                entry.AccessUntilUtc = null;
                return new TemporaryVoucherRedemptionResult
                {
                    Status = TemporaryVoucherRedemptionStatus.SaveFailed,
                    ExpectedSequence = expectedSequence
                };
            }

            return new TemporaryVoucherRedemptionResult
            {
                Status = TemporaryVoucherRedemptionStatus.Accepted,
                ExpectedSequence = expectedSequence + 1,
                AccessUntilUtc = accessUntil
            };
        }

        public static DateTime? GetTemporaryAccessUntilUtc(string deviceId, string? contractId)
        {
            var latestAccepted = LoadCache()
                .Where(item => item.AcceptedSequenceNumber.HasValue && item.AccessUntilUtc.HasValue
                    && string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(contractId) || string.Equals(item.ContractId, contractId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(item => item.AcceptedSequenceNumber)
                .FirstOrDefault();
            return latestAccepted?.AccessUntilUtc;
        }

        public static bool HasActiveTemporaryAccess(string deviceId, string? contractId, DateTime nowUtc)
        {
            var accessUntil = GetTemporaryAccessUntilUtc(deviceId, contractId);
            var now = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
            return accessUntil.HasValue && accessUntil.Value > now;
        }

        private static List<CachedLicense> LoadCache()
        {
            try
            {
                if (!File.Exists(CacheFilePath))
                {
                    EnsureCacheDirectoryExists();
                    return new List<CachedLicense>();
                }

                var encrypted = File.ReadAllBytes(CacheFilePath);
                var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser));
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new List<CachedLicense>();
                }

                return JsonSerializer.Deserialize<List<CachedLicense>>(json, JsonOptions) ?? new List<CachedLicense>();
            }
            catch
            {
                // A cache which cannot be authenticated and decrypted must never
                // be trusted as a license source. The user can re-sync online.
                return new List<CachedLicense>();
            }
        }

        private static bool SaveCache(List<CachedLicense> cache)
        {
            string? temporaryPath = null;
            try
            {
                EnsureCacheDirectoryExists();
                var json = JsonSerializer.Serialize(cache, JsonOptions);
                var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
                temporaryPath = CacheFilePath + ".tmp";
                File.WriteAllBytes(temporaryPath, encrypted);
                if (File.Exists(CacheFilePath))
                {
                    File.Replace(temporaryPath, CacheFilePath, null);
                }
                else
                {
                    File.Move(temporaryPath, CacheFilePath);
                }
                return true;
            }
            catch
            {
                try
                {
                    if (temporaryPath != null && File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
                catch { }
                return false;
            }
        }

        private static string HashLicenseKey(string normalizedKey)
        {
            var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalizedKey));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        private static int? ReadPositiveInt(JsonElement payload, string name)
        {
            return payload.TryGetProperty(name, out var element)
                && element.ValueKind == JsonValueKind.Number
                && element.TryGetInt32(out var value)
                && value > 0
                    ? value
                    : null;
        }

        private static void EnsureCacheDirectoryExists()
        {
            var directory = Path.GetDirectoryName(CacheFilePath);
            if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        private sealed class CachedLicense
        {
            public string Id { get; set; } = string.Empty;
            public string DeviceId { get; set; } = string.Empty;
            public string ContractId { get; set; } = string.Empty;
            public string LicenseKey { get; set; } = string.Empty;
            public string LicenseKeyHash { get; set; } = string.Empty;
            public string LicenseType { get; set; } = string.Empty;
            public string SignedPayloadJson { get; set; } = string.Empty;
            public string Signature { get; set; } = string.Empty;
            public DateTime? IssuedAt { get; set; }
            public DateTime? ExpiresAt { get; set; }
            public int? SequenceNumber { get; set; }
            public int? DurationDays { get; set; }
            public int? AcceptedSequenceNumber { get; set; }
            public DateTime? AcceptedAtUtc { get; set; }
            public DateTime? AccessUntilUtc { get; set; }
            public DateTime CachedAt { get; set; }

            public LicenseData ToLicenseData()
            {
                using var document = JsonDocument.Parse(SignedPayloadJson);
                return new LicenseData
                {
                    Id = Id,
                    LicenseKey = LicenseKey,
                    LicenseType = LicenseType,
                    IssuedAt = IssuedAt,
                    ExpiresAt = ExpiresAt,
                    DeviceId = DeviceId,
                    ContractId = ContractId,
                    SignedPayload = document.RootElement.Clone(),
                    Signature = Signature
                };
            }
        }
    }
}
