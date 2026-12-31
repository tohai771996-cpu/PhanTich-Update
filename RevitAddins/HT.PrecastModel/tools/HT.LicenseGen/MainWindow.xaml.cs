using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HT.PrecastModel.Core.Licensing;

namespace HT.LicenseGen
{
    public sealed class IssuedKeyRow
    {
        public string Issued { get; set; }
        public string User { get; set; }
        public string MachineId { get; set; }
        public string Expiry { get; set; }
        public string KeyPreview { get; set; }
    }

    public partial class MainWindow : Window
    {
        private readonly string _keyDir;
        private readonly string _privKeyPath;
        private readonly string _historyCsvPath;
        private string _privateKeyXml;
        private readonly ObservableCollection<IssuedKeyRow> _history = new ObservableCollection<IssuedKeyRow>();

        public MainWindow()
        {
            InitializeComponent();
            _keyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ht_license_keys");
            _privKeyPath = Path.Combine(_keyDir, "HT_FullClone_PrivateKey.xml");
            _historyCsvPath = Path.Combine(_keyDir, "issued_keys.csv");

            DgHistory.ItemsSource = _history;
            TxtMachineId.Text = MachineFingerprint.GetCurrentMachineId();
            DpExpiry.SelectedDate = DateTime.Today.AddYears(1);

            LoadPrivateKey();
            LoadHistory();
        }

        private void LoadPrivateKey()
        {
            if (File.Exists(_privKeyPath))
            {
                _privateKeyXml = File.ReadAllText(_privKeyPath, Encoding.UTF8);
                TxtKeyStatus.Text = "Private Key RSA-2048 OK";
                BdgKeyStatus.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x5F, 0x46));
            }
            else
            {
                TxtKeyStatus.Text = "THIẾU PRIVATE KEY!";
                BdgKeyStatus.Background = new SolidColorBrush(Color.FromRgb(0x99, 0x1B, 0x1B));
                LblFeedback.Text = $"Không tìm thấy {_privKeyPath}. Hãy kiểm tra bản sao lưu Private Key của bạn!";
            }
        }

        private void LoadHistory()
        {
            _history.Clear();
            if (!File.Exists(_historyCsvPath)) return;
            try
            {
                string[] lines = File.ReadAllLines(_historyCsvPath, Encoding.UTF8);
                for (int i = lines.Length - 1; i >= 1; i--)
                {
                    string[] cols = lines[i].Split(',');
                    if (cols.Length < 5) continue;
                    _history.Add(new IssuedKeyRow
                    {
                        Issued = cols[0],
                        User = cols[1],
                        MachineId = cols[2],
                        Expiry = cols[3],
                        KeyPreview = cols[4].Length > 34 ? cols[4].Substring(0, 34) + "..." : cols[4]
                    });
                }
            }
            catch { }
        }

        private void AppendHistory(LicensePayload p, string key)
        {
            try
            {
                if (!Directory.Exists(_keyDir)) Directory.CreateDirectory(_keyDir);
                bool needHeader = !File.Exists(_historyCsvPath);
                using (var sw = new StreamWriter(_historyCsvPath, append: true, encoding: new UTF8Encoding(false)))
                {
                    if (needHeader)
                        sw.WriteLine("IssuedUtc,UserName,MachineId,Expiry,LicenseKey");
                    string safeUser = (p.UserName ?? string.Empty).Replace(",", " ");
                    sw.WriteLine($"{p.IssuedUtc:yyyy-MM-dd},{safeUser},{p.MachineId},{p.ExpiryDisplay},{key}");
                }
                LoadHistory();
            }
            catch { }
        }

        private void BtnUseLocalMachine_Click(object sender, RoutedEventArgs e)
        {
            TxtMachineId.Text = MachineFingerprint.GetCurrentMachineId();
            LblFeedback.Text = $"Đã điền Mã Máy hiện tại: {TxtMachineId.Text}";
        }

        private void CboDuration_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DpExpiry == null) return;
            int idx = CboDuration.SelectedIndex;
            DpExpiry.IsEnabled = idx == 5;
            if (idx == 0) DpExpiry.SelectedDate = DateTime.Today.AddDays(30);
            else if (idx == 1) DpExpiry.SelectedDate = DateTime.Today.AddDays(90);
            else if (idx == 2) DpExpiry.SelectedDate = DateTime.Today.AddDays(180);
            else if (idx == 3) DpExpiry.SelectedDate = DateTime.Today.AddYears(1);
        }

        private void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_privateKeyXml))
            {
                MessageBox.Show($"Không tìm thấy Private Key tại:\n{_privKeyPath}", "Thiếu Private Key", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string mid = (TxtMachineId.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(mid) || (mid != "*" && !mid.StartsWith("HT-")))
            {
                LblFeedback.Text = "Mã Máy không hợp lệ (phải có dạng HT-XXXX-XXXX-XXXX-XXXX hoặc *).";
                return;
            }

            string user = (TxtUserName.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(user)) user = "HPCE User";

            DateTime? expiry = null;
            int idx = CboDuration.SelectedIndex;
            if (idx == 0) expiry = DateTime.UtcNow.Date.AddDays(30);
            else if (idx == 1) expiry = DateTime.UtcNow.Date.AddDays(90);
            else if (idx == 2) expiry = DateTime.UtcNow.Date.AddDays(180);
            else if (idx == 3) expiry = DateTime.UtcNow.Date.AddYears(1);
            else if (idx == 4) expiry = null; // Lifetime
            else expiry = (DpExpiry.SelectedDate ?? DateTime.Today.AddYears(1)).Date;

            var payload = new LicensePayload
            {
                MachineId = mid,
                UserName = user,
                IssuedUtc = DateTime.UtcNow.Date,
                ExpiresUtc = expiry
            };

            string key = FullCloneLicenseService.SignLicense(payload, _privateKeyXml);
            TxtGeneratedKey.Text = key;

            // Self-verify against embedded Public Key before logging!
            LicenseValidationResult check = FullCloneLicenseService.ValidateKey(
                key, mid == "*" ? "HT-0000-0000-0000-0000" : mid, DateTime.UtcNow.Date);

            if (!check.IsValid)
            {
                LblFeedback.Text = "CẢNH BÁO: Private Key không khớp Public Key nhúng trong HT.PrecastModel! " + check.Message;
                return;
            }

            AppendHistory(payload, key);
            try { Clipboard.SetText(key); } catch { }
            LblFeedback.Text = $"✓ Đã ký License hợp lệ cho {user} ({mid}) — Hạn: {payload.ExpiryDisplay} (đã tự động Copy vào Clipboard!).";
        }

        private void BtnCopyKey_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtGeneratedKey.Text)) return;
            try
            {
                Clipboard.SetText(TxtGeneratedKey.Text.Trim());
                LblFeedback.Text = "Đã Copy License Key vào Clipboard.";
            }
            catch { }
        }

        private void BtnVerifyKey_Click(object sender, RoutedEventArgs e)
        {
            string mid = (TxtMachineId.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(mid)) mid = MachineFingerprint.GetCurrentMachineId();
            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                TxtGeneratedKey.Text, mid, DateTime.UtcNow.Date);
            LblFeedback.Text = (res.IsValid ? "✓ HỢP LỆ: " : "✗ KHÔNG HỢP LỆ: ") + res.Message;
        }
    }
}
