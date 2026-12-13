using GhostPad;
using GhostPad.Provider;
using System.Runtime.InteropServices;
using System.Diagnostics;

if (args.Contains("--inventory"))
{
    for (uint i = 0; i < 4; i++)
        Console.WriteLine($"XInput slot {i}: {(Native.XInputGetState(i, out var state) == 0 ? state.ToString() : "disconnected")}");
    return;
}
if (args.Contains("--provider"))
{
    using var provider = new HidMaestroProvider();
    Console.WriteLine($"Provider installed: {provider.IsInstalled}");
    if (args.Contains("--install")) provider.Install();
    using var controller = provider.Connect(Guid.NewGuid());
    controller.Submit(new(Buttons.South, DPad.UpRight, -1, 1, 1, -1, 1, .5f));
    try
    {
        await Task.Delay(100);
        uint? slot = null;
        for (uint i = 0; i < 4; i++)
            if (Native.XInputGetState(i, out var state) == 0 && state.Buttons == 0x1009 &&
                state.LX == short.MinValue && state.LY == short.MaxValue &&
                state.RX == short.MaxValue && state.RY == short.MinValue &&
                state.LT == 255 && state.RT is >= 127 and <= 128) slot = i;
        if (slot == null) throw new InvalidOperationException("Independent XInput probe did not observe the expected full state.");
        Console.WriteLine($"PASS: XInput slot {slot} observed buttons, D-pad, sticks and independent triggers.");
        controller.Submit(default);
        await Task.Delay(100);
        if (Native.XInputGetState(slot.Value, out var neutral) != 0 || neutral.Buttons != 0 || neutral.LT != 0 ||
            neutral.RT != 0 || Math.Abs((int)neutral.LX) > 1 || Math.Abs((int)neutral.LY) > 1 ||
            Math.Abs((int)neutral.RX) > 1 || Math.Abs((int)neutral.RY) > 1)
            throw new InvalidOperationException("Neutral state was not observed.");
        Console.WriteLine("PASS: neutral state observed.");
        if (Native.XInputSetState(slot.Value, new() { Left = 4000, Right = 2000 }) != 0)
            throw new InvalidOperationException("XInput rumble submission failed.");
        await Task.Delay(100);
        if (!controller.DrainOutput().Any(p => p.Source == 2 && p.Data.Length != 0))
            throw new InvalidOperationException("Provider did not deliver an XInput output report.");
        Console.WriteLine("PASS: XInput rumble output captured.");
        Native.XInputSetState(slot.Value, default);
        List<double> latency = [];
        for (int sample = 0; sample < 100; sample++)
        {
            var button = sample % 2 == 0 ? Buttons.South : Buttons.East;
            ushort expected = sample % 2 == 0 ? (ushort)0x1000 : (ushort)0x2000;
            long start = Stopwatch.GetTimestamp();
            controller.Submit(new(Buttons: button));
            while (Native.XInputGetState(slot.Value, out var observed) != 0 || observed.Buttons != expected)
            {
                if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(1))
                    throw new TimeoutException("XInput observation exceeded one second.");
                Thread.Yield();
            }
            latency.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        latency.Sort();
        Console.WriteLine($"Same-process native XInput observation, 100 samples: p50={latency[49]:F3} ms, p95={latency[94]:F3} ms, p99={latency[98]:F3} ms, max={latency[^1]:F3} ms. Not a cross-process/game latency certification.");
    }
    finally { controller.Submit(default); }
    return;
}
if (args.Contains("--multi"))
{
    using var provider = new HidMaestroProvider();
    var devices = new List<GhostPad.Core.IControllerDevice>();
    try
    {
        for (int index = 0; index < 4; index++)
        {
            var device = provider.Connect(Guid.NewGuid());
            devices.Add(device);
            device.Submit(new(Buttons: (Buttons)(1u << index)));
        }
        await Task.Delay(100);
        var observed = new HashSet<ushort>();
        for (uint index = 0; index < 4; index++)
            if (Native.XInputGetState(index, out var state) == 0) observed.Add(state.Buttons);
        if (!observed.SetEquals(new ushort[] { 0x1000, 0x2000, 0x4000, 0x8000 }))
            throw new InvalidOperationException("Four distinct XInput controllers were not observed.");
        Console.WriteLine("PASS: four independent controllers occupy all four XInput slots.");
    }
    finally
    {
        foreach (var device in devices) { device.Submit(default); device.Dispose(); }
    }
    return;
}
await using var client = new GhostPadClient();
await client.ConnectAsync();
if (args.Contains("--pulse-x-rt"))
{
    var index = Array.IndexOf(args, "--pulse-x-rt");
    if (index + 2 >= args.Length || !int.TryParse(args[index + 1], out var intervalMs) ||
        !int.TryParse(args[index + 2], out var seconds) || intervalMs is < 100 or > 5000 || seconds is < 1 or > 60)
        throw new ArgumentException("--pulse-x-rt requires interval milliseconds (100-5000) and duration seconds (1-60).");
    var connected = (await client.ListAsync()).Where(c => c.Connected).ToArray();
    if (connected.Length != 1)
        throw new InvalidOperationException("Connect exactly one controller before running --pulse-x-rt.");
    await using var writer = await client.AcquireAsync(connected[0].Id);
    var duration = TimeSpan.FromSeconds(seconds);
    var start = Stopwatch.GetTimestamp();
    var count = 0;
    try
    {
        await writer.SubmitAsync(new(RightTrigger: 1));
        Console.WriteLine($"Holding full right trigger on {connected[0].Name}; tapping X every {intervalMs} ms for {seconds} seconds.");
        for (var scheduled = TimeSpan.Zero; scheduled < duration; scheduled += TimeSpan.FromMilliseconds(intervalMs))
        {
            var wait = scheduled - Stopwatch.GetElapsedTime(start);
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            if (Stopwatch.GetElapsedTime(start) >= duration) break;
            await writer.SubmitAsync(new(Buttons: Buttons.West, RightTrigger: 1));
            var remainingHold = duration - Stopwatch.GetElapsedTime(start);
            if (remainingHold > TimeSpan.Zero)
                await Task.Delay(remainingHold < TimeSpan.FromMilliseconds(50) ? remainingHold : TimeSpan.FromMilliseconds(50));
            await writer.SubmitAsync(new(RightTrigger: 1));
            count++;
        }
        var remaining = duration - Stopwatch.GetElapsedTime(start);
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining);
    }
    finally { await writer.ResetAsync(); }
    Console.WriteLine($"Completed {count} X taps. X and right trigger released; releasing writer.");
    return;
}
if (args.Contains("--hold-x-rt"))
{
    var index = Array.IndexOf(args, "--hold-x-rt");
    if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var seconds) || seconds is < 1 or > 60)
        throw new ArgumentException("--hold-x-rt requires a duration in whole seconds from 1 to 60.");
    var connected = (await client.ListAsync()).Where(c => c.Connected).ToArray();
    if (connected.Length != 1)
        throw new InvalidOperationException("Connect exactly one controller before running --hold-x-rt.");
    await using var writer = await client.AcquireAsync(connected[0].Id);
    try
    {
        await writer.SubmitAsync(new(Buttons: Buttons.West, RightTrigger: 1));
        Console.WriteLine($"Holding Xbox X and full right trigger on {connected[0].Name} for {seconds} seconds.");
        await Task.Delay(TimeSpan.FromSeconds(seconds));
    }
    finally { await writer.ResetAsync(); }
    Console.WriteLine("Hold complete. X and right trigger released; releasing writer.");
    return;
}
if (args.Contains("--repeat-a"))
{
    var controllers = await client.ListAsync();
    var connected = controllers.Where(c => c.Connected).ToArray();
    if (connected.Length != 1)
        throw new InvalidOperationException("Connect exactly one controller before running --repeat-a.");
    await using var writer = await client.AcquireAsync(connected[0].Id);
    Console.WriteLine($"Using {connected[0].Name}. Starting five A presses in 5 seconds; no focus changes.");
    await Task.Delay(5000);
    var start = Stopwatch.GetTimestamp();
    for (int index = 0; index < 5; index++)
    {
        var wait = TimeSpan.FromSeconds(index * 3) - Stopwatch.GetElapsedTime(start);
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        await writer.PressAsync(Buttons.South, TimeSpan.FromMilliseconds(100));
        Console.WriteLine($"A press {index + 1}/5 completed at {Stopwatch.GetElapsedTime(start).TotalSeconds:F2}s.");
    }
    var remaining = TimeSpan.FromSeconds(15) - Stopwatch.GetElapsedTime(start);
    if (remaining > TimeSpan.Zero) await Task.Delay(remaining);
    await writer.ResetAsync();
    Console.WriteLine("15-second test complete. Controls neutral; releasing writer.");
    return;
}
var configured = await client.CreateAsync("Probe");
try
{
    await client.ConnectControllerAsync(configured.Id);
    await using (var writer = await client.AcquireAsync(configured.Id))
    {
        await writer.SubmitAsync(new(Buttons: Buttons.South, LeftTrigger: 1));
        await Task.Delay(100);
        uint? slot = null;
        for (uint i = 0; i < 4; i++)
            if (Native.XInputGetState(i, out var state) == 0 && state.Buttons == 0x1000 && state.LT == 255)
                slot = i;
        if (slot == null) throw new InvalidOperationException("Broker/.NET state was not observed through XInput.");
        await writer.ResetAsync();
        await Task.Delay(100);
        if (Native.XInputGetState(slot.Value, out var neutral) != 0 || neutral.Buttons != 0 || neutral.LT != 0)
            throw new InvalidOperationException("Broker/.NET reset was not observed through XInput.");
        Console.WriteLine("PASS: broker/.NET SDK state and reset independently observed through XInput.");
    }
    await client.DisconnectControllerAsync(configured.Id);
}
finally
{
    await client.DisconnectControllerAsync(configured.Id);
    await client.DeleteAsync(configured.Id);
}

internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Vibration { public ushort Left, Right; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;
        public override readonly string ToString() => $"buttons={Buttons:X4} sticks={LX},{LY},{RX},{RY} triggers={LT},{RT}";
    }
    [LibraryImport("xinput1_4.dll")]
    internal static partial uint XInputGetState(uint index, out State state);
    [LibraryImport("xinput1_4.dll")]
    internal static partial uint XInputSetState(uint index, in Vibration vibration);
}
