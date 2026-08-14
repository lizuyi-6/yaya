namespace DentalStability.Domain;

/// <summary>Key/value system configuration (data path, BLE UUID placeholders, ...).</summary>
public sealed class SystemConfig
{
    public required string Key { get; set; }
    public string? Value { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }

    public const string KeyDataPath = "data.path";
    public const string KeyBleServiceUuid = "ble.service_uuid";
    public const string KeyBleRxUuid = "ble.rx_uuid";
    public const string KeyBleTxUuid = "ble.tx_uuid";
    public const string KeyBleMtu = "ble.mtu";
    public const string KeyHospitalName = "hospital.name";
}
