internal sealed record TemperatureSample(
    string SensorId,
    DateTime RecordedAtUtc,
    string TimeZoneId,
    double TemperatureC);

internal sealed record HourlyTemperatureAverageRecord(
    string SensorId,
    DateTime HourStartUtc,
    string TimeZoneId,
    DateOnly LocalDate,
    int LocalHour,
    double AverageTemperatureC,
    int SampleCount,
    DateTime FirstSampleUtc,
    DateTime LastSampleUtc);

internal sealed record DailyTemperatureSummaryRecord(
    string SensorId,
    DateOnly LocalDate,
    string TimeZoneId,
    double MinTemperatureC,
    double MaxTemperatureC,
    double AverageTemperatureC,
    int SampleCount,
    DateTime FirstSampleUtc,
    DateTime LastSampleUtc);
