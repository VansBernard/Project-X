using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace DesktopAppFresh
{
    public partial class App : Application
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                await InitializeApplicationAsync(e);
            }
            catch (Exception ex)
            {
                try
                {
                    AppNavigator.Instance.ShowStartup();
                }
                catch
                {
                    MessageBox.Show(
                        $"Project X could not start.\n\n{ex.Message}",
                        "Project X startup error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private async Task InitializeApplicationAsync(StartupEventArgs e)
        {
            var allArgs = e.Args ?? Array.Empty<string>();

            if (AppWatchdog.IsWatchdogMode(allArgs))
            {
                AppWatchdog.RunWatchdogLoop();
                Shutdown();
                return;
            }
            AuthService.LoadTokens();
            AuthService.RestoreRegistrationRecoveryRecord();
            await AntiTamperingService.TrySynchronizeWithServerAsync();

            var hasRegistrationDraft = RegistrationDraftStore.HasDraft(AuthService.DealerSlug);
            if (RegistrationDraftStartupPolicy.ShouldResumeDraft(
                AuthService.HasSessionInfo,
                hasRegistrationDraft,
                AuthService.HasDeviceContext,
                AuthService.HasCompleteRegistrationSnapshot))
            {
                AppNavigator.Instance.ShowRegistration(AuthService.DealerEmail, AuthService.DealerName);
                return;
            }

            if (AuthService.HasDeviceContext && AuthService.HasCompleteRegistrationSnapshot)
            {
                RegistrationDraftStore.Clear(AuthService.DealerSlug);
            }

            var hasRegistrationEvidence = AuthService.HasRegistrationRecoveryRecord
                || AuthService.LocalAuthDataUnreadable
                || !string.IsNullOrWhiteSpace(AuthService.DeviceId)
                || !string.IsNullOrWhiteSpace(AuthService.ContractId);
            var registrationNeedsSupport = hasRegistrationEvidence
                && (!AuthService.HasDeviceContext || !AuthService.HasCompleteRegistrationSnapshot);

            if (registrationNeedsSupport)
            {
                var supportCode = AuthService.HasRegistrationRecoveryRecord ? "PX-REG-001" : "PX-REG-002";
                AppNavigator.Instance.ShowRegistrationSupport(supportCode);
                return;
            }

            if (allArgs.Any(arg => string.Equals(arg, "--open-lock-screen", StringComparison.OrdinalIgnoreCase)))
            {
                var deviceId = GetArgValue(allArgs, "--device-id") ?? AuthService.DeviceId;
                var contractId = GetArgValue(allArgs, "--contract-id") ?? AuthService.ContractId;
                if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(contractId))
                {
                    AppWatchdog.RemoveStartupRegistration();
                    AppNavigator.Instance.ShowStartup();
                    return;
                }

                AppNavigator.Instance.ShowLock(deviceId, contractId);
                return;
            }

            var hasRegisteredDevice = AuthService.HasDeviceContext
                && !string.IsNullOrWhiteSpace(AuthService.DeviceId)
                && !string.IsNullOrWhiteSpace(AuthService.ContractId);

            if (hasRegisteredDevice)
            {
                if (LocalAccessPolicy.ShouldOpenLockScreen(AuthService.DeviceId, AuthService.ContractId, AntiTamperingService.GetTrustedUtcNow()))
                {
                    AppNavigator.Instance.ShowLock(AuthService.DeviceId, AuthService.ContractId);
                }
                else
                {
                    AppNavigator.Instance.ShowDashboard(AuthService.DeviceId, AuthService.ContractId);
                }

                return;
            }

            AppNavigator.Instance.ShowStartup();
        }

        private static string? GetArgValue(string[] args, string argName)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    return args[i + 1];
                }
            }

            return null;
        }

    }
}
