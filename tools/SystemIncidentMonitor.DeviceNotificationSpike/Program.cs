using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

namespace SystemIncidentMonitor.DeviceNotificationSpike;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            Converters =
            {
                new JsonStringEnumConverter(
                    JsonNamingPolicy.KebabCaseLower),
            },
        };

    public static async Task<int> Main(string[] args)
    {
        SpikeOptions options;

        try
        {
            options = SpikeOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine();
            WriteHelp();
            return 2;
        }

        if (options.ShowHelp)
        {
            WriteHelp();
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        WriteJson(
            new
            {
                recordType = "environment",
                timestampUtc = DateTimeOffset.UtcNow,
                os = RuntimeInformation.OSDescription,
                architecture =
                    RuntimeInformation.OSArchitecture.ToString(),
                processArchitecture =
                    RuntimeInformation.ProcessArchitecture.ToString(),
                isElevated = IsElevated(),
                approach = options.Approach,
                classes = options.InterfaceClasses
                    .Select(item => item.Id)
                    .ToArray(),
                note =
                    "Disposable Step 6 research only; no event is sent to the application database.",
            });

        try
        {
            for (int cycle = 1;
                 cycle <= options.Cycles &&
                 !cancellation.IsCancellationRequested;
                 cycle++)
            {
                await RunCycleAsync(
                        options,
                        cycle,
                        cancellation.Token)
                    .ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException)
            when (cancellation.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Spike failed: {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    private static async Task RunCycleAsync(
        SpikeOptions options,
        int cycle,
        CancellationToken cancellationToken)
    {
        INativeDeviceNotificationPrototype[] prototypes =
            CreatePrototypes(options.Approach);
        var resolver =
            new WindowsDeviceInterfaceMetadataResolver();
        await using var session =
            new DeviceNotificationSpikeSession(
                prototypes,
                resolver,
                options.InterfaceClasses);
        var counts =
            new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
        object countLock = new();

        await session.StartAsync(
                observation =>
                {
                    string key =
                        $"{observation.Approach}|{observation.InterfaceClassId}|{observation.Change}";

                    lock (countLock)
                    {
                        counts.TryGetValue(
                            key,
                            out int count);
                        counts[key] = checked(count + 1);
                    }

                    if (!options.SummaryOnly)
                    {
                        WriteJson(
                            new
                            {
                                recordType = "observation",
                                cycle,
                                observation.TimestampUtc,
                                observation.Approach,
                                observation.Change,
                                observation.InterfaceClassId,
                                observation.InterfaceClassGuid,
                                observation.InterfacePath,
                                observation.MetadataFromCache,
                                observation.Metadata,
                                observation.MetadataErrorCode,
                            });
                    }

                    return ValueTask.CompletedTask;
                },
                cancellationToken)
            .ConfigureAwait(false);

        WriteJson(
            new
            {
                recordType = "cycle-started",
                cycle,
                activeRegistrations = prototypes.Sum(
                    item => item.ActiveRegistrationCount),
                cachedInterfaces = session.CachedInterfaceCount,
                durationSeconds =
                    options.Duration.TotalSeconds,
            });

        try
        {
            await Task.Delay(
                    options.Duration,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            using var stopTimeout =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(10));
            await session.StopAsync(stopTimeout.Token)
                .ConfigureAwait(false);
        }

        KeyValuePair<string, int>[] countSnapshot;

        lock (countLock)
        {
            countSnapshot = counts
                .OrderBy(item => item.Key)
                .ToArray();
        }

        WriteJson(
            new
            {
                recordType = "cycle-stopped",
                cycle,
                observations = countSnapshot.ToDictionary(),
                rejectedRawEvents =
                    session.RejectedRawEventCount,
                rejectedNativeCallbacks = prototypes.Sum(
                    item => item.RejectedCallbackCount),
                activeRegistrations = prototypes.Sum(
                    item => item.ActiveRegistrationCount),
                cachedInterfaces =
                    session.CachedInterfaceCount,
            });
    }

    private static INativeDeviceNotificationPrototype[]
        CreatePrototypes(string approach) =>
        approach switch
        {
            "cm" =>
            [
                new ConfigurationManagerNotificationPrototype(),
            ],
            "window" =>
            [
                new WindowMessageDeviceNotificationPrototype(),
            ],
            "both" =>
            [
                new ConfigurationManagerNotificationPrototype(),
                new WindowMessageDeviceNotificationPrototype(),
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(approach)),
        };

    private static bool IsElevated()
    {
        using WindowsIdentity identity =
            WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(
            WindowsBuiltInRole.Administrator);
    }

    private static void WriteJson<T>(T value) =>
        Console.WriteLine(
            JsonSerializer.Serialize(value, JsonOptions));

    private static void WriteHelp()
    {
        Console.WriteLine(
            """
            System Incident Monitor - Step 6 device notification spike

            Usage:
              dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- [options]

            Options:
              --approach <both|cm|window>  Notification API to exercise. Default: both
              --duration <seconds>         Observation time per cycle, 1-3600. Default: 60
              --cycles <count>             Repeated start/stop cycles, 1-100. Default: 1
              --classes <ids>              Comma-separated interface class IDs. Default: all
              --summary-only               Suppress device paths and metadata; print counts only
              --help                       Show this text

            Class IDs:
              usb, hid, keyboard, mouse, audio-render, audio-capture, bluetooth-radio

            This is a disposable research tool. It does not write to the application database,
            does not use Event Viewer, does not request elevation, and sends no network traffic.
            Press Ctrl+C to stop early.
            """);
    }

    private sealed record SpikeOptions(
        string Approach,
        TimeSpan Duration,
        int Cycles,
        IReadOnlyList<DeviceInterfaceClassDefinition>
            InterfaceClasses,
        bool SummaryOnly,
        bool ShowHelp)
    {
        public static SpikeOptions Parse(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            string approach = "both";
            int durationSeconds = 60;
            int cycles = 1;
            bool summaryOnly = false;
            bool showHelp = false;
            IReadOnlyList<DeviceInterfaceClassDefinition>
                interfaceClasses =
                KnownDeviceInterfaceClasses.All;

            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];

                switch (argument)
                {
                    case "--approach":
                        approach = ReadValue(
                            args,
                            ref index,
                            argument).ToLowerInvariant();

                        if (approach is not (
                            "both" or "cm" or "window"))
                        {
                            throw new ArgumentException(
                                "Approach must be both, cm, or window.");
                        }

                        break;
                    case "--duration":
                        durationSeconds = ParseBoundedInteger(
                            ReadValue(
                                args,
                                ref index,
                                argument),
                            argument,
                            minimum: 1,
                            maximum: 3600);
                        break;
                    case "--cycles":
                        cycles = ParseBoundedInteger(
                            ReadValue(
                                args,
                                ref index,
                                argument),
                            argument,
                            minimum: 1,
                            maximum: 100);
                        break;
                    case "--classes":
                        interfaceClasses = ParseClasses(
                            ReadValue(
                                args,
                                ref index,
                                argument));
                        break;
                    case "--summary-only":
                        summaryOnly = true;
                        break;
                    case "--help":
                    case "-h":
                    case "/?":
                        showHelp = true;
                        break;
                    default:
                        throw new ArgumentException(
                            $"Unknown option: {argument}");
                }
            }

            return new SpikeOptions(
                approach,
                TimeSpan.FromSeconds(durationSeconds),
                cycles,
                interfaceClasses,
                summaryOnly,
                showHelp);
        }

        private static string ReadValue(
            string[] args,
            ref int index,
            string argument)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException(
                    $"{argument} requires a value.");
            }

            index++;
            return args[index];
        }

        private static int ParseBoundedInteger(
            string value,
            string argument,
            int minimum,
            int maximum)
        {
            if (!int.TryParse(
                    value,
                    System.Globalization
                        .CultureInfo.InvariantCulture,
                    out int result) ||
                result < minimum ||
                result > maximum)
            {
                throw new ArgumentException(
                    $"{argument} must be between {minimum} and {maximum}.");
            }

            return result;
        }

        private static List<DeviceInterfaceClassDefinition>
            ParseClasses(
            string value)
        {
            string[] identifiers = value.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries);

            if (identifiers.Length == 0)
            {
                throw new ArgumentException(
                    "--classes requires at least one class ID.");
            }

            var results =
                new List<DeviceInterfaceClassDefinition>(
                    identifiers.Length);

            foreach (string identifier in identifiers)
            {
                DeviceInterfaceClassDefinition? definition =
                    KnownDeviceInterfaceClasses.Find(identifier);

                if (definition is null)
                {
                    throw new ArgumentException(
                        $"Unknown interface class ID: {identifier}");
                }

                if (!results.Contains(definition))
                {
                    results.Add(definition);
                }
            }

            return results;
        }
    }
}
