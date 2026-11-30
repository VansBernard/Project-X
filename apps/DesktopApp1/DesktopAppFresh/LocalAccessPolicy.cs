using System;
using System.Text.Json;

namespace DesktopAppFresh
{
    public static class LocalAccessPolicy
    {
        public static bool ShouldOpenLockScreen(string? deviceId, string? contractId, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(contractId))
            {
                return false;
            }

            if (PermanentReleaseCache.IsReleased(deviceId, contractId))
            {
                return false;
            }

            var timeValidation = AntiTamperingService.ValidateAndRecord();
            if (!timeValidation.IsValid)
            {
                return true;
            }

            nowUtc = timeValidation.CurrentUtc;

            if (RecoveryCache.FindActive(deviceId, nowUtc) != null)
            {
                return false;
            }

            if (LicenseCache.HasActiveTemporaryAccess(deviceId, contractId, nowUtc))
            {
                return false;
            }

            var hasExpiredSignedTemporaryLicense = false;
            foreach (var license in LicenseCache.GetCachedLicenses(deviceId, contractId))
            {
                // Pending registration vouchers do not include the usable license key.
                // They are signed, but must not be treated as active access.
                if (string.IsNullOrWhiteSpace(license.LicenseKey)
                    || license.SignedPayload == null
                    || string.IsNullOrWhiteSpace(license.Signature))
                {
                    continue;
                }

                // Temporary voucher validity is earned when the user redeems it;
                // an active signed voucher alone must not grant the credit twice.
                if (string.Equals(license.LicenseType, "temporary", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var verification = LicenseVerifier.Verify(
                        license.SignedPayload.Value,
                        license.Signature,
                        deviceId,
                        contractId,
                        trustedNowUtc: nowUtc);
                    if (verification.Valid)
                    {
                        return false;
                    }

                    if (verification.SignatureValid
                        && verification.Issued
                        && verification.HardwareBound
                        && !verification.NotExpired
                        && IsExpiredTemporaryPayload(license.SignedPayload.Value, nowUtc))
                    {
                        hasExpiredSignedTemporaryLicense = true;
                    }
                }
                catch
                {
                    // Malformed cache entries never grant offline access.
                }
            }

            if (hasExpiredSignedTemporaryLicense)
            {
                return true;
            }

            var snapshot = AuthService.GetRegistrationSnapshot();
            if (snapshot == null
                || !string.Equals(snapshot.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(snapshot.ContractId, contractId, StringComparison.OrdinalIgnoreCase)
                || !snapshot.FirstDueDate.HasValue)
            {
                // A registered device with an incomplete or mismatched local snapshot
                // must not fall through to dashboard access.
                return true;
            }

            var firstDueUtc = snapshot.FirstDueDate.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(snapshot.FirstDueDate.Value, DateTimeKind.Utc)
                : snapshot.FirstDueDate.Value.ToUniversalTime();
            return firstDueUtc <= nowUtc;
        }

        private static bool IsExpiredTemporaryPayload(JsonElement payload, DateTime nowUtc)
        {
            if (!payload.TryGetProperty("licenseType", out var typeElement)
                || !string.Equals(typeElement.GetString(), "temporary", StringComparison.OrdinalIgnoreCase)
                || !payload.TryGetProperty("expiresAt", out var expiryElement)
                || expiryElement.ValueKind != JsonValueKind.String
                || !DateTime.TryParse(
                    expiryElement.GetString(),
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out var expiry))
            {
                return false;
            }

            var expiryUtc = expiry.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(expiry, DateTimeKind.Utc)
                : expiry.ToUniversalTime();
            return expiryUtc <= nowUtc;
        }
    }
}
