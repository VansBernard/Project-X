using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DesktopAppFresh
{
    internal static class RegistrationRecoveryStore
    {
        private static readonly string StorePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectX",
            "registration-recovery.dat");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ProjectXRegistrationRecovery2026");

        public static bool Exists => File.Exists(StorePath);

        public static void Save(DashboardSnapshot snapshot)
        {
            var directory = Path.GetDirectoryName(StorePath)!;
            Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(snapshot);
            var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
            var temporaryPath = StorePath + ".tmp";

            try
            {
                File.WriteAllBytes(temporaryPath, encrypted);
                File.Move(temporaryPath, StorePath, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        public static bool TryLoad(out DashboardSnapshot? snapshot)
        {
            snapshot = null;
            try
            {
                if (!File.Exists(StorePath))
                {
                    return false;
                }

                var encrypted = File.ReadAllBytes(StorePath);
                var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser));
                snapshot = JsonSerializer.Deserialize<DashboardSnapshot>(json);
                return snapshot != null;
            }
            catch
            {
                snapshot = null;
                return false;
            }
        }
    }
}
