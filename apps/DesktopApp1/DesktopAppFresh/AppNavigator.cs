using System;
using System.Linq;
using System.Windows;

namespace DesktopAppFresh
{
    public sealed class AppNavigator
    {
        private static readonly Lazy<AppNavigator> LazyInstance = new(() => new AppNavigator());

        private Window? _loginWindow;
        private Window? _startupWindow;
        private Window? _registrationWindow;
        private Window? _dashboardWindow;
        private Window? _lockWindow;
        private Window? _registrationSupportWindow;

        public static AppNavigator Instance => LazyInstance.Value;

        public void ShowTimeCorrection(string message, Action? onValidationSucceeded = null)
        {
            ShowStartup();
        }

        public void ShowStartup()
        {
            if (LockWindow.IsOpen || IsVisible(_startupWindow))
            {
                return;
            }

            CloseWindow(_startupWindow);
            CloseWindow(_loginWindow);
            CloseWindow(_registrationWindow);
            CloseWindow(_dashboardWindow);
            CloseWindow(_lockWindow);
            CloseWindow(_registrationSupportWindow);

            _startupWindow = new StartupWindow();
            Application.Current.MainWindow = _startupWindow;
            _startupWindow.Show();
        }

        public void ShowLogin()
        {
            if (LockWindow.IsOpen || IsVisible(_loginWindow))
            {
                return;
            }

            CloseWindow(_loginWindow);
            CloseWindow(_registrationWindow);
            CloseWindow(_dashboardWindow);
            CloseWindow(_lockWindow);

            var previousStartupWindow = _startupWindow;
            var previousSupportWindow = _registrationSupportWindow;
            _loginWindow = new LoginWindow();
            Application.Current.MainWindow = _loginWindow;
            _loginWindow.Show();
            CloseWindow(previousSupportWindow);
            _registrationSupportWindow = null;
            CloseWindow(previousStartupWindow);
            _startupWindow = null;
        }

        public void ShowRegistration(string? dealerEmail = null, string? dealerName = null)
        {
            if (LockWindow.IsOpen || IsVisible(_registrationWindow))
            {
                return;
            }

            CloseWindow(_registrationWindow);
            CloseWindow(_dashboardWindow);
            CloseWindow(_lockWindow);
            CloseWindow(_registrationSupportWindow);

            _registrationWindow = new RegistrationWindow(dealerEmail, dealerName);
            _registrationWindow.Show();
        }

        public void ShowDashboard(string? deviceId = null, string? contractId = null)
        {
            var requestedDeviceId = deviceId ?? AuthService.DeviceId;
            var requestedContractId = contractId ?? AuthService.ContractId;
            var registrationMatches = AuthService.HasDeviceContext
                && !string.IsNullOrWhiteSpace(requestedDeviceId)
                && !string.IsNullOrWhiteSpace(requestedContractId)
                && AuthService.HasCompleteRegistrationSnapshot
                && string.Equals(requestedDeviceId, AuthService.DeviceId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(requestedContractId, AuthService.ContractId, StringComparison.OrdinalIgnoreCase);

            if (!registrationMatches)
            {
                var hasRegistrationEvidence = AuthService.HasRegistrationRecoveryRecord
                    || AuthService.LocalAuthDataUnreadable
                    || !string.IsNullOrWhiteSpace(AuthService.DeviceId)
                    || !string.IsNullOrWhiteSpace(AuthService.ContractId);
                if (hasRegistrationEvidence)
                {
                    ShowRegistrationSupport(AuthService.HasRegistrationRecoveryRecord ? "PX-REG-001" : "PX-REG-002");
                }
                else
                {
                    ShowStartup();
                }

                return;
            }

            if (LockWindow.IsOpen)
            {
                return;
            }

            if (LocalAccessPolicy.ShouldOpenLockScreen(requestedDeviceId, requestedContractId, DateTime.UtcNow))
            {
                CloseWindow(_dashboardWindow);
                ShowLock(requestedDeviceId, requestedContractId);
                return;
            }

            if (IsVisible(_dashboardWindow))
            {
                return;
            }

            CloseWindow(_dashboardWindow);
            CloseWindow(_lockWindow);

            _dashboardWindow = new DashboardWindow(requestedDeviceId, requestedContractId);
            Application.Current.MainWindow = _dashboardWindow;
            _dashboardWindow.Show();
            CloseWindow(_registrationSupportWindow);
        }

        public void ShowLock(string? deviceId = null, string? contractId = null)
        {
            if (IsVisible(_lockWindow))
            {
                return;
            }

            if (PermanentReleaseCache.IsReleased(deviceId, contractId))
            {
                ShowDashboard(deviceId, contractId);
                return;
            }

            AppWatchdog.EnsureRegisteredForLockStartup();
            CloseWindow(_lockWindow);

            _lockWindow = new LockWindow(deviceId, contractId)
            {
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false
            };
            _lockWindow.Show();
            Application.Current.MainWindow = _lockWindow;
            CloseWindow(_registrationSupportWindow);
            _lockWindow.Activate();
        }

        public void ShowRegistrationSupport(string supportCode)
        {
            if (_lockWindow is LockWindow activeLockWindow && IsVisible(activeLockWindow))
            {
                activeLockWindow.ShowSupportMode(supportCode);
                return;
            }

            CloseWindow(_startupWindow);
            CloseWindow(_loginWindow);
            CloseWindow(_registrationWindow);
            CloseWindow(_dashboardWindow);
            CloseWindow(_lockWindow);

            AppWatchdog.EnsureRegisteredForLockStartup();
            _lockWindow = new LockWindow(AuthService.DeviceId, AuthService.ContractId, supportCode)
            {
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false
            };
            Application.Current.MainWindow = _lockWindow;
            _lockWindow.Show();
            _lockWindow.Activate();
        }

        private static bool IsVisible(Window? window)
        {
            return window != null && window.IsVisible;
        }

        private static void CloseWindow(Window? window)
        {
            if (window != null && window.IsVisible)
            {
                try
                {
                    window.Close();
                }
                catch
                {
                    // Ignore close failures while switching screens.
                }
            }
        }
    }
}
