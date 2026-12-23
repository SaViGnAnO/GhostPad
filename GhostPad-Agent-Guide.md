# GhostPad controller broker: coding-agent integration guide

Use this guide when implementing controller automation in another application. It describes the **current GhostPad API**, not proposed future features.

**Integration goal:** send complete Xbox-style controller states to an already installed local GhostPad broker. Do not modify the driver or broker to add ordinary automation.

## 1. Rules for the integrating agent

1. Prefer the official .NET SDK or native C ABI SDK. Do not invent an HTTP endpoint, JSON command API, NuGet package, or keyboard-emulation replacement.
2. Discover controllers and select the user's intended **stable controller ID**. Do not assume the first controller, a particular name, or XInput player index 0.
3. Obtain exclusive writer ownership before sending input. If another writer owns the controller, report the conflict; do not disconnect it to steal ownership.
4. Every submission replaces the **entire state**. Include all controls that must remain held.
5. Reset input and release ownership on completion, cancellation, application shutdown, and recoverable errors. Surface cleanup failures.
6. Keep the lease alive. The .NET writer handles heartbeats automatically; native clients must explicitly pump them while idle.
7. Only send the input sequence the user authorized. Tests can affect any application reading the virtual controller.
8. Do not change application focus, install drivers, restart services, change trust stores, alter saved configuration, or delete controllers without permission.
9. Do not promise application-specific delivery, background-input support, anti-cheat approval, or guaranteed in-game observation.
10. Leave a reused controller's connection/configuration intact after a normal automation sequence unless the user requested otherwise.

## 2. What GhostPad provides

- Windows 11 x64 broker service named `GhostPad`.
- Local bidirectional named pipe: `\\.\pipe\GhostPad.v1`.
- Xbox 360-compatible / XInput profile only in this build.
- Up to four GhostPad controller configurations.
- Buttons, two sticks, independent analog triggers, and an eight-direction D-pad.
- Optional per-controller companion HID keyboard, configured while disconnected. It is a separate system-wide keyboard, not an XInput chat pad or input routed to that controller's game.
- Persistent configuration separate from a controller's connected state.
- One exclusive input writer per controller.
- Captured controller output reports, including XInput rumble.
- Standard-user automation access when the client's Windows SID is authorized by the installed broker.

The driver is owned by the broker, not by your application. SDK clients do **not** need to reference or install HIDMaestro.

The settings window is optional during automation. Closing it does not stop the broker.

### Windows and application limitations

- Virtual input is **system-visible**, not routed to a selected process.
- The application decides whether it accepts a controller while unfocused.
- Four XInput slots are shared with physical controllers. GhostPad IDs and card order do not identify XInput player indices.
- The standard legacy DirectInput view combines the two triggers. Use XInput to observe them independently.
- State submission success means the broker submitted to its provider. It does not prove the target application consumed the input.
- Provider gamepad delivery is latest-state-wins; very short states can be coalesced or missed between application polls. Use meaningful hold durations.
- Abrupt broker/driver-host crash neutralization is not certified. Healthy-broker writer-loss reset is not a substitute for a driver crash guarantee.

## 3. Integration prerequisites

Before coding, identify:

- Your application's language/runtime and process architecture.
- The location of a matching GhostPad SDK build.
- The controller ID selected by the user.
- Whether the user permits connecting a saved controller or creating a new one.
- The exact input sequence, durations, cancellation behavior, and cleanup expectations.

Check the service read-only if diagnosing connection failures:

```powershell
Get-Service -Name GhostPad
```

A pipe connection failure is an error, not permission to reinstall the driver or change service permissions.

The broker pipe ACL grants access to SYSTEM and the Windows SID selected during installation. An application running under another identity may receive access denied. Do not work around this by automatically running the client as administrator.

## 4. .NET SDK setup

Target:

```xml
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
```

Choose one integration method:

