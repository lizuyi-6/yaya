namespace DentalStability.Device.Mock;

/// <summary>
/// Named fault-injection scenario presets (PRD §20.1). Each preset is a base config
/// mutation — selectable from the desktop Devices page and the console MockDevice.
/// </summary>
public static class MockScenarios
{
    public static IReadOnlyList<string> All { get; } = new[]
    {
        "Normal", "MeasurementFailure", "LowQualitySignal", "DuplicateRecord",
        "CrcError", "FragmentedFrames", "StickyFrames", "RandomDisconnect",
        "AckLoss", "History1000", "DeviceTimeInvalid", "OfflineNoToken",
        "UnknownMessageType", "FutureFields", "WaveformAbort", "StorageNearFull",
    };

    public static MockDeviceConfig Apply(MockDeviceConfig cfg, string scenario)
    {
        var c = cfg;
        switch (scenario)
        {
            case "Normal":
                break;

            case "MeasurementFailure":
                c.MeasurementFailureProbability = 1.0;
                break;

            case "LowQualitySignal":
                c.LowQualityProbability = 1.0;
                break;

            case "DuplicateRecord":
                c.DuplicateSendProbability = 1.0;
                break;

            case "CrcError":
                c.CorruptCrcProbability = 0.5;
                break;

            case "FragmentedFrames":
                c.Delivery = MockFrameDelivery.Fragmented;
                c.FragmentSize = 3;
                break;

            case "StickyFrames":
                c.Delivery = MockFrameDelivery.StickyWindow;
                break;

            case "RandomDisconnect":
                c.RandomDisconnectProbability = 0.15;
                break;

            case "AckLoss":
                c.DropAckProbability = 0.8;
                break;

            case "History1000":
                c.InitialUnsyncedHistory = 1000;
                break;

            case "DeviceTimeInvalid":
                c.DeviceTimeValid = false;
                break;

            case "OfflineNoToken":
                // Measurements are produced without a session token (offline-style records).
                c.InitialUnsyncedHistory = 3;
                break;

            case "UnknownMessageType":
                c.SendUnknownMessageTypeOnce = true;
                break;

            case "FutureFields":
                c.AppendFutureFields = true;
                break;

            case "WaveformAbort":
                c.WaveformTransferAbort = true;
                break;

            case "StorageNearFull":
                c.ReportStorageNearFull = true;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown mock scenario.");
        }
        return c;
    }
}
