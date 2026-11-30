using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopAppFresh;

namespace DesktopAppFresh.Tests
{
    internal static class LicenseVerifierTests
    {
        public static void Run()
        {
            var previousKey = Environment.GetEnvironmentVariable("PROJECTX_LICENSE_PUBLIC_KEY_BASE64");
            using var rsa = RSA.Create(2048);
            Environment.SetEnvironmentVariable(
                "PROJECTX_LICENSE_PUBLIC_KEY_BASE64",
                Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));

            try
            {
                var now = DateTime.UtcNow;
                var temporary = CreatePayload("temporary", now, now.AddHours(1));
                Assert(Verify(rsa, temporary, now).Valid, "a signed temporary license with expiry must be accepted");

                var offlineTemporary = CreatePayload("temporary", now.AddMinutes(-2), now.AddHours(1));
                offlineTemporary["hardwareFingerprint"] = "fp-offline-test-device";
                var normalizedOfflineKey = "ABCD2345EFGH";
                offlineTemporary["licenseKeyHash"] = Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(normalizedOfflineKey))).ToLowerInvariant();
                var offlineTemporaryResult = Verify(rsa, offlineTemporary, now, "fp-offline-test-device");
                Assert(offlineTemporaryResult.Valid
                    && offlineTemporaryResult.SignatureValid
                    && offlineTemporaryResult.HardwareBound
                    && offlineTemporaryResult.NotExpired,
                    "an activated temporary license must verify offline with its signed key and hardware bindings");

                var creditVoucherResult = VerifySequencedCreditVoucher(rsa, now);
                Assert(creditVoucherResult.Valid && creditVoucherResult.NotExpired,
                    "a sequenced duration voucher without a fixed calendar expiry must verify offline");

                var temporaryWithoutExpiry = CreatePayload("temporary", now, null);
                var missingExpiry = Verify(rsa, temporaryWithoutExpiry, now);
                Assert(missingExpiry.SignatureValid && !missingExpiry.Valid, "a temporary license without expiry must be rejected");

                var permanent = CreatePayload("permanent", now, null);
                Assert(Verify(rsa, permanent, now).Valid, "a signed permanent license without expiry must be accepted");

                var unsupported = CreatePayload("unlimited", now, null);
                var unsupportedType = Verify(rsa, unsupported, now);
                Assert(unsupportedType.SignatureValid && !unsupportedType.Valid, "an unsupported signed license type must be rejected");

                var expired = CreatePayload("temporary", now.AddHours(-2), now.AddHours(-1));
                var expiredResult = Verify(rsa, expired, now);
                Assert(expiredResult.SignatureValid && !expiredResult.NotExpired && !expiredResult.Valid, "an expired temporary license must be rejected");

                VerifyLicenseKeyBinding();
                LicenseCacheVoucherTests.Run(rsa, now);
                Console.WriteLine("DESKTOP_LICENSE_CACHE_VOUCHER_TESTS_OK");
            }
            finally
            {
                Environment.SetEnvironmentVariable("PROJECTX_LICENSE_PUBLIC_KEY_BASE64", previousKey);
            }
        }

        private static void VerifyLicenseKeyBinding()
        {
            const string licenseKey = "ABCD-2345-EFGH";
            var normalizedKey = licenseKey.Replace("-", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
            var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedKey))).ToLowerInvariant();
            using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new { licenseKeyHash = keyHash }));
            var license = new LicenseData { SignedPayload = payload.RootElement.Clone() };

            Assert(LicenseCache.LicenseKeyMatchesSignedPayload(license, "abcd 2345 efgh"), "entered license key must match its signed hash after normalization");
            Assert(!LicenseCache.LicenseKeyMatchesSignedPayload(license, "ABCD-2345-XXXX"), "a different key must not match the signed payload hash");
        }

        private static SortedDictionary<string, string> CreatePayload(string licenseType, DateTime issuedAt, DateTime? expiresAt)
        {
            var payload = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["algorithm"] = "RSA-SHA256",
                ["contractId"] = "22222222-2222-4222-8222-222222222222",
                ["deviceId"] = "11111111-1111-4111-8111-111111111111",
                ["issuedAt"] = issuedAt.ToString("O"),
                ["keyId"] = "test-key",
                ["licenseType"] = licenseType
            };

            if (expiresAt.HasValue)
            {
                payload["expiresAt"] = expiresAt.Value.ToString("O");
            }

            return payload;
        }

        private static LocalLicenseVerificationResult Verify(
            RSA rsa,
            SortedDictionary<string, string> payload,
            DateTime now,
            string? expectedHardwareFingerprint = null)
        {
            var json = JsonSerializer.Serialize(payload);
            var signature = rsa.SignData(Encoding.UTF8.GetBytes(json), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var document = JsonDocument.Parse(json);
            return LicenseVerifier.Verify(
                document.RootElement,
                Convert.ToBase64String(signature),
                "11111111-1111-4111-8111-111111111111",
                "22222222-2222-4222-8222-222222222222",
                expectedHardwareFingerprint,
                trustedNowUtc: now);
        }

        private static LocalLicenseVerificationResult VerifySequencedCreditVoucher(RSA rsa, DateTime now)
        {
            var payload = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["algorithm"] = "RSA-SHA256",
                ["contractId"] = "22222222-2222-4222-8222-222222222222",
                ["deviceId"] = "11111111-1111-4111-8111-111111111111",
                ["durationDays"] = 7,
                ["hardwareFingerprint"] = "fp-offline-test-device",
                ["issuedAt"] = now.AddMinutes(-2).ToString("O"),
                ["keyId"] = "test-key",
                ["licenseKeyHash"] = new string('a', 64),
                ["licenseType"] = "temporary",
                ["payloadVersion"] = 2,
                ["sequenceNumber"] = 1
            };
            var json = JsonSerializer.Serialize(payload);
            var signature = rsa.SignData(Encoding.UTF8.GetBytes(json), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var document = JsonDocument.Parse(json);
            return LicenseVerifier.Verify(
                document.RootElement,
                Convert.ToBase64String(signature),
                "11111111-1111-4111-8111-111111111111",
                "22222222-2222-4222-8222-222222222222",
                "fp-offline-test-device",
                now);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
