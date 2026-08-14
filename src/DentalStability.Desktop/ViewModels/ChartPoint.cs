using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>Point for the hand-drawn trend chart.</summary>
public sealed record ChartPoint(DateTime Time, double Value, MeasurementOrientation Orientation, string Label);
