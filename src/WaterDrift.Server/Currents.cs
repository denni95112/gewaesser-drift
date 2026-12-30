using System.Globalization;
using System.Net;
using ICSharpCode.SharpZipLib.BZip2;
using WaterDrift.Core;

namespace WaterDrift.Server;

public interface ICurrentSource
{
    /// <summary>Names of the newest files.</summary>
    Task<IReadOnlyList<string>> List(CancellationToken stop);
    Task<byte[]> Load(string name, CancellationToken stop);
}

/// <summary>Current forecast of the BSH for the East Frisian islands, twice a day for three days, CC BY 4.0. There is only FTP for it.</summary>
public sealed class BshCurrents(IConfiguration configuration) : ICurrentSource
{
    private readonly string address = configuration["BshCurrents"] ?? "ftp://ftp.bsh.de/Stroemungsvorhersagen/grib1/Nordsee";

    public async Task<IReadOnlyList<string>> List(CancellationToken stop) =>
        [.. System.Text.Encoding.ASCII.GetString(await Ask("", WebRequestMethods.Ftp.ListDirectory, stop)).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(name => name.Split('/')[^1]).Where(name => name.StartsWith("Current_ofi_", StringComparison.Ordinal) && name.EndsWith(".grb.bz2", StringComparison.Ordinal))];

    public Task<byte[]> Load(string name, CancellationToken stop) => Ask("/" + name, WebRequestMethods.Ftp.DownloadFile, stop);

    private async Task<byte[]> Ask(string path, string method, CancellationToken stop)
    {
#pragma warning disable SYSLIB0014 // HttpClient does not know FTP, and the BSH offers these files in no other way
        var request = (FtpWebRequest)WebRequest.Create(address + path);
#pragma warning restore SYSLIB0014
        request.Method = method;
        request.KeepAlive = false;
        // It knows no time limit of its own for asynchronous requests
        await using var end = stop.Register(request.Abort);
        try
        {
            return await Read(request).WaitAsync(TimeSpan.FromSeconds(120), stop);
        }
        catch (Exception error) when (error is WebException or IOException or TimeoutException && !stop.IsCancellationRequested)
        {
            request.Abort();
            throw new ServiceException("Die Strömungsvorhersage des BSH ist nicht erreichbar");
        }
    }

    private static async Task<byte[]> Read(WebRequest request)
    {
        using var response = await request.GetResponseAsync();
        using var data = new MemoryStream();
        await response.GetResponseStream().CopyToAsync(data);
        return data.ToArray();
    }
}

/// <summary>
/// Keeps the two newest runs of the forecast in memory and as files, for a time without a connection. The one before knows the
/// hours before the new one begins, and fills what is missing if a download breaks off.
/// </summary>
public sealed class CurrentService(ICurrentSource source, DataFolder data, ILogger<CurrentService> log) : BackgroundService
{
    private const double Every = 3600;
    private const double Retry = 300;
    /// <summary>The BSH calculates twice a day. After this time at least one run is missing, seconds.</summary>
    public const double Old = 26 * 3600;

    private readonly string folder = data.File("stroemung");
    private volatile IReadOnlyList<CurrentField> fields = [];

    /// <summary>The oldest time first, empty without any forecast.</summary>
    public IReadOnlyList<CurrentField> Fields => fields;
    /// <summary>Counts what was loaded.</summary>
    public int Version { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Yield();
            Use(Directory.GetFiles(folder, "*.bz2"));
            while (!stop.IsCancellationRequested)
            {
                var wait = Retry;
                try
                {
                    await Update(stop);
                    wait = Every;
                }
                catch (ServiceException error)
                {
                    log.LogWarning("Strömung: {Message}", error.Message);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    log.LogError(error, "Strömung");
                }
                await Task.Delay(TimeSpan.FromSeconds(wait), stop);
            }
        }
        catch (OperationCanceledException)
        {
            // The program ends
        }
    }

    private async Task Update(CancellationToken stop)
    {
        var names = await source.List(stop);
        if (names.Count == 0) return;
        // Only the newest run
        var run = names.Max(Run)!;
        var wanted = names.Where(name => Run(name) == run).Order().ToList();
        if (wanted.All(name => File.Exists(Path.Combine(folder, name)))) return;
        foreach (var name in wanted.Where(name => !File.Exists(Path.Combine(folder, name))))
        {
            var file = Path.Combine(folder, name);
            await File.WriteAllBytesAsync(file + ".part", await source.Load(name, stop), stop);
            File.Move(file + ".part", file, true);
        }
        // Files before that go only when the new ones could be read
        if (!Use(Directory.GetFiles(folder, "*.bz2"))) return;
        var kept = Directory.GetFiles(folder, "*.bz2").Select(Run).Distinct().OrderDescending().Take(2).ToHashSet();
        foreach (var old in Directory.GetFiles(folder).Where(file => !kept.Contains(Run(file)) || !file.EndsWith(".bz2", StringComparison.Ordinal))) File.Delete(old);
    }

    /// <summary>"Current_ofi_2026122500_01.grb.bz2": 2026122500, the time of the calculation.</summary>
    private static string Run(string name) => Path.GetFileName(name).Split('_') is { Length: > 2 } parts ? parts[2] : "";

    /// <returns>False: something could not be read. What is left counts all the same, the gaps are known.</returns>
    private bool Use(IReadOnlyCollection<string> files)
    {
        var isComplete = true;
        var all = new SortedDictionary<double, CurrentField>(); // the names are in the order of the runs, so the newer one counts
        foreach (var file in files.Order())
        {
            try
            {
                using var unpacked = new MemoryStream();
                using (var packed = File.OpenRead(file)) BZip2.Decompress(packed, unpacked, false);
                // The files only name the hour for which a field holds, the time of the calculation stands in their name
                var run = DateTimeOffset.ParseExact(Run(file), "yyyyMMddHH", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeSeconds();
                foreach (var field in Grib1.Read(unpacked.GetBuffer().AsSpan(0, (int)unpacked.Length)))
                    all[field.Time] = field.Crop(new(OpenWater.South - 0.02, OpenWater.FarWest - 0.05), new(OpenWater.FarNorth + 0.05, OpenWater.FarEast + 0.05)) with { Run = run };
            }
            catch (Exception error) when (error is not OutOfMemoryException) // a damaged file breaks the unpacking in many ways
            {
                log.LogWarning("Strömung: {File} ist nicht lesbar ({Message})", Path.GetFileName(file), error.Message);
                File.Delete(file);
                isComplete = false;
            }
        }
        if (all.Count == 0) return false;
        fields = [.. all.Values];
        Version++;
        return isComplete;
    }
}
