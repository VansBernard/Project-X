using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopAppFresh;

namespace DesktopAppFresh.Tests
{
    internal static class LicenseCacheVoucherTests
    {
        public static void Run(RSA rsa, DateTime now)
        {
            var previousCachePath = Environment.GetEnvironmentVariable("PROJECTX_LICENSE_CACHE_PATH");
            var cachePath = Path.Combine(Path.GetTempPath(), $"projectx-license-cache-test-{Guid.NewGuid():N}.json");
            Environment.SetEnvironmentVariable("PROJECTX_LICENSE_CACHE_PATH", cachePath);

            try
            {
                const string deviceId = "11111111-1111-4111-8111-111111111111";
                const string contractId = "22222222-2222-4222-8222-222222222222";
                const string fingerprint = "fp-cache-test-device";
                const string firstKey = "ABCD-2345-EFGH";
                const string secondKey = "JKLM-5678-NPQR";

                var first = CreateVoucher(rsa, "license-1", deviceId, contractId, firstKey, fingerprint, 1, 7, now);
                var second = CreateVoucher(rsa, "license-2", deviceId, contractId, secondKey, fingerprint, 2, 7, now);
                Assert(LicenseCache.SaveOfflineVoucher(first), "sequence 1 voucher must be stored in the protected cache");
                Assert(LicenseCache.SaveOfflineVoucher(second), "sequence 2 voucher must be stored in the protected cache");

                var cachedSecond = LicenseCache.FindLicense(deviceId, contractId, secondKey)!;
                var secondSignature = Verify(rsa, cachedSecond, deviceId, contractId, fingerprint, now);
                Assert(secondSignature.Valid, "cached sequence 2 voucher signature must verify offline");
                var outOfOrder = LicenseCache.RedeemTemporaryVoucher(cachedSecond, now, now.AddDays(2));
                Assert(outOfOrder.Status == TemporaryVoucherRedemptionStatus.OutOfOrder && outOfOrder.ExpectedSequence == 1,
                    "sequence 2 must be rejected while sequence 1 has not been accepted");

                var cachedFirst = LicenseCache.FindLicense(deviceId, contractId, firstKey)!;
                Assert(Verify(rsa, cachedFirst, deviceId, contractId, fingerprint, now).Valid,
                    "cached sequence 1 voucher signature must verify offline");
                var firstAccepted = LicenseCache.RedeemTemporaryVoucher(cachedFirst, now, now.AddDays(2));
                Assert(firstAccepted.Status == TemporaryVoucherRedemptionStatus.Accepted
                    && firstAccepted.ExpectedSequence == 2
                    && firstAccepted.AccessUntilUtc == now.AddDays(9),
                    "weekly voucher must add seven days after the remaining two days");

                var secondAccepted = LicenseCache.RedeemTemporaryVoucher(cachedSecond, now.AddHours(1), now.AddDays(2));
                Assert(secondAccepted.Status == TemporaryVoucherRedemptionStatus.Accepted
                    && secondAccepted.ExpectedSequence == 3
                    && secondAccepted.AccessUntilUtc == now.AddDays(16),
                    "the next weekly voucher must stack seven days onto the current credit expiry");
                Assert(LicenseCache.HasActiveTemporaryAccess(deviceId, contractId, now),
                    "accepted temporary credit must remain active after it is cached");
                Assert(!LicenseCache.HasActiveTemporaryAccess(deviceId, contractId, now.AddDays(16)),
                    "temporary access must end at the persisted credit expiry");
            }
            finally
            {
                Environment.SetEnvironmentVariable("PROJECTX_LICENSE_CACHE_PATH", previousCachePath);
                TryDelete(cachePath);
                TryDelete(cachePath + ".tmp");
            }
        }

        private static LicenseData CreateVoucher(
            RSA rsa,
            string id,
            string deviceId,
            string contractId,
            string key,
            string fingerprint,
            int sequenceNumber,
            int durationDays,
            DateTime issuedAt)
        {
            var normalizedKey = key.Replace("-", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
            var payload = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["algorithm"] = "RSA-SHA256",
                ["contractId"] = contractId,
                ["deviceId"] = deviceId,
                ["durationDays"] = durationDays,
                ["hardwareFingerprint"] = fingerprint,
                ["issuedAt"] = issuedAt.ToString("O"),
                ["keyId"] = "test-key",
                ["licenseId"] = id,
                ["licenseKeyHash"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedKey))).ToLowerInvariant(),
                ["licenseType"] = "temporary",
                ["sequenceNumber"] = sequenceNumber
            };
            var json = JsonSerializer.Serialize(payload);
            var signature = rsa.SignData(Encoding.UTF8.GetBytes(json), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var document = JsonDocument.Parse(json);
            return new LicenseData
            {
                Id = id,
                DeviceId = deviceId,
                ContractId = contractId,
                LicenseType = "temporary",
                IssuedAt = issuedAt,
                SignedPayload = document.RootElement.Clone(),
                Signature = Convert.ToBase64String(signature)
            };
        }

        private static LocalLicenseVerificationResult Verify(
            RSA rsa,
            LicenseData license,
            string deviceId,
            string contractId,
            string fingerprint,
            DateTime now)
        {
            return LicenseVerifier.Verify(
                license.SignedPayload!.Value,
                license.Signature!,
                deviceId,
                contractId,
                fingerprint,
                now);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
