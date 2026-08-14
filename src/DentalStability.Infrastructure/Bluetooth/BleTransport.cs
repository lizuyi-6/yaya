using DentalStability.Device;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace DentalStability.Infrastructure.Bluetooth;

/// <summary>Target of a BLE connection (V0.2 integration point).</summary>
public sealed record BleTransportConfig(ulong Address, Guid ServiceUuid, Guid RxCharacteristicUuid, Guid TxCharacteristicUuid);

/// <summary>Result of a BLE scan (V0.2).</summary>
public sealed record BleDeviceDescriptor(ulong Address, string Name, short RssiDb);

/// <summary>
/// BLE transport over Windows.Devices.Bluetooth (SC-08: the ONLY place BLE APIs may
/// appear — application code depends solely on <see cref="IDeviceTransport"/>).
///
/// V0.1 STATUS: compiles and is wired for configuration, but the E104-BT5005A
/// service/RX/TX UUIDs and MTU rules are NOT yet frozen by hardware (PRD Q9). Until
/// then every connection attempt with unconfigured UUIDs fails fast with a clear
/// message. See docs/HARDWARE-INTEGRATION-CHECKLIST.md.
/// </summary>
public sealed class BleTransport : IDeviceTransport
{
    private readonly BleTransportConfig _config;
    private readonly object _gate = new();
    private BluetoothLEDevice? _device;
    private GattCharacteristic? _rx; // PC writes to RX of the device
    private GattCharacteristic? _tx; // PC reads notifications from TX of the device
    private bool _disposed;

    public BleTransport(BleTransportConfig config)
    {
        _config = config;
        if (_config.ServiceUuid == Guid.Empty || _config.RxCharacteristicUuid == Guid.Empty || _config.TxCharacteristicUuid == Guid.Empty)
            throw new InvalidOperationException(
                "BLE UUID 未配置：E104-BT5005A 的 Service/RX/TX UUID 尚未由硬件冻结，" +
                "请在 设置→设备通信 中配置后重试（见 docs/HARDWARE-INTEGRATION-CHECKLIST.md）。");
    }

    public string TransportName => "BLE";

    public bool IsConnected
    {
        get { lock (_gate) return _device?.ConnectionStatus == BluetoothConnectionStatus.Connected; }
    }

    public event EventHandler<TransportDataEventArgs>? DataReceived;
    public event EventHandler? ConnectionLost;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            _device = await BluetoothLEDevice.FromBluetoothAddressAsync(_config.Address);
            if (_device is null)
                throw new InvalidOperationException("BLE device not found (address may have changed).");

            _device.ConnectionStatusChanged += OnConnectionStatusChanged;

            var services = await _device.GetGattServicesAsync();
            if (services.Status != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"GATT service discovery failed: {services.Status}");

            GattDeviceService? service = services.Services.FirstOrDefault(s => s.Uuid == _config.ServiceUuid);
            if (service is null)
                throw new InvalidOperationException($"Service {_config.ServiceUuid} not found on device.");

            var chars = await service.GetCharacteristicsAsync();
            if (chars.Status != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"Characteristic discovery failed: {chars.Status}");

            _rx = chars.Characteristics.FirstOrDefault(c => c.Uuid == _config.RxCharacteristicUuid);
            _tx = chars.Characteristics.FirstOrDefault(c => c.Uuid == _config.TxCharacteristicUuid);
            if (_rx is null || _tx is null)
                throw new InvalidOperationException("RX/TX characteristics not found (UUID mismatch with hardware).");

            var cccd = await _tx.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
            if (cccd != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"Failed to enable notifications: {cccd}");

            _tx.ValueChanged += OnValueChanged;
        }
        catch
        {
            TryCloseAsync();
            throw;
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        GattCharacteristic? rx;
        lock (_gate)
        {
            if (!IsConnected) throw new TransportDisconnectedException("BLE link is not connected.");
            rx = _rx;
        }
        if (rx is null) throw new TransportDisconnectedException("BLE write characteristic not resolved.");

        using var writer = new DataWriter();
        writer.WriteBytes(data.ToArray());
        var status = await rx.WriteValueAsync(writer.DetachBuffer(), GattWriteOption.WriteWithoutResponse);
        if (status != GattCommunicationStatus.Success)
            throw new TransportDisconnectedException($"BLE write failed: {status}");
    }

    public Task DisconnectAsync()
    {
        TryCloseAsync();
        return Task.CompletedTask;
    }

    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        byte[] data;
        try
        {
            using var reader = DataReader.FromBuffer(args.CharacteristicValue);
            data = new byte[reader.UnconsumedBufferLength];
            reader.ReadBytes(data);
        }
        catch
        {
            return;
        }
        DataReceived?.Invoke(this, new TransportDataEventArgs(data));
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
            ConnectionLost?.Invoke(this, EventArgs.Empty);
    }

    private void TryCloseAsync()
    {
        if (_tx is not null) _tx.ValueChanged -= OnValueChanged;
        if (_device is not null) _device.ConnectionStatusChanged -= OnConnectionStatusChanged;
        _rx = null;
        _tx = null;
        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        TryCloseAsync();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(BleTransport));
    }
}

/// <summary>
/// BLE advertisement scanner (V0.2). Scans for devices advertising the configured
/// service UUID and returns address / name / RSSI for the device picker.
/// </summary>
public static class BleScanner
{
    public static async Task<List<BleDeviceDescriptor>> ScanAsync(TimeSpan timeout, Guid? serviceUuid = null, CancellationToken ct = default)
    {
        var found = new Dictionary<ulong, BleDeviceDescriptor>();
        var watcher = new Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher
        {
            ScanningMode = Windows.Devices.Bluetooth.Advertisement.BluetoothLEScanningMode.Active,
        };
        if (serviceUuid is { } uuid)
            watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(uuid);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Windows.Foundation.TypedEventHandler<
            Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher,
            Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementReceivedEventArgs> handler = (w, args) =>
        {
            var name = args.Advertisement.LocalName;
            var rssi = args.RawSignalStrengthInDBm;
            found[args.BluetoothAddress] = new BleDeviceDescriptor(args.BluetoothAddress, name, rssi);
        };
        watcher.Received += handler;
        watcher.Stopped += (w, e) => tcs.TrySetResult();

        watcher.Start();
        try
        {
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout, ct));
            await done;
        }
        finally
        {
            watcher.Stop();
        }
        return found.Values.ToList();
    }
}
