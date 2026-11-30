using System;
using System.Diagnostics;
using System.Reflection;
using DesktopAppFresh;

namespace DesktopAppFresh.Tests
{
    internal static class RegistrationDraftStoreTests
    {
        public static void Run()
        {
            VerifyStartupResumePolicy();
            var dealerSlug = $"qa-draft-{Guid.NewGuid():N}";
            var testDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ProjectX-QA-{Guid.NewGuid():N}");
            try
            {
                var expected = new RegistrationDraft
                {
                    DealerSlug = dealerSlug,
                    ContractNumber = "PX-QA-RESUME-001",
                    CustomerFirstName = "QA Customer",
                    CustomerEmail = "qa@example.invalid",
                    DeviceSerialNumber = "PC-QA-DEVICE-001",
                    HardwareFingerprint = "qa-hardware-fingerprint",
                    PaymentPlan = "monthly",
                    InstallmentCount = "12",
                    FirstDueDate = new DateTime(2026, 12, 15)
                };

                RegistrationDraftStore.Save(expected, testDirectory);
                if (!RegistrationDraftStore.HasDraft(dealerSlug, testDirectory))
                    throw new InvalidOperationException("The encrypted registration draft was not saved.");

                if (!RegistrationDraftStore.TryLoad(dealerSlug, out var restored, testDirectory) || restored == null)
                    throw new InvalidOperationException("The encrypted registration draft could not be loaded by its Windows user.");

                if (!MatchesExpectedValues(restored))
                    throw new InvalidOperationException("Registration draft values changed during save and restore.");

                VerifyDraftInNewProcess(testDirectory, dealerSlug);

                RegistrationDraftStore.Clear(dealerSlug, testDirectory);
                if (RegistrationDraftStore.HasDraft(dealerSlug, testDirectory))
                    throw new InvalidOperationException("The completed registration draft was not cleared.");
            }
            finally
            {
                RegistrationDraftStore.Clear(dealerSlug, testDirectory);
                if (System.IO.Directory.Exists(testDirectory)) System.IO.Directory.Delete(testDirectory, true);
            }

            Console.WriteLine("REGISTRATION_DRAFT_STORE_TESTS_OK");
        }

        private static void VerifyStartupResumePolicy()
        {
            if (!RegistrationDraftStartupPolicy.ShouldResumeDraft(true, true, false, false))
                throw new InvalidOperationException("Startup must resume a saved draft when registration has not completed.");
            if (!RegistrationDraftStartupPolicy.ShouldResumeDraft(true, true, true, false))
                throw new InvalidOperationException("Startup must resume a saved draft when local registration data is incomplete.");
            if (RegistrationDraftStartupPolicy.ShouldResumeDraft(false, true, false, false))
                throw new InvalidOperationException("A saved draft must wait for the dealer to sign in.");
            if (RegistrationDraftStartupPolicy.ShouldResumeDraft(true, true, true, true))
                throw new InvalidOperationException("A completed registration must proceed to the registered-device flow.");
        }

        public static bool VerifyPersistedDraft(string directory, string dealerSlug)
        {
            return RegistrationDraftStore.TryLoad(dealerSlug, out var draft, directory)
                && draft != null
                && MatchesExpectedValues(draft);
        }

        private static bool MatchesExpectedValues(RegistrationDraft draft)
        {
            return draft.ContractNumber == "PX-QA-RESUME-001"
                && draft.CustomerFirstName == "QA Customer"
                && draft.CustomerEmail == "qa@example.invalid"
                && draft.DeviceSerialNumber == "PC-QA-DEVICE-001"
                && draft.HardwareFingerprint == "qa-hardware-fingerprint"
                && draft.PaymentPlan == "monthly"
                && draft.InstallmentCount == "12"
                && draft.FirstDueDate == new DateTime(2026, 12, 15);
        }

        private static void VerifyDraftInNewProcess(string directory, string dealerSlug)
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Could not locate the desktop QA process for restart verification.");
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            if (string.Equals(System.IO.Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var assemblyPath = Assembly.GetEntryAssembly()?.Location
                    ?? throw new InvalidOperationException("Could not locate the desktop QA assembly for restart verification.");
                startInfo.ArgumentList.Add(assemblyPath);
            }

            startInfo.ArgumentList.Add("--verify-registration-draft");
            startInfo.ArgumentList.Add(directory);
            startInfo.ArgumentList.Add(dealerSlug);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start the registration draft restart check.");
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(15000);
            if (!process.HasExited || process.ExitCode != 0)
                throw new InvalidOperationException($"Registration draft did not survive a new process: {output} {error}".Trim());
        }
    }
}
