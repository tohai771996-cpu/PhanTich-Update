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
        private readonly string _encVaultPath;
        private string _privateKeyXml;
        private readonly ObservableCollection<IssuedKeyRow> _history = new ObservableCollection<IssuedKeyRow>();

        public MainWindow()
        {
            InitializeComponent();
            _keyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ht_license_keys");
            _privKeyPath = Path.Combine(_keyDir, "HT_FullClone_PrivateKey.xml");
            _historyCsvPath = Path.Combine(_keyDir, "issued_keys.csv");
            _encVaultPath = ResolveEncVaultPath();

            DgHistory.ItemsSource = _history;
            TxtMachineId.Text = MachineFingerprint.GetCurrentMachineId();
            DpExpiry.SelectedDate = DateTime.Today.AddYears(1);

            LoadPrivateKey();
            LoadHistory();
        }

        private static string ResolveEncVaultPath()
        {
            // Prefer source folder when running inside repo so exported .enc is ready for git commit
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            DirectoryInfo cur = new DirectoryInfo(baseDir);
            for (int i = 0; i < 6 && cur != null; i++)
            {
                if (File.Exists(Path.Combine(cur.FullName, "HT.LicenseGen.csproj")))
                    return Path.Combine(cur.FullName, "HT_FullClone_PrivateKey.enc");
                cur = cur.Parent;
            }
            return Path.Combine(baseDir, "HT_FullClone_PrivateKey.enc");
        }

        private void LoadPrivateKey()
        {
            if (File.Exists(_privKeyPath))
            {
                _privateKeyXml = File.ReadAllText(_privKeyPath, Encoding.UTF8);
                TxtKeyStatus.Text = "Private Key RSA-2048 OK";
                BdgKeyStatus.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x5F, 0x46));
                BtnVaultAction.Content = "Mã hóa → .enc (đẩy Git)";
                LblVaultInfo.Text = File.Exists(_encVaultPath)
                    ? "Đã có bản mã hóa .enc (an toàn để đẩy Git)."
                    : "Nhập mật khẩu ≥6 ký tự để xuất file .enc đồng bộ sang máy công ty.";
            }
            else if (File.Exists(_encVaultPath))
            {
                _privateKeyXml = null;
                TxtKeyStatus.Text = "CẦN NHẬP MẬT KHẨU .ENC";
                BdgKeyStatus.Background = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09));
                BtnVaultAction.Content = "Giải mã .enc → Mở khóa";
                LblVaultInfo.Text = "Tìm thấy HT_FullClone_PrivateKey.enc — nhập mật khẩu để mở khóa máy này.";
            }
            else
            {
                _privateKeyXml = null;
                TxtKeyStatus.Text = "THIẾU PRIVATE KEY!";
                BdgKeyStatus.Background = new SolidColorBrush(Color.FromRgb(0x99, 0x1B, 0x1B));
                BtnVaultAction.IsEnabled = false;
                LblVaultInfo.Text = $"Chưa có {_privKeyPath} hoặc HT_FullClone_PrivateKey.enc.";
            }
        }

        private void BtnVaultAction_Click(object sender, RoutedEventArgs e)
        {
            string pwd = PwdVault.Password ?? string.Empty;
            try
            {
                if (!string.IsNullOrWhiteSpace(_privateKeyXml))
                {
                    // Export AES-256 encrypted .enc for safe Git sync
                    string enc = PrivateKeyVault.Encrypt(_privateKeyXml, pwd);
                    File.WriteAllText(_encVaultPath, enc, new UTF8Encoding(false));
                    PwdVault.Clear();
                    LblVaultInfo.Text = $"✓ Đã mã hóa AES-256 thành công: {Path.GetFileName(_encVaultPath)}";
                    LblFeedback.Text = $"✓ Đã xuất file mã hóa an toàn tại: {_encVaultPath} (bạn có thể commit & push lên Git!).";
                }
                else if (File.Exists(_encVaultPath))
                {
                    // Unlock from .enc on office PC and install into local ~/.ht_license_keys/
                    string encText = File.ReadAllText(_encVaultPath, Encoding.UTF8);
                    string decXml = PrivateKeyVault.Decrypt(encText, pwd);
                    if (!Directory.Exists(_keyDir)) Directory.CreateDirectory(_keyDir);
                    File.WriteAllText(_privKeyPath, decXml, new UTF8Encoding(false));
                    PwdVault.Clear();
                    LoadPrivateKey();
                    LblFeedback.Text = $"✓ Đã giải mã & cài Private Key thành công vào {_privKeyPath}! Sẵn sàng cấp Key.";
                }
            }
            catch (Exception ex)
            {
                LblVaultInfo.Text = "✗ " + ex.Message;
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
