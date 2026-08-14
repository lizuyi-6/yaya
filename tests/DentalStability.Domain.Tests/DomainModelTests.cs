using DentalStability.Domain;
using Xunit;

namespace DentalStability.Domain.Tests;

public class DomainModelTests
{
    private static Patient MakePatient() => new() { PatientNo = "P-001", Name = "测试患者" };

    private static ImplantSite MakeSite(long patientId) => new() { PatientId = patientId, FdiTooth = "36" };

    private static MeasurementSession MakeSession(long siteId) =>
        new() { SiteId = siteId, SessionToken = "aabbccdd" };

    private static MeasurementReading MakeReading(bool deviceTimeValid = true) => new()
    {
        DeviceUid = "0102030405060708090a0b0c0d0e0f10",
        RecordSeq = 1,
        FrequencyHz = 7830,
        StabilityIndex = 72,
        FirmwareVersion = "0.1.0",
        AlgorithmVersion = "A-1",
        CalibrationVersion = "C-1",
        MeasuredAtDevice = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DeviceTimeValid = deviceTimeValid,
        ReceivedAtPc = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public void SessionAndReading_AreSeparateConcepts()
    {
        var session = MakeSession(1);
        Assert.Null(session.FinishedAt);
        Assert.Equal(SessionStatus.Created, session.Status);
        Assert.IsNotType<MeasurementReading>(session);
    }

    [Fact]
    public void OfflineReading_HasNoSession()
    {
        var r = MakeReading();
        Assert.True(r.IsOffline);
        Assert.Null(r.SessionId);
    }

    [Fact]
    public void InvalidDeviceTime_EffectiveTimeFallsBackToPcReceiveTime()
    {
        var r = MakeReading(deviceTimeValid: false);
        Assert.Equal(r.ReceivedAtPc, r.EffectiveTime);
        Assert.False(r.DeviceTimeValid);
    }

    [Fact]
    public void ValidDeviceTime_EffectiveTimeIsDeviceTime()
    {
        var r = MakeReading(deviceTimeValid: true);
        Assert.Equal(r.MeasuredAtDevice, r.EffectiveTime);
    }

    [Fact]
    public void PatientArchive_IsIdempotent()
    {
        var p = MakePatient();
        var at = DateTime.UtcNow;
        p.Archive(at);
        p.Archive(at.AddDays(1));
        Assert.Equal(at, p.ArchivedAt);
        Assert.True(p.IsArchived);
    }

    [Fact]
    public void SessionVoid_IsIdempotent()
    {
        var s = MakeSession(1);
        s.Void(DateTime.UtcNow, "录入错误");
        s.Void(DateTime.UtcNow.AddDays(1), "again");
        Assert.Equal(SessionStatus.Voided, s.Status);
        Assert.Equal("录入错误", s.VoidReason);
    }

    [Fact]
    public void ReadingVoid_IsIdempotent()
    {
        var r = MakeReading();
        r.Void(DateTime.UtcNow, "重复");
        r.Void(DateTime.UtcNow, "重复");
        Assert.True(r.IsVoided);
        Assert.Equal("重复", r.VoidReason);
    }

    [Fact]
    public void VoidedSession_CannotBeArmed()
    {
        var s = MakeSession(1);
        s.Void(DateTime.UtcNow, "x");
        Assert.Throws<InvalidOperationException>(() => s.Arm("token", "device"));
    }

    [Fact]
    public void RecordKey_Equality()
    {
        var a = new RecordKey("uid", 5);
        var b = new RecordKey("uid", 5);
        var c = new RecordKey("uid", 6);
        var d = new RecordKey("other", 5);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(a, d);
    }

    [Fact]
    public void SessionToken_IsOpaque_NoPatientFieldsOnSessionArm()
    {
        // The session knows the site; the device-facing arm message must carry ONLY
        // the token. The domain model itself never couples patient PII to a device.
        var s = MakeSession(1);
        s.Arm("deadbeef", "device-uid");
        Assert.Equal("deadbeef", s.SessionToken);
        Assert.Equal("device-uid", s.DeviceUid);
    }
}
