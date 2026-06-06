internal sealed class HourlyTemperatureAccumulator
{
    private readonly string _sensorId;
    private readonly string _timeZoneId;
    private readonly List<TemperatureSample> _samples = [];
    private DateOnly? _currentLocalDate;
    private int? _currentLocalHour;

    public HourlyTemperatureAccumulator(string sensorId, string timeZoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sensorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);

        _sensorId = sensorId;
        _timeZoneId = timeZoneId;
    }

    public HourlyTemperatureAverageRecord? AddSample(TemperatureSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        if (!string.Equals(sample.SensorId, _sensorId, StringComparison.Ordinal))
            throw new InvalidOperationException("Temperaturprovet tillhör fel sensor.");

        if (!string.Equals(sample.TimeZoneId, _timeZoneId, StringComparison.Ordinal))
            throw new InvalidOperationException("Temperaturprovet tillhör fel tidszon.");

        var sampleBucket = TemperatureHistoryAggregator.GetLocalHourBucket(sample.RecordedAtUtc, sample.TimeZoneId);

        if (_currentLocalDate is null || _currentLocalHour is null)
        {
            _currentLocalDate = sampleBucket.LocalDate;
            _currentLocalHour = sampleBucket.LocalHour;
            _samples.Add(sample);
            return null;
        }

        if (_currentLocalDate == sampleBucket.LocalDate && _currentLocalHour == sampleBucket.LocalHour)
        {
            _samples.Add(sample);
            return null;
        }

        var completedHour = TemperatureHistoryAggregator.BuildHourlyAverage(_sensorId, _timeZoneId, _samples);
        _samples.Clear();
        _samples.Add(sample);
        _currentLocalDate = sampleBucket.LocalDate;
        _currentLocalHour = sampleBucket.LocalHour;
        return completedHour;
    }

    public HourlyTemperatureAverageRecord? CompleteCurrentHour()
    {
        if (_samples.Count == 0)
            return null;

        var completedHour = TemperatureHistoryAggregator.BuildHourlyAverage(_sensorId, _timeZoneId, _samples);
        _samples.Clear();
        _currentLocalDate = null;
        _currentLocalHour = null;
        return completedHour;
    }
}
