using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HT.PrecastModel.Core.Licensing
{
    /// <summary>
    /// RSA-2048 + SHA-256 Offline Signed License validator &amp; storage for Package C (Full Clone 3.0).
    /// Only the PUBLIC key is embedded here; the PRIVATE key resides exclusively on the owner's workstation.
    /// Format: HTPRO1.&lt;Base64Url(Payload)&gt;.&lt;Base64Url(Signature)&gt;
    /// Payload: V1|&lt;MachineId&gt;|FULLCLONE|&lt;UserName&gt;|&lt;yyyy-MM-dd or NEVER&gt;|&lt;Issued yyyy-MM-dd&gt;
    /// </summary>
    public static class FullCloneLicenseService
    {
        public const string LicensePrefix = "HTPRO1";
        public const string FeatureFullClone = "FULLCLONE";

        // RSA-2048 Public Key ONLY (safe to ship inside HT.PrecastModel.dll; cannot sign or forge keys!)
        public const string EmbeddedPublicKeyXml =
            "<RSAKeyValue><Modulus>xoi0bUlceJjSKZA1oLMKVvM0rTixDMXqftZIYH4fu0kh2/S4oATd8A2ibLvCfNWchz51Z7QqXoNpi44TKTIOYOQEmKqd4ytVClyivksownGARrLymVF/difZu8gjbgaJkeJ5YNx5PKIr6cuzb1foyD5hFs4UEZUNsfz4EJx1ACs3MdBgaqj8skwVlzlTLm6w+Or56LPptUHtWLlttax4by7xGkNtgiILKOEUvzQkWwxeSMgdK2AbXTeR7CP08WRKk8QnlxlDTzrJVYN62rl4XYkc4W6ZidwuYTVhxwzAXpUzC7AVzxgDjCfBzgBAGAnLd4F/hHerZ/YMiLdsqXYyXQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        public static string GetLicenseFilePath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(appData, "HT_Tool", "FullClone.lic");
        }

        public static LicenseValidationResult ValidateInstalledLicense(string overrideFilePath = null)
        {
            string path = overrideFilePath ?? GetLicenseFilePath();
            if (!File.Exists(path))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.Missing,
                    Message = "Gói C (Full Clone 3.0) chưa được kích hoạt License trên máy này."
                };
            }

            try
            {
                string key = File.ReadAllText(path, Encoding.UTF8);
                return ValidateKey(key, MachineFingerprint.GetCurrentMachineId(), DateTime.UtcNow.Date, EmbeddedPublicKeyXml);
            }
            catch (Exception ex)
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFormat,
                    Message = "Không thể đọc file License: " + ex.Message
                };
            }
        }

        public static LicenseValidationResult ActivateAndSaveLicense(string licenseKey, string overrideFilePath = null)
        {
            string cleanKey = NormalizeLicenseKey(licenseKey);
            LicenseValidationResult res = ValidateKey(
                cleanKey,
                MachineFingerprint.GetCurrentMachineId(),
                DateTime.UtcNow.Date,
                EmbeddedPublicKeyXml);

            if (!res.IsValid)
                return res;

            string path = overrideFilePath ?? GetLicenseFilePath();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tmp = path + ".tmp";
            File.WriteAllText(tmp, cleanKey, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Delete(path);
            File.Move(tmp, path);
            return res;
        }

        public static void ClearInstalledLicense(string overrideFilePath = null)
        {
            try
            {
                string path = overrideFilePath ?? GetLicenseFilePath();
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        public static string NormalizeLicenseKey(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey)) return string.Empty;
            var sb = new StringBuilder(rawKey.Length);
            foreach (char c in rawKey)
            {
                if (!char.IsWhiteSpace(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Pure validation function (100% deterministic &amp; unit-testable with custom keys/dates/machine IDs).
        /// </summary>
        public static LicenseValidationResult ValidateKey(
            string rawKey,
            string currentMachineId,
            DateTime utcToday,
            string publicKeyXml = EmbeddedPublicKeyXml)
        {
            string clean = NormalizeLicenseKey(rawKey);
            if (string.IsNullOrEmpty(clean))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.Missing,
                    Message = "Vui lòng nhập mã License Key."
                };
            }

            string[] parts = clean.Split('.');
            if (parts.Length != 3 || !string.Equals(parts[0], LicensePrefix, StringComparison.Ordinal))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFormat,
                    Message = "Định dạng License Key không hợp lệ (phải bắt đầu bằng HTPRO1.)."
                };
            }

            byte[] payloadBytes;
            byte[] sigBytes;
            try
            {
                payloadBytes = Base64UrlDecode(parts[1]);
                sigBytes = Base64UrlDecode(parts[2]);
            }
            catch
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFormat,
                    Message = "Mã License Key bị lỗi mã hóa Base64."
                };
            }

            if (!VerifyRsaSignature(payloadBytes, sigBytes, publicKeyXml))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidSignature,
                    Message = "Chữ ký số RSA không hợp lệ — License Key giả mạo hoặc đã bị chỉnh sửa."
                };
            }

            string payloadText = Encoding.UTF8.GetString(payloadBytes);
            string[] fields = payloadText.Split('|');
            if (fields.Length < 6 || !string.Equals(fields[0], "V1", StringComparison.Ordinal))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFormat,
                    Message = "Nội dung gói License không hợp lệ."
                };
            }

            string licMachine = fields[1].Trim();
            string feature = fields[2].Trim();
            string userName = fields[3].Trim();
            string expStr = fields[4].Trim();
            string issStr = fields[5].Trim();

            if (!string.Equals(feature, FeatureFullClone, StringComparison.OrdinalIgnoreCase))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFeature,
                    Message = $"License này không dành cho Gói C ({feature})."
                };
            }

            DateTime? expiresUtc = null;
            if (!string.Equals(expStr, "NEVER", StringComparison.OrdinalIgnoreCase))
            {
                if (!DateTime.TryParseExact(expStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime expDt))
                {
                    return new LicenseValidationResult
                    {
                        Status = LicenseValidationStatus.InvalidFormat,
                        Message = "Ngày hết hạn trong License không hợp lệ."
                    };
                }
                expiresUtc = expDt.Date;
            }

            if (!DateTime.TryParseExact(issStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime issDt))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.InvalidFormat,
                    Message = "Ngày cấp trong License không hợp lệ."
                };
            }

            var payload = new LicensePayload
            {
                Version = fields[0],
                MachineId = licMachine,
                Feature = feature,
                UserName = string.IsNullOrEmpty(userName) ? "Licensed User" : userName,
                ExpiresUtc = expiresUtc,
                IssuedUtc = issDt.Date
            };

            if (!string.Equals(licMachine, "*", StringComparison.Ordinal) &&
                !string.Equals(licMachine, (currentMachineId ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.MachineMismatch,
                    Payload = payload,
                    Message = $"License này được cấp cho máy khác ({licMachine}), không khớp mã máy hiện tại ({currentMachineId})."
                };
            }

            // Anti-rollback check: reject if system clock was set > 1 day before issue date
            if (utcToday.Date < payload.IssuedUtc.AddDays(-1))
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.ClockTampered,
                    Payload = payload,
                    Message = "Đồng hồ hệ thống đang bị chỉnh lùi trước ngày cấp License."
                };
            }

            if (payload.ExpiresUtc.HasValue && utcToday.Date > payload.ExpiresUtc.Value)
            {
                return new LicenseValidationResult
                {
                    Status = LicenseValidationStatus.Expired,
                    Payload = payload,
                    Message = $"License đã hết hạn vào ngày {payload.ExpiresUtc.Value:dd/MM/yyyy}. Vui lòng liên hệ gia hạn."
                };
            }

            return new LicenseValidationResult
            {
                Status = LicenseValidationStatus.Valid,
                Payload = payload,
                Message = $"Đã kích hoạt Gói C cho {payload.UserName} (Hạn dùng: {payload.ExpiryDisplay})."
            };
        }

        /// <summary>
        /// Signs a LicensePayload using an RSA-2048 private key XML (used by HT.LicenseGen &amp; unit tests).
        /// </summary>
        public static string SignLicense(LicensePayload payload, string privateKeyXml)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (string.IsNullOrWhiteSpace(privateKeyXml)) throw new ArgumentNullException(nameof(privateKeyXml));

            string safeUser = (payload.UserName ?? "User").Replace("|", "-").Trim();
            string expStr = payload.ExpiresUtc.HasValue
                ? payload.ExpiresUtc.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "NEVER";
            string issStr = payload.IssuedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            string rawPayload = $"V1|{(payload.MachineId ?? string.Empty).Trim().ToUpperInvariant()}|{FeatureFullClone}|{safeUser}|{expStr}|{issStr}";
            byte[] payloadBytes = Encoding.UTF8.GetBytes(rawPayload);

            byte[] sigBytes;
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(privateKeyXml);
                sigBytes = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }

            return $"{LicensePrefix}.{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(sigBytes)}";
        }

        private static bool VerifyRsaSignature(byte[] payloadBytes, byte[] sigBytes, string publicKeyXml)
        {
            if (payloadBytes == null || sigBytes == null || string.IsNullOrWhiteSpace(publicKeyXml))
                return false;
            try
            {
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(publicKeyXml);
                    return rsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string text)
        {
            string s = text.Replace('-', '+').Replace('_', '/');
            int mod = s.Length % 4;
            if (mod == 2) s += "==";
            else if (mod == 3) s += "=";
            else if (mod != 0) throw new FormatException("Invalid Base64Url length.");
            return Convert.FromBase64String(s);
        }
    }
}
