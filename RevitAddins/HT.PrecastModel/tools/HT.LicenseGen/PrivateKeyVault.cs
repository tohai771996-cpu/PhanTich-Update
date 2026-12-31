using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HT.LicenseGen
{
    /// <summary>
    /// Encrypts/decrypts the RSA-2048 Private Key XML for safe Git transport using
    /// PBKDF2-HMAC-SHA256 (310,000 iterations) + AES-256-CBC + Encrypt-then-MAC (HMAC-SHA256).
    /// Format: HTENC1.&lt;Base64(Salt[16] | IV[16] | Hmac[32] | Ciphertext)&gt;
    /// </summary>
    public static class PrivateKeyVault
    {
        private const string Header = "HTENC1.";
        private const int SaltLen = 16;
        private const int IvLen = 16;
        private const int HmacLen = 32;
        private const int Iterations = 310000;

        public static string Encrypt(string privateKeyXml, string password)
        {
            if (string.IsNullOrWhiteSpace(privateKeyXml))
                throw new ArgumentException("Private Key XML rỗng.");
            if (string.IsNullOrEmpty(password) || password.Length < 6)
                throw new ArgumentException("Mật khẩu phải có ít nhất 6 ký tự.");

            byte[] salt = RandomNumberGenerator.GetBytes(SaltLen);
            byte[] iv = RandomNumberGenerator.GetBytes(IvLen);
            byte[] keyMat = DeriveKeyMaterial(password, salt);
            byte[] encKey = new byte[32];
            byte[] macKey = new byte[32];
            Buffer.BlockCopy(keyMat, 0, encKey, 0, 32);
            Buffer.BlockCopy(keyMat, 32, macKey, 0, 32);

            byte[] plainBytes = Encoding.UTF8.GetBytes(privateKeyXml);
            byte[] cipherBytes;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;
                using (var ms = new MemoryStream())
                using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(plainBytes, 0, plainBytes.Length);
                    cs.FlushFinalBlock();
                    cipherBytes = ms.ToArray();
                }
            }

            byte[] macInput = Combine(salt, iv, cipherBytes);
            byte[] tag;
            using (var hmac = new HMACSHA256(macKey))
                tag = hmac.ComputeHash(macInput);

            byte[] blob = new byte[SaltLen + IvLen + HmacLen + cipherBytes.Length];
            Buffer.BlockCopy(salt, 0, blob, 0, SaltLen);
            Buffer.BlockCopy(iv, 0, blob, SaltLen, IvLen);
            Buffer.BlockCopy(tag, 0, blob, SaltLen + IvLen, HmacLen);
            Buffer.BlockCopy(cipherBytes, 0, blob, SaltLen + IvLen + HmacLen, cipherBytes.Length);

            return Header + Convert.ToBase64String(blob);
        }

        public static string Decrypt(string encryptedText, string password)
        {
            if (string.IsNullOrWhiteSpace(encryptedText))
                throw new ArgumentException("File .enc rỗng.");
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Vui lòng nhập mật khẩu giải mã.");

            string clean = encryptedText.Trim();
            if (!clean.StartsWith(Header, StringComparison.Ordinal))
                throw new FormatException("Định dạng file .enc không hợp lệ.");

            byte[] blob = Convert.FromBase64String(clean.Substring(Header.Length));
            if (blob.Length <= SaltLen + IvLen + HmacLen)
                throw new FormatException("Dữ liệu .enc bị thiếu hoặc hỏng.");

            byte[] salt = new byte[SaltLen];
            byte[] iv = new byte[IvLen];
            byte[] expectedTag = new byte[HmacLen];
            int cipherLen = blob.Length - (SaltLen + IvLen + HmacLen);
            byte[] cipherBytes = new byte[cipherLen];

            Buffer.BlockCopy(blob, 0, salt, 0, SaltLen);
            Buffer.BlockCopy(blob, SaltLen, iv, 0, IvLen);
            Buffer.BlockCopy(blob, SaltLen + IvLen, expectedTag, 0, HmacLen);
            Buffer.BlockCopy(blob, SaltLen + IvLen + HmacLen, cipherBytes, 0, cipherLen);

            byte[] keyMat = DeriveKeyMaterial(password, salt);
            byte[] encKey = new byte[32];
            byte[] macKey = new byte[32];
            Buffer.BlockCopy(keyMat, 0, encKey, 0, 32);
            Buffer.BlockCopy(keyMat, 32, macKey, 0, 32);

            byte[] actualTag;
            using (var hmac = new HMACSHA256(macKey))
                actualTag = hmac.ComputeHash(Combine(salt, iv, cipherBytes));

            if (!CryptographicOperations.FixedTimeEquals(expectedTag, actualTag))
                throw new CryptographicException("Sai mật khẩu hoặc file .enc đã bị chỉnh sửa.");

            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;
                using (var ms = new MemoryStream())
                using (var cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(cipherBytes, 0, cipherBytes.Length);
                    cs.FlushFinalBlock();
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        private static byte[] DeriveKeyMaterial(string password, byte[] salt)
        {
            using (var pbkdf2 = new Rfc2898DeriveBytes(password, salt, Iterations, HashAlgorithmName.SHA256))
                return pbkdf2.GetBytes(64); // 32B AES-256 key + 32B HMAC-SHA256 key
        }

        private static byte[] Combine(byte[] a, byte[] b, byte[] c)
        {
            byte[] res = new byte[a.Length + b.Length + c.Length];
            Buffer.BlockCopy(a, 0, res, 0, a.Length);
            Buffer.BlockCopy(b, 0, res, a.Length, b.Length);
            Buffer.BlockCopy(c, 0, res, a.Length + b.Length, c.Length);
            return res;
        }
    }
}
