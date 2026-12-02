using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace DesktopAppFresh
{
    public partial class RegistrationWindow : Window
    {
        private const int MaxInstallmentCount = 120;
        private readonly DesktopApiClient _apiClient = new DesktopApiClient();
        private readonly DispatcherTimer _draftSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        private bool _isInitializing = true;
        private bool _registrationCompleted;
        private bool _draftLoadFailed;
        private RegistrationDraft? _restoredDraft;

        public RegistrationWindow(string? dealerEmail = null, string? dealerName = null)
        {
            InitializeComponent();
            PopulateAutoFields(dealerEmail, dealerName);
            PopulateCountryCurrencyLists();
            GenerateContractNumber();
            SetDefaultFirstDueDate();
            var hasSavedDraft = RegistrationDraftStore.HasDraft(AuthService.DealerSlug);
            if (RegistrationDraftStore.TryLoad(AuthService.DealerSlug, out var draft) && draft != null)
            {
                _restoredDraft = draft;
                RestoreDraft(draft);
            }
            else if (hasSavedDraft)
            {
                _draftLoadFailed = true;
            }
            _isInitializing = false;
            AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(RegistrationDraftTextChanged));
            AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(RegistrationDraftSelectionChanged));
            AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(RegistrationDraftFieldChanged));
            FirstDueDatePicker.SelectedDateChanged += RegistrationDraftDateChanged;
            _draftSaveTimer.Tick += RegistrationDraftSaveTimer_Tick;
            Loaded += RegistrationWindow_Loaded;
            Closing += RegistrationWindow_Closing;
        }

        private void RegistrationWindow_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateInstallmentPlan();
            if (_draftLoadFailed)
            {
                RegisterBtn.IsEnabled = false;
                ShowStatus("The saved registration draft could not be decrypted. Registration is paused to prevent creating a duplicate contract. Contact support and include device information.", Brushes.IndianRed);
            }
            if (_restoredDraft?.FirstDueDate is DateTime dueDate)
                FirstDueDatePicker.SelectedDate = dueDate;

            MessageBox.Show(
                "Before beginning registration, check that this computer's date, time, and time zone are correct. Project X uses saved local time for offline payment and license expiry checks. Changing the clock later may cause a device lock or prevent a license from validating.",
                "Check the device date and time",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            var timeValidation = AntiTamperingService.ValidateAndRecord();
            if (!timeValidation.IsValid)
            {
                RegisterBtn.IsEnabled = false;
                ShowStatus("The device clock check failed. Correct the date and time, then close and reopen registration before continuing.", Brushes.IndianRed);
                MessageBox.Show(
                    timeValidation.Message + "\n\nCorrect the device clock, then close and reopen registration.",
                    "Device time needs attention",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void RegistrationScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer viewer)
            {
                var offsetChange = e.Delta * 0.12;
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset - offsetChange);
                e.Handled = true;
            }
        }

        private async void RegisterBtn_Click(object sender, RoutedEventArgs e)
        {
            var timeValidation = AntiTamperingService.ValidateAndRecord();
            if (!timeValidation.IsValid)
            {
                ShowStatus("The device clock changed backwards. Correct the date and time before submitting registration.", Brushes.IndianRed);
                MessageBox.Show(
                    timeValidation.Message,
                    "Device time needs attention",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var validationMessage = ValidateRegistration();
            if (validationMessage is not null)
            {
                ShowStatus(validationMessage, Brushes.IndianRed);
                return;
            }

            RegisterBtn.IsEnabled = false;
            RegisterBtnText.Text = "REGISTERING...";
            ShowStatus("Submitting the full registration in one step...", Brushes.SteelBlue);

            try
            {
                SaveRegistrationDraft();
                var registration = await CompleteRegistrationAsync();
                var customerId = registration.Customer.Id;
                var deviceId = registration.Device.Id;
                var contract = registration.Contract;
                var contractId = contract.Id;
                if (string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(contractId))
                    throw new InvalidOperationException("Registration returned incomplete records.");
                if (string.IsNullOrWhiteSpace(registration.PaymentUrl))
                    throw new InvalidOperationException("Registration did not return a payment link.");

                PaymentQrCache.Save(deviceId, registration.PaymentUrl);

                RegisterProgressBar.Width = RegisterBtn.ActualWidth;
                foreach (var voucher in registration.Vouchers)
                {
                    if (!LicenseCache.SaveOfflineVoucher(voucher))
                        throw new InvalidOperationException("Temporary payment vouchers could not be cached.");
                }

                if (registration.PermanentLicense == null || !LicenseCache.SaveOfflineVoucher(registration.PermanentLicense))
                    throw new InvalidOperationException("Permanent ownership license could not be cached.");

                AuthService.SetRegistrationSnapshot(
                    deviceId,
                    contractId,
                    contract.ContractNumber ?? ContractNumberTextBox.Text.Trim(),
                    contract.Device?.SerialNumber ?? DeviceSerialTextBox.Text.Trim(),
                    ManufacturerTextBox.Text.Trim(),
                    ModelTextBox.Text.Trim(),
                    contract.Currency ?? CurrencyComboBox.Text.Trim().ToUpperInvariant(),
                    contract.DevicePrice ?? decimal.Parse(DevicePriceTextBox.Text.Trim(), CultureInfo.InvariantCulture),
                    contract.DepositAmount ?? decimal.Parse(DepositTextBox.Text.Trim(), CultureInfo.InvariantCulture),
                    contract.InstallmentAmount ?? decimal.Parse(InstallmentAmountTextBox.Text.Trim(), CultureInfo.InvariantCulture),
                    contract.InstallmentCount ?? int.Parse(InstallmentCountTextBox.Text.Trim(), CultureInfo.InvariantCulture),
                    contract.FirstDueDate ?? FirstDueDatePicker.SelectedDate?.Date,
                    registration.PaymentUrl,
                    registration.DeviceClientToken);

                RegisterBtnText.Text = "COMPLETE";
                RegisterBtn.Background = new SolidColorBrush(Color.FromRgb(58, 87, 65));
                ShowStatus("Registration completed: payment QR and offline unlock verification are ready.", Brushes.ForestGreen);
                await System.Threading.Tasks.Task.Delay(600);
                RegisterBtnText.Text = "OPENING DASHBOARD...";
                AuthService.SetDeviceContext(deviceId, contractId);
                _registrationCompleted = true;
                _draftSaveTimer.Stop();
                RegistrationDraftStore.Clear(AuthService.DealerSlug);
                AppNavigator.Instance.ShowDashboard(deviceId, contractId);
                Close();
            }
            catch (Exception ex)
            {
                ShowStatus($"Registration failed: {ex.Message}", Brushes.IndianRed);
            }
            finally
            {
                RegisterBtn.IsEnabled = true;
            }
        }

        private async Task<RegistrationData> CompleteRegistrationAsync()
        {
            var currency = CurrencyComboBox.Text.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(currency))
            {
                throw new InvalidOperationException("Select the contract currency before continuing.");
            }

            var customerPayload = new Dictionary<string, object?>
            {
                ["firstName"] = CustomerFirstNameTextBox.Text.Trim(),
                ["lastName"] = CustomerLastNameTextBox.Text.Trim(),
                ["metadata"] = new { source = "desktop-registration" }
            };

            var email = CustomerEmailTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(email))
            {
                customerPayload["email"] = email;
            }

            var phone = CustomerPhoneTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(phone))
            {
                customerPayload["phone"] = phone;
            }

            var address = CustomerAddressTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(address))
            {
                customerPayload["address"] = address;
            }

            var city = CustomerCityTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(city))
            {
                customerPayload["city"] = city;
            }

            var state = CustomerStateTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(state))
            {
                customerPayload["state"] = state;
            }

            var country = GetCountryCode(CountryComboBox.Text.Trim());
            if (!string.IsNullOrWhiteSpace(country))
            {
                customerPayload["country"] = country;
            }

            var devicePrice = decimal.Parse(DevicePriceTextBox.Text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var deposit = decimal.Parse(DepositTextBox.Text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var installmentAmount = decimal.Parse(InstallmentAmountTextBox.Text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var installmentCount = int.Parse(InstallmentCountTextBox.Text.Trim(), System.Globalization.CultureInfo.InvariantCulture);

            var contractPayload = new Dictionary<string, object?>
            {
                ["contractNumber"] = ContractNumberTextBox.Text.Trim(),
                ["currency"] = currency,
                ["devicePrice"] = devicePrice,
                ["deposit"] = deposit,
                ["installmentAmount"] = installmentAmount,
                ["installmentCount"] = installmentCount,
                ["paymentPlan"] = GetSelectedPaymentPlan(),
                ["metadata"] = new { source = "desktop-registration" }
            };

            if (FirstDueDatePicker.SelectedDate.HasValue)
            {
                contractPayload["firstDueDate"] = FirstDueDatePicker.SelectedDate.Value;
            }

            var payload = new Dictionary<string, object?>
            {
                ["customer"] = customerPayload,
                ["device"] = new Dictionary<string, object?>
                {
                    ["serialNumber"] = DeviceSerialTextBox.Text.Trim(),
                    ["manufacturer"] = ManufacturerTextBox.Text.Trim(),
                    ["model"] = ModelTextBox.Text.Trim(),
                    ["hardwareFingerprint"] = HardwareFingerprintTextBox.Text.Trim(),
                    ["metadata"] = new { mac = DeviceMacAddressTextBox.Text.Trim() }
                },
                ["contract"] = contractPayload
            };

            var result = await _apiClient.CompleteRegistrationAsync(payload);
            if (string.IsNullOrWhiteSpace(result.Customer.Id) || !Guid.TryParse(result.Customer.Id, out _))
            {
                throw new InvalidOperationException("Registration returned an invalid customer identifier.");
            }

            if (string.IsNullOrWhiteSpace(result.Device.Id) || !Guid.TryParse(result.Device.Id, out _))
            {
                throw new InvalidOperationException("Registration returned an invalid device identifier.");
            }

            if (string.IsNullOrWhiteSpace(result.Contract.Id) || !Guid.TryParse(result.Contract.Id, out _))
            {
                throw new InvalidOperationException("Registration returned an invalid contract identifier.");
            }

            return result;
        }

        private void PopulateAutoFields(string? dealerEmail, string? dealerName)
        {
            DealerIdTextBox.Text = AuthService.DealerSlug ?? AuthService.DealerName ?? "UNKNOWN";
            RegenerateDeviceIdentityFields();
            ManufacturerTextBox.Text = GetManufacturer();
            ModelTextBox.Text = GetModel();
            DeviceMacAddressTextBox.Text = GetMacAddress();

            if (!string.IsNullOrWhiteSpace(dealerEmail))
                CustomerEmailTextBox.Text = dealerEmail;

            if (!string.IsNullOrWhiteSpace(dealerName))
                CustomerFirstNameTextBox.Text = dealerName;
        }

        private void PopulateCountryCurrencyLists()
        {
            var regionInfos = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
                .Select(c =>
                {
                    try
                    {
                        return new RegionInfo(c.Name);
                    }
                    catch
                    {
                        return null;
                    }
                })
                .Where(r => r != null)
                .Select(r => r!)
                .DistinctBy(r => r.TwoLetterISORegionName)
                .OrderBy(r => r.EnglishName)
                .ToList();

            CountryComboBox.ItemsSource = regionInfos
                .Select(r => $"{r.TwoLetterISORegionName} - {r.EnglishName}")
                .ToList();

            var currencyCodes = regionInfos
                .Select(r => r.ISOCurrencySymbol)
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Distinct()
                .OrderBy(code => code)
                .ToList();

            CurrencyComboBox.ItemsSource = currencyCodes;
        }

        private void GenerateContractNumber()
        {
            ContractNumberTextBox.Text = $"PX-{AntiTamperingService.GetTrustedUtcNow():yyyyMMddHHmmss}-{Random.Shared.Next(1000, 9999)}";
        }

        private RegistrationDraft CreateRegistrationDraft() => new RegistrationDraft
        {
            DealerSlug = AuthService.DealerSlug ?? string.Empty,
            ContractNumber = ContractNumberTextBox.Text.Trim(),
            CustomerFirstName = CustomerFirstNameTextBox.Text,
            CustomerLastName = CustomerLastNameTextBox.Text,
            CustomerEmail = CustomerEmailTextBox.Text,
            CustomerPhone = CustomerPhoneTextBox.Text,
            CustomerAddress = CustomerAddressTextBox.Text,
            CustomerCity = CustomerCityTextBox.Text,
            CustomerState = CustomerStateTextBox.Text,
            CustomerCountry = CountryComboBox.Text,
            Manufacturer = ManufacturerTextBox.Text,
            Model = ModelTextBox.Text,
            DeviceSerialNumber = DeviceSerialTextBox.Text,
            HardwareFingerprint = HardwareFingerprintTextBox.Text,
            DeviceMacAddress = DeviceMacAddressTextBox.Text,
            DevicePrice = DevicePriceTextBox.Text,
            Currency = CurrencyComboBox.Text,
            Deposit = DepositTextBox.Text,
            PaymentPlan = GetSelectedPaymentPlan(),
            InstallmentCount = InstallmentCountTextBox.Text,
            FirstDueDate = FirstDueDatePicker.SelectedDate
        };

        private void RestoreDraft(RegistrationDraft draft)
        {
            if (!string.Equals(draft.DealerSlug, AuthService.DealerSlug, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(draft.ContractNumber))
                return;
            ContractNumberTextBox.Text = draft.ContractNumber;
            CustomerFirstNameTextBox.Text = draft.CustomerFirstName;
            CustomerLastNameTextBox.Text = draft.CustomerLastName;
            CustomerEmailTextBox.Text = draft.CustomerEmail;
            CustomerPhoneTextBox.Text = draft.CustomerPhone;
            CustomerAddressTextBox.Text = draft.CustomerAddress;
            CustomerCityTextBox.Text = draft.CustomerCity;
            CustomerStateTextBox.Text = draft.CustomerState;
            CountryComboBox.Text = draft.CustomerCountry;
            ManufacturerTextBox.Text = draft.Manufacturer;
            ModelTextBox.Text = draft.Model;
            DeviceSerialTextBox.Text = draft.DeviceSerialNumber;
            HardwareFingerprintTextBox.Text = draft.HardwareFingerprint;
            DeviceMacAddressTextBox.Text = draft.DeviceMacAddress;
            DevicePriceTextBox.Text = draft.DevicePrice;
            CurrencyComboBox.Text = draft.Currency;
            DepositTextBox.Text = draft.Deposit;
            WeeklyRadioButton.IsChecked = draft.PaymentPlan == "weekly";
            MonthlyRadioButton.IsChecked = draft.PaymentPlan == "monthly";
            YearlyRadioButton.IsChecked = draft.PaymentPlan == "yearly";
            InstallmentCountTextBox.Text = draft.InstallmentCount;
            FirstDueDatePicker.SelectedDate = draft.FirstDueDate;
        }

        private void SaveRegistrationDraft() => RegistrationDraftStore.Save(CreateRegistrationDraft());

        private void RegistrationDraftTextChanged(object sender, TextChangedEventArgs e) => ScheduleRegistrationDraftSave();
        private void RegistrationDraftFieldChanged(object sender, RoutedEventArgs e) => ScheduleRegistrationDraftSave();
        private void RegistrationDraftSelectionChanged(object sender, SelectionChangedEventArgs e) => ScheduleRegistrationDraftSave();
        private void RegistrationDraftDateChanged(object? sender, SelectionChangedEventArgs e) => ScheduleRegistrationDraftSave();

        private void ScheduleRegistrationDraftSave()
        {
            if (!_isInitializing && IsLoaded && !_registrationCompleted)
            {
                _draftSaveTimer.Stop();
                _draftSaveTimer.Start();
            }
        }

        private void RegistrationDraftSaveTimer_Tick(object? sender, EventArgs e)
        {
            _draftSaveTimer.Stop();
            if (_registrationCompleted) return;
            try { SaveRegistrationDraft(); }
            catch (Exception ex) { ShowStatus($"Registration draft could not be saved securely: {ex.Message}", Brushes.IndianRed); }
        }

        private void RegistrationWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            _draftSaveTimer.Stop();
            if (_registrationCompleted || _isInitializing) return;
            try { SaveRegistrationDraft(); }
            catch { /* Submission reports an encryption or disk error before contacting the API. */ }
        }

        private void SetDefaultFirstDueDate(int daysToAdd = 7)
        {
            FirstDueDatePicker.SelectedDate = AntiTamperingService.GetTrustedUtcNow().ToLocalTime().Date.AddDays(daysToAdd);
        }

        private static long ConvertToPesewas(decimal amount)
        {
            return (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        }

        private string GetSelectedPaymentPlan()
        {
            if (WeeklyRadioButton.IsChecked == true)
                return "weekly";

            if (MonthlyRadioButton.IsChecked == true)
                return "monthly";

            return "yearly";
        }

        private int GetTemporaryLicenseValidityDays()
        {
            if (WeeklyRadioButton.IsChecked == true)
                return 7;

            if (MonthlyRadioButton.IsChecked == true)
                return 30;

            return 365;
        }

        private void UpdateInstallmentPlan()
        {
            if (DevicePriceTextBox == null || DepositTextBox == null || InstallmentAmountTextBox == null || InstallmentCountTextBox == null || WeeklyRadioButton == null || MonthlyRadioButton == null || FirstDueDatePicker == null)
            {
                return;
            }

            var devicePriceText = DevicePriceTextBox.Text?.Trim() ?? string.Empty;
            var depositText = DepositTextBox.Text?.Trim() ?? string.Empty;

            if (!decimal.TryParse(devicePriceText, NumberStyles.Number, CultureInfo.InvariantCulture, out var devicePrice)
                || !decimal.TryParse(depositText, NumberStyles.Number, CultureInfo.InvariantCulture, out var deposit))
            {
                InstallmentAmountTextBox.Text = string.Empty;
                InstallmentCountTextBox.Text = string.Empty;
                UpdatePlanSummary(null, null, null);
                return;
            }

            var remaining = devicePrice - deposit;
            if (remaining <= 0m)
            {
                InstallmentAmountTextBox.Text = string.Empty;
                InstallmentCountTextBox.Text = string.Empty;
                UpdatePlanSummary(null, null, null);
                return;
            }

            int dueDays;
            if (WeeklyRadioButton.IsChecked == true)
            {
                dueDays = 7;
            }
            else if (MonthlyRadioButton.IsChecked == true)
            {
                dueDays = 30;
            }
            else
            {
                dueDays = 365;
            }

            if (!int.TryParse(InstallmentCountTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var installmentCount)
                || installmentCount < 1
                || installmentCount > MaxInstallmentCount)
            {
                InstallmentAmountTextBox.Text = string.Empty;
                UpdatePlanSummary(null, null, null);
                return;
            }

            var remainingPesewas = ConvertToPesewas(remaining);
            var baseInstallmentPesewas = remainingPesewas / installmentCount;

            if (baseInstallmentPesewas <= 0)
            {
                InstallmentAmountTextBox.Text = string.Empty;
                InstallmentCountTextBox.Text = string.Empty;
                UpdatePlanSummary(null, null, null);
                return;
            }

            var installmentAmount = baseInstallmentPesewas / 100m;

            InstallmentAmountTextBox.Text = installmentAmount.ToString("0.00", CultureInfo.InvariantCulture);
            UpdatePlanSummary(remaining, installmentAmount, GetSelectedPaymentPlan());
            SetDefaultFirstDueDate(dueDays);
        }

        private void UpdatePlanSummary(decimal? balance, decimal? installmentAmount, string? paymentPlan)
        {
            var currency = CurrencyComboBox?.Text?.Trim().ToUpperInvariant();

            if (!balance.HasValue || !installmentAmount.HasValue || string.IsNullOrWhiteSpace(paymentPlan))
            {
                BalanceToFinanceTextBlock.Text = string.IsNullOrWhiteSpace(currency) ? "Select currency" : $"{currency} 0.00";
                EstimatedPaymentTextBlock.Text = string.IsNullOrWhiteSpace(currency) ? "Select currency" : $"{currency} 0.00 weekly";
                return;
            }

            BalanceToFinanceTextBlock.Text = $"{currency} {balance.Value:0.00}";
            EstimatedPaymentTextBlock.Text = $"{currency} {installmentAmount.Value:0.00} {paymentPlan}";
        }

        private string GetCountryCode(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            var trimmed = text.Trim();
            if (trimmed.Length == 2 && trimmed.All(char.IsLetter))
                return trimmed.ToUpperInvariant();

            var candidate = trimmed.Split('-', 2)[0].Trim();
            if (candidate.Length == 2 && candidate.All(char.IsLetter))
                return candidate.ToUpperInvariant();

            var region = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
                .Select(c =>
                {
                    try { return new RegionInfo(c.Name); }
                    catch { return null; }
                })
                .Where(r => r != null)
                .Select(r => r!)
                .FirstOrDefault(r => string.Equals(r.EnglishName, trimmed, StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(r.NativeName, trimmed, StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(r.TwoLetterISORegionName, trimmed, StringComparison.OrdinalIgnoreCase));

            return region?.TwoLetterISORegionName ?? string.Empty;
        }

        private void InstallmentFrequency_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || !IsLoaded)
                return;

            InstallmentCountTextBox.Text = GetDefaultInstallmentCount().ToString(CultureInfo.InvariantCulture);
            UpdateInstallmentPlan();
        }

        private int GetDefaultInstallmentCount()
        {
            if (WeeklyRadioButton.IsChecked == true)
                return 7;

            if (MonthlyRadioButton.IsChecked == true)
                return 12;

            return 1;
        }

        private void InstallmentInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing || !IsLoaded)
                return;

            UpdateInstallmentPlan();
        }

        private void InstallmentCountTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing || !IsLoaded)
                return;

            UpdateInstallmentPlan();
        }

        private void CurrencyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || !IsLoaded)
                return;

            UpdateInstallmentPlan();
        }

        private string? ValidateRegistration()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(DeviceSerialTextBox.Text))
                errors.Add("Enter a device serial number.");

            if (string.IsNullOrWhiteSpace(ManufacturerTextBox.Text))
                errors.Add("Enter the device manufacturer.");

            if (string.IsNullOrWhiteSpace(ModelTextBox.Text))
                errors.Add("Enter the device model.");

            if (string.IsNullOrWhiteSpace(HardwareFingerprintTextBox.Text))
                errors.Add("Enter the hardware fingerprint.");

            if (string.IsNullOrWhiteSpace(CustomerFirstNameTextBox.Text))
                errors.Add("Enter the customer first name.");

            if (string.IsNullOrWhiteSpace(CustomerLastNameTextBox.Text))
                errors.Add("Enter the customer last name.");

            if (!string.IsNullOrWhiteSpace(CustomerEmailTextBox.Text) && !Regex.IsMatch(CustomerEmailTextBox.Text.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                errors.Add("Enter a valid customer email address.");

            if (string.IsNullOrWhiteSpace(DepositTextBox.Text) && string.IsNullOrWhiteSpace(DevicePriceTextBox.Text))
                errors.Add("Enter the device price and deposit values.");

            if (string.IsNullOrWhiteSpace(CountryComboBox.Text))
                errors.Add("Choose a country.");

            if (!decimal.TryParse(DevicePriceTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var devicePrice) || devicePrice <= 0)
                errors.Add("Enter a valid device price.");

            if (!decimal.TryParse(DepositTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var deposit) || deposit < 0)
                errors.Add("Enter a valid deposit amount.");

            if (!decimal.TryParse(InstallmentAmountTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var installmentAmount) || installmentAmount <= 0)
                errors.Add("Enter a valid installment amount.");

            if (!int.TryParse(InstallmentCountTextBox.Text.Trim(), out var installmentCount)
                || installmentCount < 1
                || installmentCount > MaxInstallmentCount)
                errors.Add($"Enter an installment count between 1 and {MaxInstallmentCount}.");

            if (!FirstDueDatePicker.SelectedDate.HasValue)
                errors.Add("Choose a first due date.");

            if (errors.Count == 0 && deposit > devicePrice)
                errors.Add("Deposit cannot exceed the device price.");

            if (errors.Count == 0 && FirstDueDatePicker.SelectedDate.HasValue && FirstDueDatePicker.SelectedDate.Value.Date < AntiTamperingService.GetTrustedUtcNow().ToLocalTime().Date)
                errors.Add("First due date cannot be in the past.");

            if (errors.Count == 0)
            {
                var currency = CurrencyComboBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(currency))
                    errors.Add("Choose a currency.");
            }

            return errors.Count == 0 ? null : errors[0];
        }

        private static bool IsDuplicateDeviceError(HttpStatusCode statusCode, string body)
        {
            return statusCode == HttpStatusCode.Conflict
                || body.Contains("DEVICE_ALREADY_EXISTS", StringComparison.OrdinalIgnoreCase)
                || body.Contains("\"code\":\"CONFLICT\"", StringComparison.OrdinalIgnoreCase)
                || body.Contains("already exists", StringComparison.OrdinalIgnoreCase);
        }

        private string BuildDealerReference(string? dealerEmail, string? dealerName)
        {
            var seed = string.Join("|", new[]
            {
                dealerEmail ?? string.Empty,
                dealerName ?? string.Empty,
                Environment.MachineName
            });

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
            return new Guid(hash.Take(16).ToArray()).ToString();
        }

        private void RegenerateDeviceIdentityFields()
        {
            DeviceSerialTextBox.Text = GenerateDeviceSerialNumber();
            HardwareFingerprintTextBox.Text = GenerateHardwareFingerprint();
        }

        private string GenerateDeviceSerialNumber()
        {
            var seed = $"{Environment.MachineName}|{Environment.UserName}|{Environment.OSVersion.VersionString}|{AntiTamperingService.GetTrustedUtcNow():yyyyMMddHHmmssfff}|{Guid.NewGuid():N}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
            return $"PC-{Convert.ToHexString(hash).Substring(0, 16).ToUpperInvariant()}";
        }

        private string GenerateHardwareFingerprint()
        {
            return HardwareIdentifier.GetStableFingerprint();
        }

        private string GetManufacturer()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Microsoft Corporation" : "Unknown Manufacturer";
        }

        private string GetModel()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? $"Windows PC ({Environment.OSVersion.VersionString})"
                : "Unknown Model";
        }

        private string GetMacAddress()
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;

                var address = nic.GetPhysicalAddress();
                if (address == null || address.GetAddressBytes().Length == 0)
                    continue;

                return string.Join("-", address.GetAddressBytes().Select(b => b.ToString("X2")));
            }

            return "00-00-00-00-00-00";
        }

        private void ShowStatus(string message, Brush color)
        {
            RegisterInfoText.Text = message;
            RegisterInfoText.Foreground = color;
        }

        private sealed class ApiResponse<T>
        {
            public T? Data { get; set; }
        }

        private sealed class CustomerData
        {
            public string Id { get; set; } = string.Empty;
        }

        private sealed class DeviceData
        {
            public string Id { get; set; } = string.Empty;
        }

        private sealed class ContractData
        {
            public string Id { get; set; } = string.Empty;
        }
    }
}
