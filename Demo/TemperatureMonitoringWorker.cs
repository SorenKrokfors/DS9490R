using DS9490R;

internal sealed class TemperatureMonitoringWorker
{
    private readonly Ds2490OneWireMaster _bus;
    private readonly IReadOnlyList<SensorRegistration> _sensors;
    private readonly string _timeZoneId;
    private readonly TimeSpan _pollInterval;
    private readonly Dictionary<string, HourlyTemperatureAccumulator> _hourlyAccumulators;
    private readonly Dictionary<string, List<HourlyTemperatureAverageRecord>> _hourlyHistory;
    private readonly Dictionary<string, List<TemperatureSample>> _dailySampleHistory;

    public TemperatureMonitoringWorker(
        Ds2490OneWireMaster bus,
        IReadOnlyList<byte[]> roms,
        string timeZoneId,
        TimeSpan? pollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(roms);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);

        _bus = bus;
        _timeZoneId = timeZoneId;
        _pollInterval = pollInterval ?? TimeSpan.FromMinutes(1);
        _sensors = roms
            .Select(rom => new SensorRegistration(rom, Convert.ToHexString(rom)))
            .ToArray();
        _hourlyAccumulators = _sensors.ToDictionary(
            sensor => sensor.SensorId,
            sensor => new HourlyTemperatureAccumulator(sensor.SensorId, _timeZoneId));
        _hourlyHistory = _sensors.ToDictionary(
            sensor => sensor.SensorId,
            _ => new List<HourlyTemperatureAverageRecord>());
        _dailySampleHistory = _sensors.ToDictionary(
            sensor => sensor.SensorId,
            _ => new List<TemperatureSample>());
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_pollInterval);

        await PollOnceAsync(cancellationToken);

        while (await timer.WaitForNextTickAsync(cancellationToken))
            await PollOnceAsync(cancellationToken);
    }

    public async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var sensor in _sensors)
        {
            var device = new Ds18x20Device(_bus, sensor.RomId);
            var temperatureC = device.ReadTemperatureC();
            var sample = new TemperatureSample(
                SensorId: sensor.SensorId,
                RecordedAtUtc: DateTime.UtcNow,
                TimeZoneId: _timeZoneId,
                TemperatureC: temperatureC);

            var dailySamples = _dailySampleHistory[sensor.SensorId];
            dailySamples.Add(sample);
            TrimSamplesOutsideCurrentLocalDay(dailySamples, sample.TimeZoneId, sample.RecordedAtUtc);

            var completedHour = _hourlyAccumulators[sensor.SensorId].AddSample(sample);
            if (completedHour is not null)
            {
                _hourlyHistory[sensor.SensorId].Add(completedHour);
                var dailySummary = TemperatureHistoryAggregator.BuildDailySummaryFromSamples(sensor.SensorId, _timeZoneId, dailySamples);
                Console.WriteLine($"Hourly avg stored for {sensor.SensorId} at {completedHour.LocalHour:00}:00 = {completedHour.AverageTemperatureC:F2} °C");
                Console.WriteLine($"Daily min/max/avg for {dailySummary.LocalDate}: {dailySummary.MinTemperatureC:F2} / {dailySummary.MaxTemperatureC:F2} / {dailySummary.AverageTemperatureC:F2} °C");
            }

            Console.WriteLine($"{DateTime.UtcNow:O} {sensor.SensorId} Temperature: {temperatureC:F2} °C");
        }

        await Task.CompletedTask;
    }

    public IReadOnlyList<HourlyTemperatureAverageRecord> CompleteCurrentHour()
    {
        var completedHours = new List<HourlyTemperatureAverageRecord>();

        foreach (var sensor in _sensors)
        {
            var completedHour = _hourlyAccumulators[sensor.SensorId].CompleteCurrentHour();
            if (completedHour is null)
                continue;

            _hourlyHistory[sensor.SensorId].Add(completedHour);
            completedHours.Add(completedHour);
        }

        return completedHours;
    }

    private static void TrimSamplesOutsideCurrentLocalDay(List<TemperatureSample> dailySamples, string timeZoneId, DateTime recordedAtUtc)
    {
        var currentBucket = TemperatureHistoryAggregator.GetLocalHourBucket(recordedAtUtc, timeZoneId);
        dailySamples.RemoveAll(sample => TemperatureHistoryAggregator.GetLocalHourBucket(sample.RecordedAtUtc, sample.TimeZoneId).LocalDate != currentBucket.LocalDate);
    }

    private sealed record SensorRegistration(byte[] RomId, string SensorId);
}
