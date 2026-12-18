// AudioFlow proof-of-concept / hardware diagnostics CLI.
//   afpoc list                         enumerate render endpoints (all states)
//   afpoc props <n>                    dump raw property store of endpoint n
//   afpoc watch [seconds]              print device changes live
//   afpoc tone <n> [hz]                play a short identification tone on endpoint n
//   afpoc selftest                     loopback + keep-alive validation on the default device
//   afpoc route <n> [<n>...] [--gain a,b,..] [--delay a,b,..] [--seconds s] [--source n]
//   afpoc bt-connect <n> | bt-disconnect <n>
//   afpoc report                       full diagnostics text
//   afpoc categories                   device type and battery per endpoint
//   afpoc inventory [--json]           this PC's devices as a protocol v1 inventory message (validated)
using System.Diagnostics;
using AudioFlow.Core.Bluetooth;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Interop;
using AudioFlow.Core.Settings;

Log.EchoToConsole = args.Contains("--verbose");
Log.MinimumLevel = args.Contains("--verbose") ? LogLevel.Debug : LogLevel.Info;
string cmd = args.Length > 0 ? args[0] : "list";

using var com = new ComThread("AudioFlow COM");
using var discovery = new DeviceDiscovery(com);
await discovery.StartAsync();

AudioDeviceInfo Dev(string s)
{
    var list = discovery.Devices;
    if (int.TryParse(s, out int i) && i >= 0 && i < list.Count) return list[i];
    return list.FirstOrDefault(d => d.Id == s || d.DisplayName.Equals(s, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"No device '{s}'. Run 'afpoc list'.");
}

void PrintList()
{
    var list = discovery.Devices;
    Console.WriteLine($"{"#",-3}{"Name",-34}{"Kind",-20}{"Type",-14}{"State",-24}{"Format",-40}");
    for (int i = 0; i < list.Count; i++)
    {
        var d = list[i];
        Console.WriteLine($"{i,-3}{Trunc(d.DisplayName, 33),-34}{d.Kind,-20}{d.TypeLabel,-14}{d.StateLabel + (d.IsDefault ? " *DEFAULT" : ""),-24}{d.MixFormat?.ToString() ?? "-",-40}");
    }
    Console.WriteLine($"{list.Count} render endpoint(s); {list.Count(d => d.IsConnected)} connected. Bluetooth radio(s): {string.Join("; ", CompatibilityReport.BluetoothRadios())}");
}

static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

switch (cmd)
{
    case "list":
        PrintList();
        if (args.Contains("--paths"))
            foreach (var d in discovery.Devices) Console.WriteLine($"  {d.DisplayName}: {d.TopologyPath}  ({d.FriendlyName} | {d.AdapterName} | ff={d.FormFactor})");
        break;

    case "volumes": // read-only: each connected output's Windows volume
        foreach (var d in discovery.Devices.Where(d => d.IsConnected))
        {
            var v = await EndpointVolume.GetAsync(discovery, d.Id);
            Console.WriteLine($"{(d.Id == discovery.DefaultDevice?.Id ? "*" : " ")} {Trunc(d.DisplayName, 40),-40} {(v is { } x ? $"{x.Level * 100,5:0}%{(x.Muted ? " muted" : "")}" : "  n/a")}");
        }
        break;

    case "categories":
        {
            var batt = BatteryReader.ReadAll();
            foreach (var d in discovery.Devices)
            {
                string b = d.ContainerId is Guid g && batt.TryGetValue(g, out int lv) ? $"{lv}%" : "-";
                Console.WriteLine($"{Trunc(d.DisplayName, 30),-31}{d.Kind,-12}{d.FormFactor,-12}{DeviceCategoryInference.Label(d.Category),-22}{d.StateLabel,-24}battery {b}");
            }
            Console.WriteLine($"{batt.Count} device node(s) report a battery level.");
            break;
        }

    case "inventory":
        {
            // Real-device check for the shared protocol: build, validate and print this PC's inventory message.
            var saved = SettingsStore.Load();
            string owner = AudioFlow.Protocol.ProtocolCodec.IsValidId(saved.NodeId) ? saved.NodeId : "pc-unsaved";
            var batt = BatteryReader.ReadAll();
            var now = DateTimeOffset.UtcNow;
            var records = new List<AudioFlow.Protocol.DeviceRecord>();
            foreach (var d in discovery.Devices)
            {
                int? b = d.ContainerId is Guid g && batt.TryGetValue(g, out int lv) ? lv : null;
                var vol = d.IsConnected ? await EndpointVolume.GetAsync(discovery, d.Id) : null;
                DeviceCategory? ov = saved.CategoryOverrides.TryGetValue(d.Id, out var c) ? c : null;
                records.Add(DeviceRecordFactory.Create(d, owner, b, vol, now, ov));
            }
            var msg = new AudioFlow.Protocol.Envelope(1, "m-" + Guid.NewGuid().ToString("N")[..12], now.ToUnixTimeMilliseconds(), owner,
                new AudioFlow.Protocol.Inventory(1, true, records, []));
            string json = AudioFlow.Protocol.ProtocolCodec.Serialize(msg); // throws if any record breaks a rule
            var back = AudioFlow.Protocol.ProtocolCodec.Parse(json);
            foreach (var r in records)
                Console.WriteLine($"{Trunc(r.DisplayName, 30),-31}{AudioFlow.Protocol.Wire.Name(r.Category),-20}{AudioFlow.Protocol.Wire.Name(r.ConnectionType),-11}{AudioFlow.Protocol.Wire.Name(r.ConnectionStatus),-13}" +
                                  $"vol {(r.Volume?.ToString() ?? "-"),-4} batt {(r.BatteryLevel?.ToString() ?? "-"),-4} {string.Join(",", r.Capabilities.Select(AudioFlow.Protocol.Wire.Name))}");
            Console.WriteLine($"{records.Count} device(s); message {json.Length} bytes; re-parse: {(back.Ok ? "ok" : back.Error!.ToString())}; owner {(owner == "pc-unsaved" ? "(no saved node id yet)" : "from settings")}");
            if (args.Contains("--json")) Console.WriteLine(json);
            break;
        }

    case "props":
        {
            var d = Dev(args[1]);
            Console.WriteLine($"{d.DisplayName}  {d.Id}");
            foreach (var (k, v) in await discovery.DumpPropertiesAsync(d.Id)) Console.WriteLine($"  {k,-48} {v}");
            break;
        }

    case "watch":
        {
            int secs = args.Length > 1 && int.TryParse(args[1], out var s) ? s : 60;
            Log.EchoToConsole = true;
            Console.WriteLine($"Watching device changes for {secs} s (connect/disconnect a device now)...");
            discovery.DevicesChanged += _ => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] devices changed: {discovery.Devices.Count(d => d.IsConnected)} connected");
            await Task.Delay(TimeSpan.FromSeconds(secs));
            break;
        }

    case "tone":
        {
            var d = Dev(args[1]);
            double hz = args.Length > 2 && double.TryParse(args[2], out var h) ? h : 660;
            Console.WriteLine($"Playing {hz} Hz on {d.DisplayName}...");
            await TestTone.PlayAsync(discovery, d.Id, hz, 0.08f, TimeSpan.FromSeconds(1));
            Console.WriteLine("Done.");
            break;
        }

    case "selftest":
        await SelfTest();
        break;

    case "route":
        await Route();
        break;

    case "bt-connect":
    case "bt-disconnect":
        {
            var d = Dev(args[1]);
            var bt = new BluetoothConnectionManager(discovery);
            Console.WriteLine($"{(cmd == "bt-connect" ? "Connecting" : "Disconnecting")} {d.DisplayName} (currently {d.StateLabel})...");
            var sw = Stopwatch.StartNew();
            var r = cmd == "bt-connect" ? await bt.ConnectAsync(d.Id) : await bt.DisconnectAsync(d.Id);
            Console.WriteLine($"Result: {r} after {sw.ElapsedMilliseconds} ms; Windows now reports: {discovery.Find(d.Id)?.StateLabel}");
            break;
        }

    case "mutetest":
        {
            // Does muting the source endpoint (Windows mute) also silence WASAPI loopback?
            var def = discovery.DefaultDevice ?? throw new InvalidOperationException("No default device");
            var before = await EndpointVolume.GetAsync(discovery, def.Id);
            Console.WriteLine($"{def.DisplayName}: Windows volume {before?.Level:P0}, muted {before?.Muted}. Muting temporarily...");
            try
            {
                await EndpointVolume.SetAsync(discovery, def.Id, null, true);
                var r = await LoopbackProbe.RunAsync(discovery, def.Id, async () =>
                {
                    await Task.Delay(200);
                    await TestTone.PlayAsync(discovery, def.Id, 997, 0.05f, TimeSpan.FromSeconds(1.5));
                });
                Console.WriteLine("While muted: " + r);
                Console.WriteLine(r.RmsDbfs > -60
                    ? "RESULT: loopback still captures while the endpoint is muted (mute is applied after the loopback tap)."
                    : "RESULT: muting the endpoint also silences loopback.");
            }
            finally
            {
                await EndpointVolume.SetAsync(discovery, def.Id, null, before?.Muted ?? false);
                var after = await EndpointVolume.GetAsync(discovery, def.Id);
                Console.WriteLine($"Restored: muted {after?.Muted}");
            }
            break;
        }

    case "report":
        {
            using var engine = new RoutingEngine(discovery);
            Console.WriteLine(CompatibilityReport.BuildText(discovery.Devices, engine.GetSnapshot(), Array.Empty<string>(), "poc"));
            break;
        }

    default:
        Console.WriteLine("Unknown command. See the header of Program.cs for usage.");
        break;
}

async Task SelfTest()
{
    var def = discovery.DefaultDevice ?? throw new InvalidOperationException("No default output device");
    Console.WriteLine($"Self-test on default device: {def.DisplayName} ({def.MixFormat})");
    Console.WriteLine("NOTE: a quiet 997 Hz tone (-26 dBFS) plays for ~1.5 s on this device.\n");

    // 1) Silence: keep-alive must keep loopback packets flowing although nothing plays.
    var silent = await LoopbackProbe.RunAsync(discovery, def.Id, () => Task.Delay(2000));
    Console.WriteLine("[1] Silence/keep-alive : " + silent);
    bool pass1 = silent.CaptureRateRatio is > 0.95 and < 1.05;
    Console.WriteLine($"    → {(pass1 ? "PASS" : "FAIL")}: capture timeline continuous during silence (expected rate ratio ≈ 1.0)");

    // 2) Known tone rendered into the source endpoint must appear in loopback at the right frequency.
    var tone = await LoopbackProbe.RunAsync(discovery, def.Id, async () =>
    {
        await Task.Delay(200);
        await TestTone.PlayAsync(discovery, def.Id, 997, 0.05f, TimeSpan.FromSeconds(1.5));
    }, analyseSeconds: 0.5);
    Console.WriteLine("[2] 997 Hz tone       : " + tone);
    bool pass2 = Math.Abs(tone.DominantFrequencyHz - 997) < 5 && tone.RmsDbfs > -40;
    Console.WriteLine($"    → {(pass2 ? "PASS" : "FAIL")}: loopback delivers rendered audio (expected ≈997 Hz, RMS ≈ -29 dBFS)");

    // 3) Engine smoke: start the full engine with the default device as source and no outputs.
    using var engine = new RoutingEngine(discovery);
    await engine.StartAsync();
    await Task.Delay(1500);
    var snap = engine.GetSnapshot();
    Console.WriteLine($"[3] Engine             : {snap.State} — {snap.Message}; source frames {snap.Source?.FramesCaptured}");
    bool pass3 = snap.State == EngineState.Running && snap.Source?.FramesCaptured > 0;
    Console.WriteLine($"    → {(pass3 ? "PASS" : "FAIL")}: engine runs from loopback source");

    // 4) Feedback guard: adding the source device as an output must be excluded, never opened.
    engine.AddOutput(def.Id, def.DisplayName, 1f);
    await Task.Delay(1200);
    var o = engine.GetSnapshot().Outputs.Single();
    Console.WriteLine($"[4] Feedback guard     : {o.Name} → {o.Status} ({o.Message})");
    bool pass4 = o.Status == OutputStatus.Excluded;
    Console.WriteLine($"    → {(pass4 ? "PASS" : "FAIL")}: source endpoint is not opened as an output");
    await engine.StopAsync();

    Console.WriteLine($"\nSelf-test: {(pass1 && pass2 && pass3 && pass4 ? "ALL PASS" : "FAILURES")} (verification level L4: data delivered; audibility needs a listener)");
}

async Task Route()
{
    var outs = new List<AudioDeviceInfo>();
    float[] gains = Array.Empty<float>(); int[] delays = Array.Empty<int>();
    int seconds = 20; string? sourceArg = null;
    for (int i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--gain": gains = args[++i].Split(',').Select(float.Parse).ToArray(); break;
            case "--delay": delays = args[++i].Split(',').Select(int.Parse).ToArray(); break;
            case "--seconds": seconds = int.Parse(args[++i]); break;
            case "--source": sourceArg = args[++i]; break;
            case "--verbose": break;
            default: outs.Add(Dev(args[i])); break;
        }
    }
    using var engine = new RoutingEngine(discovery);
    if (sourceArg != null) await engine.SetSourceAsync(SourceMode.SpecificDevice, Dev(sourceArg).Id);
    for (int i = 0; i < outs.Count; i++)
        engine.AddOutput(outs[i].Id, outs[i].DisplayName, i < gains.Length ? gains[i] : 0.8f, delayMs: i < delays.Length ? delays[i] : 0);
    await engine.StartAsync();
    Console.WriteLine($"Routing for {seconds} s. Play something on the source device. Ctrl+C to stop.");
    var proc = Process.GetCurrentProcess();
    var cpu0 = proc.TotalProcessorTime; var t0 = Stopwatch.StartNew();
    for (int s = 0; s < seconds; s++)
    {
        await Task.Delay(1000);
        var snap = engine.GetSnapshot();
        proc.Refresh();
        double cpu = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / t0.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
        Console.WriteLine($"[{s + 1,4}s] {snap.State} src={snap.Source?.Name} pk={snap.Source?.Peak:0.000} | cpu {cpu:0.00}% mem {proc.PrivateMemorySize64 / 1048576.0:0.0} MB");
        foreach (var o in snap.Outputs)
            Console.WriteLine($"        {Trunc(o.Name, 28),-28} {o.Status,-16} q={o.QueueMs,6:0.0}ms lat={o.LatencyMs,6:0.0}ms drift={o.DriftPpm,7:0.0}ppm ur={o.Underruns} rs={o.Resyncs} pk={o.Peak:0.000} {o.Message}");
    }
    await engine.StopAsync();
}
