using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;

namespace DesktopAppFresh
{
    public partial class LockWindow : Window
    {
        public static bool IsOpen { get; private set; }
        private const string SupportEmail = "Elrombernard@gmail.com";

        private readonly DesktopApiClient _apiClient = new DesktopApiClient();
        private string? _deviceId;
        private string? _contractId;
        private bool _supportMode;
        private string _supportCode = "PX-REG-001";
        private IReadOnlyList<WifiNetwork> _availableWifiNetworks = Array.Empty<WifiNetwork>();
        private bool _allowClose = false; // Flag to control if window can actually close

        public LockWindow(string? deviceId = null, string? contractId = null, string? supportCode = null)
        {
            InitializeComponent();
            IsOpen = true;
            _deviceId = deviceId;
            _contractId = contractId;
            RecoveryIdText.Text = string.IsNullOrWhiteSpace(_deviceId)
                ? "Recovery ID unavailable"
                : RecoveryVerifier.GetRecoveryId(_deviceId);
            PopulateRecoveryDetails();
            if (!string.IsNullOrWhiteSpace(supportCode))
            {
                ShowSupportMode(supportCode);
            }
            Loaded += LockWindow_Loaded;
            Closing += LockWindow_Closing;
            Closed += (_, _) =>
            {
                AppHealthMonitor.StopLockHeartbeat();
                IsOpen = false;
            };
        }

        private void PopulateRecoveryDetails()
        {
            var snapshot = AuthService.GetRegistrationSnapshot();
            var deviceName = !string.IsNullOrWhiteSpace(snapshot?.Model)
                ? snapshot.Model
                : Environment.MachineName;
            var operatingSystem = RuntimeInformation.OSDescription.Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase);
            var deviceId = string.IsNullOrWhiteSpace(_deviceId) ? "Unavailable" : _deviceId;
            var recoveryId = string.IsNullOrWhiteSpace(_deviceId)
                ? "Unavailable"
                : RecoveryVerifier.GetRecoveryId(_deviceId);

            RecoveryDeviceNameText.Text = deviceName;
            RecoveryOperatingSystemText.Text = operatingSystem;
            RecoveryDeviceIdText.Text = deviceId;
            RecoveryIdDetailText.Text = recoveryId;
        }

        private void LockWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var timeValidation = AntiTamperingService.ValidateAndRecord();
            if (!timeValidation.IsValid)
            {
                SetInfoText(timeValidation.Message, Brushes.DarkRed);
            }
            // The lock watchdog is active only while this lock window is open.
            AppHealthMonitor.StartLockHeartbeat(_deviceId, _contractId);
            AppWatchdog.StartLockWatchdog(_deviceId, _contractId);
            // Disable close button in title bar and keep the device lock as the active foreground window.
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var style = GetWindowLong(hwnd, GWL_STYLE);
            SetWindowLong(hwnd, GWL_STYLE, style & ~(WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX));

            WindowState = WindowState.Maximized;
            Topmost = true;
            ShowActivated = true;
            Activate();
            Deactivated += (_, _) =>
            {
                if (!IsVisible)
                {
                    return;
                }

                Topmost = true;
                WindowState = WindowState.Maximized;
                Activate();
            };

            if (_supportMode)
            {
                WifiStatusText.Text = "Choose Refresh to find nearby Wi-Fi networks.";
                return;
            }

            var paymentUrl = AuthService.GetRegistrationSnapshot()?.PaymentUrl;
            if (string.IsNullOrWhiteSpace(paymentUrl))
            {
                SetInfoText("Payment QR is unavailable. Contact Project X support for assistance.", Brushes.DarkRed);
                return;
            }