- Within a source checkout, reference `src\GhostPad.Sdk\GhostPad.Sdk.csproj`.
- For a separate application, reference/deploy both `GhostPad.Sdk.dll` and `GhostPad.Contracts.dll` from the same GhostPad build.

Example source reference, replacing the path with your checkout location:

```xml
<ItemGroup>
  <ProjectReference Include="C:\path\to\GhostPad\src\GhostPad.Sdk\GhostPad.Sdk.csproj" />
</ItemGroup>
```

The public namespace is `GhostPad`. There is no published package name specified by this project; do not guess one.

### Discover and select

```csharp
using GhostPad;

await using var client = new GhostPadClient();
await client.ConnectAsync(cancellationToken);
var controllers = await client.ListAsync(cancellationToken);
```

Each `ControllerInfo` contains:

| Field | Meaning |
| --- | --- |
| `Id` | Stable configuration ID. Persist this in your application's settings. |
| `Name` | User-visible label; not a unique identifier. |
| `AutoConnect` | Whether the broker should connect it at startup. |
| `Connected` | Whether a live virtual device exists. |
| `Generation` | Connection-generation token; changes after reconnect. |
| `HasWriter` | Whether an exclusive input lease is currently held. |
| `Error` | Recorded controller error, if any. |

If the saved ID is missing, report it and let the user select/create a controller. If multiple devices exist, ask or offer selection rather than silently selecting one.

### Complete example: one authorized A press

The method below reuses a user-selected controller. It does not create, rename, delete, or disconnect it. Connecting a disconnected controller must be authorized by the caller's UI/workflow.

```csharp
using GhostPad;

static async Task PressAAsync(
    Guid controllerId,
    bool allowConnect,
    CancellationToken cancellationToken)
{
    await using var client = new GhostPadClient();
    await client.ConnectAsync(cancellationToken);

    var controller = (await client.ListAsync(cancellationToken))
        .SingleOrDefault(c => c.Id == controllerId)
        ?? throw new InvalidOperationException("The selected GhostPad controller no longer exists.");

    if (!controller.Connected)
    {
        if (!allowConnect)
            throw new InvalidOperationException("Connect the selected controller before sending input.");
        await client.ConnectControllerAsync(controllerId, cancellationToken);
    }

    await using var writer = await client.AcquireAsync(controllerId, cancellationToken);
    await writer.PressAsync(Buttons.South, TimeSpan.FromMilliseconds(100), cancellationToken);
}
```

`AcquireAsync` verifies ownership at the broker. A previously observed `HasWriter == false` is not a guarantee that acquisition will succeed.

If explicitly authorized, query or configure the companion keyboard using `IsChatPadEnabledAsync` or `ConfigureChatPadAsync` while disconnected. On a connected enabled controller, `writer.SubmitChatPadAsync(new ChatPadState(Key1: 0x04))` holds HID usage A; submit `default(ChatPadState)` to release it. States contain up to six distinct HID Keyboard/Keypad usages (0x04–0xDD) and modifier bits in `ChatPadModifiers`, not Unicode text. Keyboard layout and focus affect the result. Keyboard and gamepad share the exclusive writer lease, but each submission replaces only its own state. `writer.ResetAsync()` resets the gamepad only; writer release or lease loss attempts to reset both. Do not claim physical chat pad identity, player association, or certified crash recovery.

Dispose the writer **before** the client. Writer disposal resets controls and releases its lease when the connection is healthy. `PressAsync` resets after its delay, including cancellation of that delay.

### Hold and combine controls

```csharp
await using var writer = await client.AcquireAsync(controllerId, cancellationToken);
try
{
    await writer.SubmitAsync(
        new GamepadState(Buttons: Buttons.West, RightTrigger: 1),
        cancellationToken);
    await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
}
finally
{
    // Do not pass an already-cancelled token to cleanup.
    await writer.ResetAsync();
}
```

This holds Xbox X and full right trigger simultaneously. The .NET writer maintains ownership during the delay.

