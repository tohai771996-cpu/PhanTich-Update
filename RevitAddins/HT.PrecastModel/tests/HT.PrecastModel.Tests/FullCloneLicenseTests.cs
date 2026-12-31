using System;
using System.Security.Cryptography;
using HT.PrecastModel.Core.Licensing;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class FullCloneLicenseTests
    {
        private static (string privXml, string pubXml) CreateEphemeralKeypair()
        {
            using (var rsa = new RSACryptoServiceProvider(2048))
            {
                rsa.PersistKeyInCsp = false;
                return (rsa.ToXmlString(true), rsa.ToXmlString(false));
            }
        }

        [Fact]
        public void MachineFingerprint_FormatsAsStandardHTCode()
        {
            string mid = MachineFingerprint.FormatHashAsMachineId("TEST_SEED_123");
            Assert.StartsWith("HT-", mid);
            Assert.Equal(22, mid.Length); // HT-XXXX-XXXX-XXXX-XXXX
            Assert.Equal(mid, MachineFingerprint.FormatHashAsMachineId("TEST_SEED_123"));
        }

        [Fact]
        public void ValidSignedKey_PassesValidationForMatchingMachineAndDate()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            var payload = new LicensePayload
            {
                MachineId = "HT-1122-3344-5566-7788",
                UserName = "Hai To",
                IssuedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = new DateTime(2027, 12, 31, 0, 0, 0, DateTimeKind.Utc)
            };

            string key = FullCloneLicenseService.SignLicense(payload, priv);
            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                key, "HT-1122-3344-5566-7788", new DateTime(2027, 6, 1), pub);

            Assert.True(res.IsValid);
            Assert.Equal(LicenseValidationStatus.Valid, res.Status);
            Assert.Equal("Hai To", res.Payload.UserName);
            Assert.Equal("31/12/2027", res.Payload.ExpiryDisplay);
        }

        [Fact]
        public void TamperedPayload_FailsSignatureVerification()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            var payload = new LicensePayload
            {
                MachineId = "HT-1122-3344-5566-7788",
                UserName = "Hai To",
                IssuedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = new DateTime(2027, 1, 31, 0, 0, 0, DateTimeKind.Utc)
            };

            string key = FullCloneLicenseService.SignLicense(payload, priv);
            string[] parts = key.Split('.');
            // Flip one character in payload segment
            char flipped = parts[1][4] == 'A' ? 'B' : 'A';
            string tampered = $"{parts[0]}.{parts[1].Substring(0, 4)}{flipped}{parts[1].Substring(5)}.{parts[2]}";

            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                tampered, "HT-1122-3344-5566-7788", new DateTime(2027, 1, 10), pub);

            Assert.False(res.IsValid);
            Assert.Equal(LicenseValidationStatus.InvalidSignature, res.Status);
        }

        [Fact]
        public void WrongMachineId_ReturnsMachineMismatch()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            string key = FullCloneLicenseService.SignLicense(new LicensePayload
            {
                MachineId = "HT-AAAA-BBBB-CCCC-DDDD",
                UserName = "Engineer A",
                IssuedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = null
            }, priv);

            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                key, "HT-9999-8888-7777-6666", new DateTime(2027, 2, 1), pub);

            Assert.False(res.IsValid);
            Assert.Equal(LicenseValidationStatus.MachineMismatch, res.Status);
        }

        [Fact]
        public void ExpiredLicense_ReturnsExpiredStatus()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            string key = FullCloneLicenseService.SignLicense(new LicensePayload
            {
                MachineId = "HT-1122-3344-5566-7788",
                UserName = "Trial User",
                IssuedUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)
            }, priv);

            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                key, "HT-1122-3344-5566-7788", new DateTime(2027, 1, 1), pub);

            Assert.False(res.IsValid);
            Assert.Equal(LicenseValidationStatus.Expired, res.Status);
        }

        [Fact]
        public void LifetimeLicense_AndWhitespaceTolerantPaste_PassesValidation()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            string key = FullCloneLicenseService.SignLicense(new LicensePayload
            {
                MachineId = "HT-1122-3344-5566-7788",
                UserName = "Owner",
                IssuedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = null
            }, priv);

            // Simulate user pasting with line breaks & spaces from Zalo/Teams
            string wrappedKey = "  " + key.Substring(0, 40) + "\r\n  " + key.Substring(40) + "\n";
            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                wrappedKey, "HT-1122-3344-5566-7788", new DateTime(2035, 1, 1), pub);

            Assert.True(res.IsValid);
            Assert.True(res.Payload.IsLifetime);
            Assert.Equal("Vĩnh viễn", res.Payload.ExpiryDisplay);
        }

        [Fact]
        public void ClockSetBackBeforeIssueDate_ReturnsClockTampered()
        {
            var (priv, pub) = CreateEphemeralKeypair();
            string key = FullCloneLicenseService.SignLicense(new LicensePayload
            {
                MachineId = "HT-1122-3344-5566-7788",
                UserName = "Test",
                IssuedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpiresUtc = new DateTime(2027, 12, 31, 0, 0, 0, DateTimeKind.Utc)
            }, priv);

            LicenseValidationResult res = FullCloneLicenseService.ValidateKey(
                key, "HT-1122-3344-5566-7788", new DateTime(2026, 1, 1), pub);

            Assert.False(res.IsValid);
            Assert.Equal(LicenseValidationStatus.ClockTampered, res.Status);
        }
    }
}
