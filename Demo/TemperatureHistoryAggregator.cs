internal static class TemperatureHistoryAggregator
{
    public static (DateOnly LocalDate, int LocalHour) GetLocalHourBucket(DateTime recordedAtUtc, string timeZoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localTimestamp = TimeZoneInfo.ConvertTimeFromUtc(recordedAtUtc, timeZone);
        return (DateOnly.FromDateTime(localTimestamp), localTimestamp.Hour);
    }

    public static HourlyTemperatureAverageRecord BuildHourlyAverage(
        string sensorId,
        string timeZoneId,
        IEnumerable<TemperatureSample> samples)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sensorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        ArgumentNullException.ThrowIfNull(samples);

        var orderedSamples = samples
            .Where(sample => sample.SensorId == sensorId && sample.TimeZoneId == timeZoneId)
            .OrderBy(sample => sample.RecordedAtUtc)
            .ToArray();

        if (orderedSamples.Length == 0)
            throw new InvalidOperationException("Det finns inga temperaturprover att summera för timmen.");

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localTimestamp = TimeZoneInfo.ConvertTimeFromUtc(orderedSamples[0].RecordedAtUtc, timeZone);
        var bucket = GetLocalHourBucket(orderedSamples[0].RecordedAtUtc, timeZoneId);
        var hourStartLocal = new DateTime(localTimestamp.Year, localTimestamp.Month, localTimestamp.Day, localTimestamp.Hour, 0, 0, DateTimeKind.Unspecified);
        var hourStartUtc = TimeZoneInfo.ConvertTimeToUtc(hourStartLocal, timeZone);

        return new HourlyTemperatureAverageRecord(
            SensorId: sensorId,
            HourStartUtc: hourStartUtc,
            TimeZoneId: timeZoneId,
            LocalDate: bucket.LocalDate,
            LocalHour: bucket.LocalHour,
            AverageTemperatureC: orderedSamples.Average(sample => sample.TemperatureC),
            SampleCount: orderedSamples.Length,
            FirstSampleUtc: orderedSamples[0].RecordedAtUtc,
            LastSampleUtc: orderedSamples[^1].RecordedAtUtc);
    }

    public static DailyTemperatureSummaryRecord BuildDailySummary(
        string sensorId,
        string timeZoneId,
        IEnumerable<HourlyTemperatureAverageRecord> hourlyRecords)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sensorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        ArgumentNullException.ThrowIfNull(hourlyRecords);

        var records = hourlyRecords
            .Where(record => record.SensorId == sensorId && record.TimeZoneId == timeZoneId)
            .OrderBy(record => record.HourStartUtc)
            .ToArray();

        if (records.Length == 0)
            throw new InvalidOperationException("Det finns inga timvärden att summera för dagen.");

        var localDate = records[0].LocalDate;

        return new DailyTemperatureSummaryRecord(
            SensorId: sensorId,
            LocalDate: localDate,
            TimeZoneId: timeZoneId,
            MinTemperatureC: records.Min(record => record.AverageTemperatureC),
            MaxTemperatureC: records.Max(record => record.AverageTemperatureC),
            AverageTemperatureC: records.Average(record => record.AverageTemperatureC),
            SampleCount: records.Sum(record => record.SampleCount),
            FirstSampleUtc: records.Min(record => record.FirstSampleUtc),
            LastSampleUtc: records.Max(record => record.LastSampleUtc));
    }

    public static DailyTemperatureSummaryRecord BuildDailySummaryFromSamples(
        string sensorId,
        string timeZoneId,
        IEnumerable<TemperatureSample> samples)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sensorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        ArgumentNullException.ThrowIfNull(samples);

        var orderedSamples = samples
            .Where(sample => sample.SensorId == sensorId && sample.TimeZoneId == timeZoneId)
            .OrderBy(sample => sample.RecordedAtUtc)
            .ToArray();

        if (orderedSamples.Length == 0)
            throw new InvalidOperationException("Det finns inga minutvärden att summera för dagen.");

        var firstBucket = GetLocalHourBucket(orderedSamples[0].RecordedAtUtc, timeZoneId);

        return new DailyTemperatureSummaryRecord(
            SensorId: sensorId,
            LocalDate: firstBucket.LocalDate,
            TimeZoneId: timeZoneId,
            MinTemperatureC: orderedSamples.Min(sample => sample.TemperatureC),
            MaxTemperatureC: orderedSamples.Max(sample => sample.TemperatureC),
            AverageTemperatureC: orderedSamples.Average(sample => sample.TemperatureC),
            SampleCount: orderedSamples.Length,
            FirstSampleUtc: orderedSamples[0].RecordedAtUtc,
            LastSampleUtc: orderedSamples[^1].RecordedAtUtc);
    }

    public static IEnumerable<IGrouping<(string SensorId, string TimeZoneId, DateOnly LocalDate, int LocalHour), TemperatureSample>> GroupSamplesByLocalHour(
        IEnumerable<TemperatureSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        return samples.GroupBy(sample =>
        {
            var bucket = GetLocalHourBucket(sample.RecordedAtUtc, sample.TimeZoneId);
            return (
                sample.SensorId,
                sample.TimeZoneId,
                bucket.LocalDate,
                bucket.LocalHour);
        });
    }
}