            try
            {
                PaymentQrImage.Source = PaymentQrCache.Load(_deviceId) ?? PaymentQrCache.CreateImage(paymentUrl);
            }
            catch (Exception ex)
            {
                SetInfoText($"QR display failed: {ex.Message}", Brushes.DarkRed);
            }
        }

        public void ShowSupportMode(string supportCode)
        {
            _supportMode = true;
            _supportCode = string.IsNullOrWhiteSpace(supportCode) ? "PX-REG-001" : supportCode;
            LockContentPanel.Visibility = Visibility.Collapsed;
            SupportContentPanel.Visibility = Visibility.Visible;
            RecoveryBtn.Visibility = Visibility.Collapsed;
            RecoveryPanel.Visibility = Visibility.Collapsed;
            SupportCodeText.Text = $"Support code: {_supportCode}";
            SupportStatusText.Text = _supportCode == "PX-REG-002"
                ? "Saved sign-in information could not be read. Access remains locked while Project X checks the saved registration."
                : "Saved device registration information is missing or damaged. Access remains locked while Project X checks it.";
            SupportDeviceInfoText.Text = BuildSupportDetails();
        }

        private void SupportDeviceInfoButton_Click(object sender, RoutedEventArgs e)
        {
            SupportDeviceInfoPanel.Visibility = SupportDeviceInfoPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
            SupportDeviceInfoText.Text = BuildSupportDetails();
        }

        private void SupportContactButton_Click(object sender, RoutedEventArgs e)
        {
            var details = BuildSupportDetails();
            try
            {
                Clipboard.SetText(details);
            }
            catch
            {
                // Opening the support email can still work if clipboard access is unavailable.
            }

            try
            {
                var subject = Uri.EscapeDataString($"Project X registration support - {_supportCode}");
                var body = Uri.EscapeDataString(details);
                Process.Start(new ProcessStartInfo($"mailto:{SupportEmail}?subject={subject}&body={body}") { UseShellExecute = true });
                SetSupportStatus($"Your email app is opening a message to {SupportEmail}.", Brushes.ForestGreen);
            }
            catch
            {
                SupportDeviceInfoPanel.Visibility = Visibility.Visible;
                SetSupportStatus($"Could not open an email app. Email {SupportEmail} from another device and include the support details shown here.", Brushes.DarkRed);
            }
        }

        private async void SupportTryAgainButton_Click(object sender, RoutedEventArgs e)
        {
            SupportTryAgainButton.IsEnabled = false;
            SupportDeviceInfoButton.IsEnabled = false;
            SupportContactButton.IsEnabled = false;
            SetSupportStatus("Checking the saved registration information...", Brushes.SteelBlue);

            try
            {
                if (AuthService.HasRegistrationRecoveryRecord)
                {
                    AuthService.RestoreRegistrationRecoveryRecord();
                }

                _deviceId = AuthService.DeviceId;
                _contractId = AuthService.ContractId;
                var snapshot = AuthService.GetRegistrationSnapshot();
                if (!AuthService.HasDeviceContext || !AuthService.HasCompleteRegistrationSnapshot || snapshot == null)
                {
                    throw new InvalidOperationException("The saved device registration is still incomplete. Connect to the internet and try again, or contact support with the support code.");
                }

                var serverVerified = false;
                if (AuthService.HasAccessToken || AuthService.HasRefreshToken)
                {
                    try
                    {
                        if (AuthService.AccessTokenIsExpired()
                            && (!AuthService.HasRefreshToken || !await AuthService.TryRefreshAccessTokenAsync()))
                        {
                            throw new InvalidOperationException("The saved dealer session could not be renewed.");
                        }

                        var contract = await _apiClient.GetContractAsync(_contractId!);
                        if (contract == null || string.IsNullOrWhiteSpace(contract.Id)
                            || !string.Equals(contract.Id, _contractId, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new RegistrationVerificationException("Project X could not confirm this saved contract.");
                        }

                        var serverDeviceId = contract.DeviceId ?? contract.Device?.Id;
                        if (!string.IsNullOrWhiteSpace(serverDeviceId)
                            && !string.Equals(serverDeviceId, _deviceId, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new RegistrationVerificationException("This contract is linked to a different device. Contact support.");
                        }

                        AuthService.SetRegistrationSnapshot(
                            _deviceId!, _contractId!,
                            contract.ContractNumber ?? snapshot.ContractNumber ?? string.Empty,
                            contract.Device?.SerialNumber ?? snapshot.DeviceSerialNumber ?? string.Empty,
                            snapshot.Manufacturer ?? string.Empty,
                            snapshot.Model ?? string.Empty,
                            contract.Currency ?? snapshot.Currency ?? string.Empty,
                            contract.DevicePrice ?? snapshot.DevicePrice ?? 0m,
                            contract.DepositAmount ?? snapshot.Deposit ?? 0m,
                            contract.InstallmentAmount ?? snapshot.InstallmentAmount ?? 0m,
                            contract.InstallmentCount ?? snapshot.InstallmentCount ?? 0,
                            contract.FirstDueDate ?? snapshot.FirstDueDate,
                            snapshot.PaymentUrl ?? string.Empty);
                        serverVerified = true;
                    }
                    catch (RegistrationVerificationException)
                    {
                        throw;
                    }
                    catch
                    {
                        // A complete protected local snapshot remains usable offline.
                    }
                }

                await AntiTamperingService.TrySynchronizeWithServerAsync();
                if (LocalAccessPolicy.ShouldOpenLockScreen(_deviceId, _contractId, AntiTamperingService.GetTrustedUtcNow()))
                {
                    ReturnToPaymentLock();
                    SetInfoText(serverVerified
                        ? "Registration verified. Enter the temporary or permanent license key when available."
                        : "Saved registration restored. Your timer continues; the device remains locked until access is restored.", Brushes.ForestGreen);
                    return;
                }

                SetSupportStatus("Registration restored. Returning to your dashboard...", Brushes.ForestGreen);
                await Task.Delay(300);
                _allowClose = true;
                Close();
                AppNavigator.Instance.ShowDashboard(_deviceId, _contractId);
            }
            catch (Exception ex)
            {
                var online = NetworkInterface.GetIsNetworkAvailable();
                SetSupportStatus(online
                    ? $"Project X could not verify the saved registration. {ex.Message} Try again or contact support with the support code."
                    : "No internet connection is available, and the saved registration could not be restored. Connect to the internet and try again, or contact support with the support code.", Brushes.DarkRed);
            }
            finally
            {
                SupportTryAgainButton.IsEnabled = true;
                SupportDeviceInfoButton.IsEnabled = true;
                SupportContactButton.IsEnabled = true;
            }
        }

        private void ReturnToPaymentLock()
        {
            _supportMode = false;
            SupportContentPanel.Visibility = Visibility.Collapsed;
            LockContentPanel.Visibility = Visibility.Visible;
            RecoveryBtn.Visibility = Visibility.Visible;
            RecoveryIdText.Text = RecoveryVerifier.GetRecoveryId(_deviceId!);
            PopulateRecoveryDetails();
            var paymentUrl = AuthService.GetRegistrationSnapshot()?.PaymentUrl;
            if (!string.IsNullOrWhiteSpace(paymentUrl))
            {
                try
                {
                    PaymentQrImage.Source = PaymentQrCache.Load(_deviceId) ?? PaymentQrCache.CreateImage(paymentUrl);
                }
                catch (Exception ex)
                {
                    SetInfoText($"QR display failed: {ex.Message}", Brushes.DarkRed);
                }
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

        private void SetSupportStatus(string text, Brush brush)
        {
            SupportStatusText.Text = text;
            SupportStatusText.Foreground = brush;
        }

        private async void WifiRefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await RefreshWifiNetworksAsync();
        }

        private async Task RefreshWifiNetworksAsync()
        {
            var selected = WifiNetworkListBox.SelectedItem as WifiNetwork;
            WifiRefreshButton.IsEnabled = false;
            WifiStatusText.Text = "Scanning for available Wi-Fi networks...";
            try
            {
                _availableWifiNetworks = await Task.Run(WindowsWifiService.GetAvailableNetworks);
                WifiNetworkListBox.ItemsSource = _availableWifiNetworks;
                var selectedAgain = _availableWifiNetworks.FirstOrDefault(network =>
                    selected != null
                    && network.InterfaceId == selected.InterfaceId
                    && string.Equals(network.Name, selected.Name, StringComparison.Ordinal));
                selectedAgain ??= _availableWifiNetworks.FirstOrDefault(network => network.IsConnected);
                if (selectedAgain != null)
                {
                    WifiNetworkListBox.SelectedItem = selectedAgain;
                }

                WifiStatusText.Text = _availableWifiNetworks.Count == 0
                    ? "No available Wi-Fi networks found. Check that Wi-Fi is enabled on this PC."
                    : $"Found {_availableWifiNetworks.Count} network(s). Choose one to connect or disconnect.";
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
            {
                _availableWifiNetworks = Array.Empty<WifiNetwork>();
                WifiNetworkListBox.ItemsSource = null;
                WifiStatusText.Text = "Windows blocked Wi-Fi discovery for this kiosk user. An administrator must enable the required permission for Project X.";
            }
            catch (Exception ex)
            {
                _availableWifiNetworks = Array.Empty<WifiNetwork>();
                WifiNetworkListBox.ItemsSource = null;
                WifiStatusText.Text = $"Could not scan for Wi-Fi networks: {ex.Message}";
            }
            finally
            {
                WifiRefreshButton.IsEnabled = true;
                UpdateWifiSelectionState();
            }
        }

        private void WifiNetworkListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateWifiSelectionState();
        }

        private void UpdateWifiSelectionState()
        {
            var selected = WifiNetworkListBox.SelectedItem as WifiNetwork;
            WifiPasswordBox.Visibility = selected?.IsSecured == true && string.IsNullOrWhiteSpace(selected.ProfileName)
                ? Visibility.Visible
                : Visibility.Collapsed;
            WifiConnectButton.IsEnabled = selected?.IsConnectable == true && selected.IsConnected == false;
            WifiDisconnectButton.IsEnabled = selected?.IsConnected == true;
        }

        private async void WifiConnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (WifiNetworkListBox.SelectedItem is not WifiNetwork network) return;

            var password = WifiPasswordBox.Password;
            if (network.IsSecured && string.IsNullOrWhiteSpace(network.ProfileName) && string.IsNullOrWhiteSpace(password))
            {
                WifiStatusText.Text = "Enter the password for this Wi-Fi network.";
                return;
            }

            WifiConnectButton.IsEnabled = false;
            WifiDisconnectButton.IsEnabled = false;
            WifiRefreshButton.IsEnabled = false;
            WifiStatusText.Text = $"Connecting to {network.Name}...";
            try
            {
                await Task.Run(() => WindowsWifiService.Connect(network, password));
                await Task.Delay(1200);
                await RefreshWifiNetworksAsync();
                WifiStatusText.Text = $"Connection requested for {network.Name}. If it did not connect, check the password and try again.";
            }
            catch (Exception ex)
            {
                WifiStatusText.Text = $"Could not connect to {network.Name}: {ex.Message}";
            }
            finally
            {
                WifiPasswordBox.Clear();
                WifiRefreshButton.IsEnabled = true;
                UpdateWifiSelectionState();
            }
        }

        private async void WifiDisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (WifiNetworkListBox.SelectedItem is not WifiNetwork { IsConnected: true } network) return;

            WifiConnectButton.IsEnabled = false;
            WifiDisconnectButton.IsEnabled = false;
            WifiRefreshButton.IsEnabled = false;
            WifiStatusText.Text = $"Disconnecting from {network.Name}...";
            try
            {
                await Task.Run(() => WindowsWifiService.Disconnect(network));
                await Task.Delay(500);
                await RefreshWifiNetworksAsync();
                WifiStatusText.Text = $"Disconnected from {network.Name}.";
            }
            catch (Exception ex)
            {
                WifiStatusText.Text = $"Could not disconnect from {network.Name}: {ex.Message}";
            }
            finally
            {
                WifiRefreshButton.IsEnabled = true;
                UpdateWifiSelectionState();
            }
        }

        private sealed class RegistrationVerificationException : Exception
        {
            public RegistrationVerificationException(string message) : base(message) { }
        }

        private void LockWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Prevent closing unless a valid recovery code or license was entered
            if (!_allowClose)
            {
                e.Cancel = true;
                MessageBox.Show(
                    "This device is locked. Enter a valid recovery authorization code or license key to proceed.",
                    "Device Locked",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void ShutdownBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "shutdown",
                    Arguments = "/s /t 0",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to power off this device: {ex.Message}", "Shutdown Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void VerifyKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var key = LicenseKeyBox.Text?.Trim();
            var timeValidation = AntiTamperingService.ValidateAndRecord();
            if (!timeValidation.IsValid)
            {
                SetInfoText(timeValidation.Message, Brushes.DarkRed);
                return;
            }
            if (string.IsNullOrWhiteSpace(key) || key.Length < 8)
            {
                SetInfoText("Invalid key format. Please enter the full license key.", Brushes.DarkRed);
                return;
            }

            if (key.Contains('.', StringComparison.Ordinal))
            {
                VerifyRecoveryAuthorization(key);
                return;
            }

            if (string.IsNullOrWhiteSpace(_deviceId) || string.IsNullOrWhiteSpace(_contractId))
            {
                SetInfoText("Device registration context is missing. Restart the app to recover.", Brushes.DarkRed);
                return;
            }

            VerifyKeyBtn.IsEnabled = false;
            SetInfoText("Verifying license, please wait...", Brushes.SteelBlue);

            try
            {
                var localLicense = LicenseCache.FindLicense(_deviceId!, _contractId!, key);
                if (localLicense != null && localLicense.SignedPayload != null && !string.IsNullOrWhiteSpace(localLicense.Signature))
                {
                    var verification = LicenseVerifier.Verify(
                        localLicense.SignedPayload.Value,
                        localLicense.Signature,
                        _deviceId!,
                        _contractId!);
                    if (verification.Valid)
                    {
                        if (string.Equals(localLicense.LicenseType, "temporary", StringComparison.OrdinalIgnoreCase))
                        {
                            var redemption = LicenseCache.RedeemTemporaryVoucher(
                                localLicense,
                                timeValidation.CurrentUtc,
                                AuthService.GetRegistrationSnapshot()?.FirstDueDate);
                            if (redemption.Status != TemporaryVoucherRedemptionStatus.Accepted)
                            {
                                ShowVoucherRedemptionError(redemption);
                                return;
                            }

                            SetInfoText($"Temporary voucher accepted offline. {ReadDurationDays(localLicense)} days added to your remaining access.", Brushes.ForestGreen);
                        }
                        else
                        {
                            PermanentReleaseCache.SaveRelease(_deviceId!, _contractId!);
                            SetInfoText("Permanent ownership license accepted offline. Unlocking now.", Brushes.ForestGreen);
                        }
                        MessageBox.Show("License validated locally. The device is unlocked.", "Access Restored", MessageBoxButton.OK, MessageBoxImage.Information);

                        UnlockAndShowDashboard();
                        return;
                    }

                    SetInfoText("The entered license is cached but invalid or expired.", Brushes.DarkRed);
                    return;
                }

                if (AuthService.HasAccessToken)
                {
                    var status = await _apiClient.GetDeviceLicenseStatusAsync(_deviceId!);
                    if (status.License != null && status.License.SignedPayload != null && !string.IsNullOrWhiteSpace(status.License.Signature) &&
                        LicenseCache.LicenseKeysMatch(status.License.LicenseKey, key)
                        && LicenseCache.LicenseKeyMatchesSignedPayload(status.License, key)
                        && status.UnlockAllowed)
                    {
                        var verification = LicenseVerifier.Verify(
                            status.License.SignedPayload.Value,
                            status.License.Signature,
                            _deviceId!,
                            _contractId!);
                        if (verification.Valid)
                        {
                            if (!LicenseCache.SaveLicense(status.License))
                            {
                                SetInfoText("License was verified but could not be saved securely. Access remains locked.", Brushes.DarkRed);
                                return;
                            }

                            if (string.Equals(status.License.LicenseType, "temporary", StringComparison.OrdinalIgnoreCase))
                            {
                                var redemption = LicenseCache.RedeemTemporaryVoucher(
                                    status.License,
                                    timeValidation.CurrentUtc,
                                    AuthService.GetRegistrationSnapshot()?.FirstDueDate);
                                if (redemption.Status != TemporaryVoucherRedemptionStatus.Accepted)
                                {
                                    ShowVoucherRedemptionError(redemption);
                                    return;
                                }
                            }
                            else
                            {
                                PermanentReleaseCache.SaveRelease(_deviceId!, _contractId!);
                            }

                            SetInfoText(string.Equals(status.License.LicenseType, "temporary", StringComparison.OrdinalIgnoreCase)
                                ? $"Temporary voucher synchronized and accepted. {ReadDurationDays(status.License)} days added to your remaining access."
                                : "Permanent license synchronized and accepted locally. Unlocking now.", Brushes.ForestGreen);
                            MessageBox.Show("License validated locally. The device is unlocked.", "Access Restored", MessageBoxButton.OK, MessageBoxImage.Information);

                            UnlockAndShowDashboard();
                            return;
                        }
                    }
                }

                SetInfoText("No cached license was found for this device. Connect online once to sync the issued license.", Brushes.DarkRed);
            }
            catch (Exception ex)
            {
                SetInfoText($"Verification failed: {ex.Message}", Brushes.DarkRed);
            }
            finally
            {
                VerifyKeyBtn.IsEnabled = true;
            }
        }

        private static int ReadDurationDays(LicenseData license)
        {
            return license.SignedPayload.HasValue
                && license.SignedPayload.Value.TryGetProperty("durationDays", out var duration)
                && duration.TryGetInt32(out var days)
                    ? days
                    : 0;
        }

        private void ShowVoucherRedemptionError(TemporaryVoucherRedemptionResult redemption)
        {
            var message = redemption.Status switch
            {
                TemporaryVoucherRedemptionStatus.OutOfOrder => $"Please enter temporary voucher {redemption.ExpectedSequence} first. Vouchers must be used in order.",
                TemporaryVoucherRedemptionStatus.AlreadyAccepted => "This temporary voucher has already been used.",
                TemporaryVoucherRedemptionStatus.SaveFailed => "The voucher was verified, but its access credit could not be saved securely. Access remains locked.",
                _ => "This temporary voucher is missing valid sequence or duration information. Contact support."
            };
            SetInfoText(message, Brushes.DarkRed);
        }

        private void VerifyRecoveryAuthorization(string authorization)
        {
            if (string.IsNullOrWhiteSpace(_deviceId))
            {
                SetInfoText("Device registration context is missing. Restart the app to recover.", Brushes.DarkRed);
                return;
            }

            if (!RecoveryCache.IsStoreReadable())
            {
                SetInfoText("Recovery history could not be verified on this device. Access remains locked; contact support for assistance.", Brushes.DarkRed);
                return;
            }

            var verification = RecoveryVerifier.Verify(authorization, _deviceId);
            if (!verification.Valid)
            {
                SetInfoText(verification.Message ?? "Recovery authorization is invalid or expired.", Brushes.DarkRed);
                return;
            }

            var now = AntiTamperingService.GetTrustedUtcNow();
            var active = RecoveryCache.FindActive(_deviceId, now);
            var decision = RecoveryPolicy.Decide(
                verification.Valid,
                RecoveryCache.HasAccepted(_deviceId, verification.AuthorizationId),
                active != null,
                RecoveryCache.GetSuccessfulCount(_deviceId));

            if (decision == RecoveryDecision.Rejected)
            {
                SetInfoText(verification.Message ?? "Recovery authorization is invalid or expired.", Brushes.DarkRed);
                return;
            }

            if (decision == RecoveryDecision.LimitHit)
            {
                SetInfoText("Limit hit. This device has already used its two recovery periods.", Brushes.DarkRed);
                return;
            }

            if (decision == RecoveryDecision.Reused)
            {
                SetInfoText("This recovery authorization has already been used.", Brushes.DarkRed);
                return;
            }

            if (decision == RecoveryDecision.ActiveAlready)
            {
                SetInfoText("Recovery authorization accepted offline. Unlocking now.", Brushes.ForestGreen);
                UnlockAndShowDashboard();
                return;
            }

            var acceptedAt = now;
            var activeUntil = acceptedAt.AddHours(RecoveryVerifier.ApprovedRecoveryDurationHours);
            if (!RecoveryCache.SaveAcceptance(_deviceId, new RecoveryAcceptance
            {
                AuthorizationId = verification.AuthorizationId,
                AcceptedAt = acceptedAt,
                ActiveUntil = activeUntil
            }))
            {
                SetInfoText("Recovery could not be saved securely on this device.", Brushes.DarkRed);
                return;
            }

            SetInfoText("Recovery accepted offline for 36 hours. Unlocking now.", Brushes.ForestGreen);
            UnlockAndShowDashboard();
        }

        private void UnlockAndShowDashboard()
        {
            _allowClose = true;
            AppWatchdog.RemoveStartupRegistration();
            Close();
            AppNavigator.Instance.ShowDashboard(_deviceId, _contractId);
        }
        private void LicenseKeyBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (LicenseKeyBox.Text == "XXXX-XXXX-XXXX-XXXX")
            {
                LicenseKeyBox.Text = string.Empty;
                LicenseKeyBox.Foreground = Brushes.Black;
            }
        }

        private void LicenseKeyBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(LicenseKeyBox.Text))
            {
                LicenseKeyBox.Text = "XXXX-XXXX-XXXX-XXXX";
                LicenseKeyBox.Foreground = Brushes.Gray;
            }
        }

        private void LicenseKeyBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                VerifyKeyBtn_Click(sender, e);
            }
        }

        private void SetInfoText(string text, Brush brush)
        {
            InfoText.Text = text;
            InfoText.Foreground = brush;
        }

        private void RecoveryBtn_Click(object sender, RoutedEventArgs e)
        {
            RecoveryPanel.Visibility = Visibility.Visible;
            RecoveryBtn.Visibility = Visibility.Collapsed;
        }

        private void CloseRecoveryBtn_Click(object sender, RoutedEventArgs e)
        {
            RecoveryPanel.Visibility = Visibility.Collapsed;
            RecoveryBtn.Visibility = Visibility.Visible;
        }

        // P/Invoke declarations to disable close button in window title bar
        private const int GWL_STYLE = -16;
        private const int WS_SYSMENU = 0x80000;
        private const int WS_MINIMIZEBOX = 0x20000;
        private const int WS_MAXIMIZEBOX = 0x10000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    }
}
