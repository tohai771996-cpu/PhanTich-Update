using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HT.PrecastModel.Core.Licensing
{
    /// <summary>
    /// Computes a stable, zero-dependency Windows Machine ID in format HT-XXXX-XXXX-XXXX-XXXX.
    /// Uses Windows Cryptography MachineGuid (via advapi32 RegOpenKeyExW so net48, net8.0-windows,
    /// and net8.0 test runner all produce the exact same fingerprint with zero NuGet packages).
    /// </summary>
    public static class MachineFingerprint
    {
        private static readonly UIntPtr HKEY_LOCAL_MACHINE = new UIntPtr(0x80000002u);
        private const int KEY_READ_64 = 0x20019 | 0x0100; // KEY_READ | KEY_WOW64_64KEY
        private static string _cachedMachineId;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegOpenKeyExW(
            UIntPtr hKey,
            string lpSubKey,
            int ulOptions,
            int samDesired,
            out IntPtr phkResult);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegQueryValueExW(
            IntPtr hKey,
            string lpValueName,
            IntPtr lpReserved,
            out int lpType,
            StringBuilder lpData,
            ref int lpcbData);

        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(IntPtr hKey);

        public static string GetCurrentMachineId()
        {
            if (!string.IsNullOrEmpty(_cachedMachineId))
                return _cachedMachineId;

            string guid = ReadWindowsMachineGuid();
            string host = (Environment.MachineName ?? string.Empty).Trim().ToUpperInvariant();
            string raw = $"HT_PRECAST_V1|{guid}|{host}";
            _cachedMachineId = FormatHashAsMachineId(raw);
            return _cachedMachineId;
        }

        public static string FormatHashAsMachineId(string seed)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed ?? string.Empty));
                var sb = new StringBuilder(22);
                sb.Append("HT");
                for (int i = 0; i < 8; i++)
                {
                    if (i % 2 == 0) sb.Append('-');
                    sb.Append(hash[i].ToString("X2"));
                }
                return sb.ToString();
            }
        }

        private static string ReadWindowsMachineGuid()
        {
            try
            {
                IntPtr hKey;
                if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, @"SOFTWARE\Microsoft\Cryptography", 0, KEY_READ_64, out hKey) != 0)
                    return string.Empty;

                try
                {
                    int type;
                    int cbData = 512;
                    var sb = new StringBuilder(256);
                    if (RegQueryValueExW(hKey, "MachineGuid", IntPtr.Zero, out type, sb, ref cbData) == 0)
                        return sb.ToString().Trim().ToUpperInvariant();
                }
                finally
                {
                    RegCloseKey(hKey);
                }
            }
            catch { }
            return string.Empty;
        }
    }
}
