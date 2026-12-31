using System;

namespace HT.PrecastModel.Core.Licensing
{
    public enum LicenseValidationStatus
    {
        Valid = 0,
        Missing = 1,
        InvalidFormat = 2,
        InvalidSignature = 3,
        InvalidFeature = 4,
        MachineMismatch = 5,
        Expired = 6,
        ClockTampered = 7
    }

    public sealed class LicensePayload
    {
        public string Version { get; set; } = "V1";
        public string MachineId { get; set; } = string.Empty;
        public string Feature { get; set; } = "FULLCLONE";
        public string UserName { get; set; } = string.Empty;
        public DateTime? ExpiresUtc { get; set; } // null => NEVER (lifetime)
        public DateTime IssuedUtc { get; set; }

        public bool IsLifetime => !ExpiresUtc.HasValue;

        public string ExpiryDisplay => IsLifetime
            ? "Vĩnh viễn"
            : ExpiresUtc.Value.ToString("dd/MM/yyyy");
    }

    public sealed class LicenseValidationResult
    {
        public LicenseValidationStatus Status { get; set; }
        public bool IsValid => Status == LicenseValidationStatus.Valid;
        public LicensePayload Payload { get; set; }
        public string Message { get; set; } = string.Empty;

        public string ShortSummary
        {
            get
            {
                if (!IsValid || Payload == null) return Message;
                return $"{Payload.UserName}  •  Hạn: {Payload.ExpiryDisplay}";
            }
        }
    }
}
