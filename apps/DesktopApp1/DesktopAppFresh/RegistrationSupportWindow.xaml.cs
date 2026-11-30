using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace DesktopAppFresh
{
    public partial class RegistrationSupportWindow : Window
    {
        private const string SupportEmail = "Elrombernard@gmail.com";
        private readonly DesktopApiClient _apiClient = new();
        private string _supportCode;
        private readonly string? _deviceId;
        private readonly string? _contractId;

        public RegistrationSupportWindow(string supportCode)
        {
            InitializeComponent();
            _supportCode = supportCode;
            _deviceId = AuthService.DeviceId;
            _contractId = AuthService.ContractId;
            if (AuthService.HasRegistrationRecoveryRecord)
            {
                HeadlineText.Text = "Your device is registered, but weâ€™re having trouble verifying its information.";
            }

            SupportCodeText.Text = $"Support code: {_supportCode}";
            DeviceIdText.Text = $"Device ID: {_deviceId ?? "unavailable"}";
            ContractIdText.Text = $"Contract ID: {_contractId ?? "unavailable"}";
            ComputerText.Text = $"Computer: {Environment.MachineName}";
            OperatingSystemText.Text = $"Windows: {RuntimeInformation.OSDescription.Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase)}";
            StatusText.Text = _supportCode == "PX-REG-002"
                ? "Saved sign-in information could not be read."
                : "Saved registration information is missing or damaged.";
        }

        private void DeviceInfoButton_Click(object sender, RoutedEventArgs e)
        {
            DeviceInfoPanel.Visibility = DeviceInfoPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void ContactSupportButton_Click(object sender, RoutedEventArgs e)
        {
            var details = BuildSupportDetails();
            try
            {
                Clipboard.SetText(details);
            }
            catch
            {
                // Email can still open even if the clipboard is unavailable.
            }

            try
            {
                var subject = Uri.EscapeDataString($"Project X registration support - {_supportCode}");
                var body = Uri.EscapeDataString(details);
                var mailto = $"mailto:{SupportEmail}?subject={subject}&body={body}";
                Process.Start(new ProcessStartInfo(mailto) { UseShellExecute = true });
                SetStatus($"Your email app is opening a message to {SupportEmail} with the support details.", Brushes.ForestGreen);
            }
            catch
            {
                DeviceInfoPanel.Visibility = Visibility.Visible;
                SetStatus($"Could not open an email app. Email {SupportEmail} from another device and include the support details shown here.", Brushes.DarkRed);
            }
        }

        private async void TryAgainButton_Click(object sender, RoutedEventArgs e)
        {
            TryAgainButton.IsEnabled = false;
            DeviceInfoButton.IsEnabled = false;
            ContactSupportButton.IsEnabled = false;
            SetStatus("Restoring this deviceâ€™s saved informationâ€¦", Brushes.SteelBlue);

            try
            {
                if (!AuthService.HasRegistrationRecoveryRecord || !AuthService.RestoreRegistrationRecoveryRecord())
                {
                    throw new RegistrationRecoveryException("PX-REG-001", "The saved device registration record is missing or damaged.");
                }

                var deviceId = AuthService.DeviceId;
                var contractId = AuthService.ContractId;
                var savedSnapshot = AuthService.GetRegistrationSnapshot();
                if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(contractId) || savedSnapshot == null)
                {
                    throw new RegistrationRecoveryException("PX-REG-001", "The saved device and contract identifiers are incomplete.");
                }

                // The registered device and its timer are stored locally. Dealer
                // credentials are only needed for online refreshes, never to resume
                // an already registered customer's dashboard.
                var serverVerified = false;
                if (AuthService.HasAccessToken || AuthService.HasRefreshToken)
                {
                    try
                    {
                        if (AuthService.AccessTokenIsExpired())
                        {
                            if (!AuthService.HasRefreshToken || !await AuthService.TryRefreshAccessTokenAsync())
                            {
                                throw new HttpRequestException("Dealer session refresh is unavailable.");
                            }
                        }

                        var contract = await _apiClient.GetContractAsync(contractId);
                        if (contract != null
                            && !string.IsNullOrWhiteSpace(contract.Id)
                            && string.Equals(contract.Id, contractId, StringComparison.OrdinalIgnoreCase))
                        {
                            var serverDeviceId = contract.DeviceId ?? contract.Device?.Id;
                            if (!string.IsNullOrWhiteSpace(serverDeviceId)
                                && !string.Equals(serverDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new RegistrationRecoveryException("PX-REG-003", "The saved contract is associated with a different device. Access remains locked; contact support.");
                            }

                            AuthService.SetRegistrationSnapshot(
                                deviceId,
                                contractId,
                                contract.ContractNumber ?? savedSnapshot.ContractNumber ?? string.Empty,
                                contract.Device?.SerialNumber ?? savedSnapshot.DeviceSerialNumber ?? string.Empty,
                                savedSnapshot.Manufacturer ?? string.Empty,
                                savedSnapshot.Model ?? string.Empty,
                                contract.Currency ?? savedSnapshot.Currency ?? string.Empty,
                                contract.DevicePrice ?? savedSnapshot.DevicePrice ?? 0m,
                                contract.DepositAmount ?? savedSnapshot.Deposit ?? 0m,
                                contract.InstallmentAmount ?? savedSnapshot.InstallmentAmount ?? 0m,
                                contract.InstallmentCount ?? savedSnapshot.InstallmentCount ?? 0,
                                contract.FirstDueDate ?? savedSnapshot.FirstDueDate,
                                savedSnapshot.PaymentUrl ?? string.Empty);
                            serverVerified = true;
                        }
                    }
                    catch (RegistrationRecoveryException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Offline, expired, or unavailable dealer authentication must
                        // not erase or block valid saved device registration data.
                    }
                }

                AuthService.SetDeviceContext(deviceId, contractId);
                try {
                    await AntiTamperingService.TrySynchronizeWithServerAsync();
                }
                catch
                {
                    // Preserve local recovery when the server cannot be reached.
                }

                SetStatus(serverVerified
                    ? "Saved device information restored and verified. Returning to your dashboardâ€¦"
                    : "Saved device information restored. Your timer continues; Project X will verify online when available. Returning to your dashboardâ€¦", Brushes.ForestGreen);
                await Task.Delay(350);
                var trustedNow = AntiTamperingService.GetTrustedUtcNow();
                if (LocalAccessPolicy.ShouldOpenLockScreen(deviceId, contractId, trustedNow))
                {
                    AppNavigator.Instance.ShowLock(deviceId, contractId);
                }
                else
                {
                    AppNavigator.Instance.ShowDashboard(deviceId, contractId);
                }
            }
            catch (RegistrationRecoveryException ex)
            {
                _supportCode = ex.SupportCode;
                SupportCodeText.Text = $"Support code: {_supportCode}";
                SetStatus(ex.Message, Brushes.DarkRed);
            }
            catch (HttpRequestException)
            {
                _supportCode = "PX-REG-002";
                SupportCodeText.Text = $"Support code: {_supportCode}";
                SetStatus(NetworkInterface.GetIsNetworkAvailable()
                    ? "Could not reach Project X to retrieve the registration. Check the internet connection and try again. If it still fails, contact support and provide the support code."
                    : "No internet connection is available. Connect this PC to the internet and try again. If it still fails, contact support and provide the support code.", Brushes.DarkRed);
            }
            catch (TaskCanceledException)
            {
                _supportCode = "PX-REG-002";
                SupportCodeText.Text = $"Support code: {_supportCode}";
                SetStatus("The verification request timed out. Check the internet connection and try again. If it still fails, contact support and provide the support code.", Brushes.DarkRed);
            }
            catch (Exception)
            {
                _supportCode = "PX-REG-003";
                SupportCodeText.Text = $"Support code: {_supportCode}";
                SetStatus("Project X could not verify this deviceâ€™s registration. Access remains locked. Try again or contact support with the support code.", Brushes.DarkRed);
            }
            finally
            {
                TryAgainButton.IsEnabled = true;
                DeviceInfoButton.IsEnabled = true;
                ContactSupportButton.IsEnabled = true;
            }
        }

        private string BuildSupportDetails()
        {
            return string.Join(Environment.NewLine,
                "Project X registration verification support request",
                $"Support code: {_supportCode}",
                $"Device ID: {_deviceId ?? "unavailable"}",
                $"Contract ID: {_contractId ?? "unavailable"}",
                $"Computer: {Environment.MachineName}",
                $"Windows: {RuntimeInformation.OSDescription}");
        }

        private void SetStatus(string message, Brush color)
        {
            StatusText.Text = message;
            StatusText.Foreground = color;
        }

        private sealed class RegistrationRecoveryException : Exception
        {
            public RegistrationRecoveryException(string supportCode, string message) : base(message)
            {
                SupportCode = supportCode;
            }

            public string SupportCode { get; }
        }
    }
}
