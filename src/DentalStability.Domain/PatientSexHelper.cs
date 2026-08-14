namespace DentalStability.Domain;

public sealed record PatientSexOption(PatientSex Value, string Label);

/// <summary>Display options for the sex selector.</summary>
public static class PatientSexHelper
{
    public static IReadOnlyList<PatientSexOption> All { get; } = new[]
    {
        new PatientSexOption(PatientSex.Unknown, "未知"),
        new PatientSexOption(PatientSex.Male, "男"),
        new PatientSexOption(PatientSex.Female, "女"),
    };
}