### Preserve a held trigger while tapping a button

```csharp
var held = new GamepadState(RightTrigger: 1);
await writer.SubmitAsync(held, cancellationToken);
try
{
    for (int i = 0; i < 100; i++)
    {
        await writer.SubmitAsync(held with { Buttons = Buttons.West }, cancellationToken);
        await Task.Delay(50, cancellationToken);
        await writer.SubmitAsync(held, cancellationToken);
        await Task.Delay(150, cancellationToken);
    }
}
finally
{
    await writer.ResetAsync();
}
```

This targets approximately 200 ms between taps; SDK and scheduling overhead add to that interval. For tighter cadence, schedule against a monotonic clock and measure actual timing.

**Do not use `PressAsync` for this combined-control loop.** It sends a buttons-only full state and then neutral, so it would release the trigger.

### Other SDK operations

| Method | Effect |
| --- | --- |
| `CreateAsync(name, autoConnect)` | Creates a persistent configuration; does not connect it. |
| `ConfigureAsync(id, name, autoConnect)` | Changes persistent configuration. |
| `ConnectControllerAsync(id)` | Connects a saved device; already-connected requests do not recreate it. |
| `DisconnectControllerAsync(id)` | Resets/removes the device and invalidates its active writer. |
| `DeleteAsync(id)` | Deletes configuration; controller must be disconnected. |
| `AcquireAsync(id)` | Returns a `ControllerWriter` with automatic heartbeat. |
| `writer.SubmitAsync(state)` | Publishes a full state with SDK-managed increasing sequence. |
| `writer.ResetAsync()` | Publishes neutral state while retaining ownership. |
| `writer.PressAsync(buttons, duration)` | Buttons-only press followed by neutral state. |
| `client.ResetAsync(id)` | Resets only if there is no active writer; use the writer method when you own it. |
| `ListAsync()` | Retrieves current configuration/connection/ownership snapshots. |

Use one logical state producer per writer. The SDK serializes individual submissions, but multiple producers can still overwrite each other's intended full states. For multiple active controllers, prefer a dedicated client/writer pair per controller so slow operations cannot starve another controller's heartbeat.

## 5. State contract

`GamepadState` is an immutable record struct with these fields:

| Field | Range / semantics |
| --- | --- |
| `Buttons` | Bitwise combination of supported `Buttons` flags. |
| `DPad` | `Neutral`, `Up`, `UpRight`, `Right`, `DownRight`, `Down`, `DownLeft`, `Left`, `UpLeft`. |
| `LeftX`, `LeftY` | Finite `[-1, 1]`; X positive right, Y positive up. |
| `RightX`, `RightY` | Finite `[-1, 1]`; X positive right, Y positive up. |
| `LeftTrigger`, `RightTrigger` | Finite `[0, 1]`; 0 released, 1 fully pressed. |

All defaults are neutral. NaN, infinity, out-of-range values, and unsupported button bits are errors. There is no automatic dead zone or response curve.

| Xbox control | .NET flag | Native flag | Bit value |
| --- | --- | --- | --- |
| A | `Buttons.South` | `GP_SOUTH` | 1 |
| B | `Buttons.East` | `GP_EAST` | 2 |
| X | `Buttons.West` | `GP_WEST` | 4 |
| Y | `Buttons.North` | `GP_NORTH` | 8 |
| LB | `Buttons.LeftShoulder` | `GP_LEFT_SHOULDER` | 16 |
| RB | `Buttons.RightShoulder` | `GP_RIGHT_SHOULDER` | 32 |
| View / Back | `Buttons.View` | `GP_VIEW` | 64 |
| Menu / Start | `Buttons.Menu` | `GP_MENU` | 128 |
| Left stick click | `Buttons.LeftStick` | `GP_LEFT_STICK` | 256 |
| Right stick click | `Buttons.RightStick` | `GP_RIGHT_STICK` | 512 |

