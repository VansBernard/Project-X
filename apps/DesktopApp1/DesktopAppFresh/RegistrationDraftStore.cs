using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DesktopAppFresh
{
    internal sealed class RegistrationDraft
    {
        public string DealerSlug { get; set; } = string.Empty;
        public string ContractNumber { get; set; } = string.Empty;
        public string CustomerFirstName { get; set; } = string.Empty;
        public string CustomerLastName { get; set; } = string.Empty;
        public string CustomerEmail { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
        public string CustomerAddress { get; set; } = string.Empty;
        public string CustomerCity { get; set; } = string.Empty;
        public string CustomerState { get; set; } = string.Empty;
        public string CustomerCountry { get; set; } = string.Empty;
        public string Manufacturer { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string DeviceSerialNumber { get; set; } = string.Empty;
        public string HardwareFingerprint { get; set; } = string.Empty;
        public string DeviceMacAddress { get; set; } = string.Empty;
        public string DevicePrice { get; set; } = string.Empty;
        public string Currency { get; set; } = string.Empty;
        public string Deposit { get; set; } = string.Empty;
        public string PaymentPlan { get; set; } = "weekly";
        public string InstallmentCount { get; set; } = string.Empty;
        public DateTime? FirstDueDate { get; set; }
    }

    internal static class RegistrationDraftStore
    {
        private static readonly string StoreDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectX",
            "RegistrationDrafts");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ProjectXRegistrationDraft2026");

        public static bool HasDraft(string? dealerSlug, string? directoryOverride = null)
        {
            if (string.IsNullOrWhiteSpace(dealerSlug)) return false;
            try { return File.Exists(GetPath(dealerSlug, directoryOverride)); }
            catch { return false; }
        }

        public static void Save(RegistrationDraft draft, string? directoryOverride = null)
        {
            if (string.IsNullOrWhiteSpace(draft.DealerSlug))
            {
                throw new InvalidOperationException("The signed-in dealer could not be identified. Sign in again before saving this registration.");
            }

            var storeDirectory = string.IsNullOrWhiteSpace(directoryOverride) ? StoreDirectory : directoryOverride;
            Directory.CreateDirectory(storeDirectory);
            var path = GetPath(draft.DealerSlug, storeDirectory);
            var temporaryPath = path + ".tmp";
            var json = JsonSerializer.Serialize(draft);
            var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);

            try
            {
                File.WriteAllBytes(temporaryPath, encrypted);
                File.Move(temporaryPath, path, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        public static bool TryLoad(string? dealerSlug, out RegistrationDraft? draft, string? directoryOverride = null)
        {
            draft = null;
            if (string.IsNullOrWhiteSpace(dealerSlug))
            {
                return false;
            }

            try
            {
                var path = GetPath(dealerSlug, directoryOverride);
                if (!File.Exists(path))
                {
                    return false;
                }

                var encrypted = File.ReadAllBytes(path);
                var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser));
                draft = JsonSerializer.Deserialize<RegistrationDraft>(json);
                return draft != null
                    && string.Equals(draft.DealerSlug, dealerSlug, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                draft = null;
                return false;
            }
        }

        public static void Clear(string? dealerSlug, string? directoryOverride = null)
        {
            if (string.IsNullOrWhiteSpace(dealerSlug))
            {
                return;
            }

            try
            {
                var path = GetPath(dealerSlug, directoryOverride);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // A stale draft is harmless once the saved registration context is valid.
            }
        }

        private static string GetPath(string dealerSlug, string? directoryOverride = null)
        {
            var normalizedSlug = dealerSlug.Trim().ToLowerInvariant();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedSlug)));
            var storeDirectory = string.IsNullOrWhiteSpace(directoryOverride) ? StoreDirectory : directoryOverride;
            return Path.Combine(storeDirectory, $"registration-{hash}.dat");
        }
    }
}
