using DS9490R;

internal static class Program
{
    private static readonly Guid GuidDevinterfaceUsbDevice = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    private const string Match = "vid_04fa&pid_2490";
    private static readonly string TimeZoneId = TimeZoneInfo.Local.Id;

    public static async Task Main()
    {
        string? devicePath = UsbPathFinder.FindFirstMatchingUsbDevicePath(GuidDevinterfaceUsbDevice, Match);
        if (devicePath is null)
        {
            Console.WriteLine("Ingen DS9490R/DS2490 hittades.");
            return;
        }

        Console.WriteLine($"Path: {devicePath}");

        using var transport = new WinUsbDs2490Transport(devicePath);
        transport.Open();

        var bus = new Ds2490OneWireMaster(transport);

        Console.WriteLine();
        Console.WriteLine("Söker temperaturgivare...");
        IReadOnlyList<byte[]> roms;

        try
        {
            roms = bus.SearchRom(maxDevicesToReturn: 16);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ROM-sökning misslyckades: {ex.Message}");
            return;
        }

        if (roms.Count == 0)
        {
            Console.WriteLine("Inga enheter hittades.");
            return;
        }

        for (int i = 0; i < roms.Count; i++)
            Console.WriteLine($"[{i}] {Hex(roms[i])}");

        using var cancellationTokenSource = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationTokenSource.Cancel();
        };

        Console.WriteLine();
        Console.WriteLine("Startar temperaturövervakning. Tryck Ctrl+C för att avsluta.");

        var worker = new TemperatureMonitoringWorker(bus, roms, TimeZoneId, TimeSpan.FromMinutes(1));

        try
        {
            await worker.RunAsync(cancellationTokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            var completedHours = worker.CompleteCurrentHour();
            foreach (var completedHour in completedHours)
            {
                Console.WriteLine(
                    $"Final hour avg stored for {completedHour.SensorId} at {completedHour.LocalHour:00}:00 = {completedHour.AverageTemperatureC:F2} °C");
            }

            Console.WriteLine("Temperaturövervakning avslutad.");
        }
    }

    private static string Hex(byte[] bytes) =>
        BitConverter.ToString(bytes).Replace("-", "");

}