Guide, Share, PlayStation-specific controls, and other profiles are not exposed by the current GhostPad contract.

## 6. Native C ABI and non-.NET applications

Use the files from the **same SDK build**:

- `native\ghostpad.h`
- x64: `artifacts\native-x64\Release\GhostPad.Native.lib` and `GhostPad.Native.dll`
- x86: `artifacts\native-Win32\Release\GhostPad.Native.lib` and `GhostPad.Native.dll`

Deploy the DLL next to the client executable or through your application's explicit trusted DLL-loading mechanism. Match the DLL to the **client process architecture**, not just the OS. A 32-bit application uses the x86 DLL while the broker remains x64.

The API is C-compatible and uses the default C calling convention (`cdecl`). Do not override struct packing. Strings are UTF-8. `gp_id.bytes` uses the Windows/.NET GUID byte layout, not network-order UUID bytes; copying IDs returned by `gp_list` avoids conversion mistakes.

Applications using Python, Rust, Java, or another language may bind this C ABI with their usual FFI. Define exact argument/return types and struct layouts from the header. Do not pass runtime objects, guessed pointers, or incorrect alignment. No official Python package is currently supplied.

### Required native sequence

1. `gp_open(&client)`.
2. `gp_list(client, controllers, 4, &count)`.
3. Select the intended returned `gp_id`.
4. `gp_connect(client, id)` only if authorized and needed.
5. `gp_acquire(client, id, &writer)`.
6. `gp_submit(client, &writer, &state)`.
7. While holding controls or waiting between commands, call `gp_heartbeat` approximately every 250 ms.
8. `gp_reset(client, &writer)`, then `gp_release(client, &writer)`.
9. `gp_close(client)`.

Every function returning `int32_t` must be checked against `GP_OK`. Copy/log `gp_last_error()` immediately after a failure; later calls can replace its thread-local text. `gp_close` has no return value.

`gp_state state = {0};` is neutral. To hold Xbox X plus right trigger:

```c
state.buttons = GP_WEST;
state.right_trigger = 1.0f;
```

Keep the returned `gp_writer` intact and pass it by pointer. The native SDK increments its sequence on `gp_submit`; callers must not reset/copy an active writer's sequence or reuse a released writer.

### Heartbeats during waits

A long blocking sleep without heartbeats will lose ownership. Split a hold into waits of approximately 200-250 ms and call:

```c
gp_output reports[64];
uint32_t count = 0;
int32_t result = gp_heartbeat(client, &writer, reports, 64, &count);
```

Check `result` on every iteration. Submit also renews the lease, but only if submissions occur frequently enough. Native clients have no automatic heartbeat thread.

`gp_heartbeat` drains captured output. A buffer capacity of 64 can hold the broker's bounded output batch. With insufficient capacity, reports have already been consumed and `GP_CAPACITY` reports the loss. A provider output-buffer overflow is also an explicit error, not successful feedback delivery.

Do not close a client handle concurrently with outstanding native calls. Calls on a live client handle are serialized. Opening another client does not transfer an existing writer lease to its new session.

## 7. Ownership, timing, errors, and recovery

### Ownership and connection lifetime

- A lease belongs to the controller ID, its current generation, and the acquiring pipe session.
- Acquisition starts from neutral controls.
- A valid submit or heartbeat renews ownership.
- The broker expires ownership after one second without renewal; its sweep runs every 100 ms.
- Closing the writer's client session resets/releases its controllers while the broker/provider remain healthy.
- Writer loss does not normally disconnect a saved controller.
- Disconnect/reconnect changes the generation. Reacquire before submitting again.
- Configuration is persistent. Do not treat an SDK-created configuration as an automatically removed ephemeral device.

### .NET connection and writer failures

- `GhostPadException.Code` distinguishes broker errors.
- Inspect `ControllerWriter.Failure` while an automation task is otherwise idle. The heartbeat can fail independently of your main task.
- A failed heartbeat is surfaced by later submissions and writer disposal.
- Output handlers run from the writer heartbeat flow. Keep them short, non-blocking, and exception-safe. An exception thrown by a handler stops that writer's heartbeat and becomes `Failure`.
- Once `GhostPadClient` faults on I/O, protocol decoding, or an in-flight cancellation, dispose it and open a new client. Do not keep sending on a faulted connection.
- A broker session with no request for about ten seconds is closed. An active .NET writer prevents this through heartbeats; an idle management-only client may need reconnecting before its next command.
- SDK I/O can wait up to 120 seconds. This is not a lease extension: avoid lifecycle/slow management operations on a client currently responsible for keeping a writer alive.

### Error handling policy

| Error | Correct response |
| --- | --- |
| Invalid argument | Fix the input; do not clamp silently or claim success. |
| Controller not found | Refresh discovery; request a new selection if necessary. |
| Disconnected | Ask for/obtain connection authorization; do not assume ownership after reconnect. |
| Writer busy | Report conflict or wait under an explicit cancellation/timeout policy. Never steal it. |
| Invalid lease / stale sequence | Stop input, refresh status, and reacquire only under the application's recovery policy. |
| Capacity / output overflow | Report exhaustion/loss. Do not report full feedback delivery. |
| Provider failure | Log/display the broker message; do not automatically reinstall or fall back to keyboard input. |
| Protocol / transport failure | Close the failed client; reconnect using a fresh session after surfacing the error. |
| Cleanup failure | Report it explicitly; do not claim all controls were released. |

Do not replay a timed-out input automatically: it might already have been applied. Reconnect/reacquire resets ownership state, but re-running an action still requires a deliberate policy.

If an operation and cleanup both fail, preserve/report both errors instead of silently replacing the original failure.

## 8. Raw IPC is a last resort

There is no network server or JSON endpoint. The local pipe carries **length-prefixed binary frames** with protocol version 1, serialized request/response exchanges, GUIDs, operation codes, full state, and bounded output.

If an official SDK truly cannot be used, use the source contract as authoritative:

- `src\GhostPad.Contracts\Wire.cs`: framing and exact serialization.
- `src\GhostPad.Contracts\Models.cs`: operation/error values and data shapes.
- `src\GhostPad.Core\ControllerManager.cs`: lease/generation/sequence behavior.
- `native\ghostpad.cpp`: an independently implemented native client.

Do not guess the wire layout from field names or serialize `GamepadState` as JSON. Preserve little-endian binary values, Windows GUID layout, version checks, bounded frame/text sizes, UTF-8 encoding, and one response per request. Never interleave two requests on one connection.

Raw clients must implement their own heartbeats, monotonically increasing submit sequences, ownership tokens, cancellation, timeouts, and cleanup. Validate against the reference SDK before trusting real input.

## 9. Acceptance checklist for an integration

- [ ] SDK binaries match the client runtime/architecture and the broker contract.
- [ ] Service connection and access failures are visible to the user.
- [ ] Controller selection uses a stable ID; absent/ambiguous devices are handled.
- [ ] Another writer cannot be displaced by accident.
- [ ] A/B/X/Y aliases and stick/trigger ranges match the state contract.
- [ ] Combined controls remain held across subsequent full-state submissions.
- [ ] Holds and idle periods maintain heartbeats without blocking the UI thread.
- [ ] Cancellation and normal shutdown reset/release before disposing the client.
- [ ] Failed input and failed cleanup are reported honestly.
- [ ] Reused controllers are not deleted/disconnected as incidental cleanup.
- [ ] Validation sends only user-approved input and distinguishes broker submission from actual application observation.
- [ ] No claim is made about guaranteed background delivery, anti-cheat compatibility, or certified crash recovery.

This guide is portable: replace checkout/build paths with the SDK location in the integrating project. Do not hardcode the original development machine's paths, controller IDs, or user SID.
