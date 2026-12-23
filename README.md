# GhostPad

Experimental Windows virtual Xbox 360 controller application using pinned HIDMaestro 2.4.1 (UMDF2). Includes a WinUI 3 settings window, headless Windows-service broker, .NET SDK, and x64/x86 native C ABI SDK.

## Build

Requirements: Windows 11 x64, .NET 10 SDK, Visual Studio 2022 C++ Build Tools, CMake, and an installed Windows SDK. No WDK is required to use the verified upstream release binary.

```powershell
.\scripts\Build.ps1
```

Provider restoration verifies the release archive SHA-256 in [provider.lock.json](provider.lock.json). Upstream source is not required to build GhostPad.

## Installer releases

Pushing a version tag such as `v0.3.0` triggers [the release workflow](.github/workflows/release.yml). It builds and tests GhostPad on Windows, publishes the self-contained x64 applications, and compiles an Inno Setup installer. Only a successful build produces a GitHub release containing `GhostPad-0.3.0-win-x64-Setup.exe` and its SHA-256 checksum. Tags must use `vMAJOR.MINOR.PATCH` with numeric components from 0 to 65535. Local builds use the version in [Directory.Build.props](Directory.Build.props); tagged builds override it with the tag version.

```powershell
git tag v0.3.0
git push origin v0.3.0
```

Download the setup EXE from GitHub Releases and run it on Windows 11 x64. It installs the settings app, broker service, native SDK files, and upstream license notices under Program Files, and adds a Start menu shortcut. The installer is **unsigned** and requires administrator approval; Windows may show a SmartScreen warning. Verify the downloaded checksum with `Get-FileHash -Algorithm SHA256`.

Setup defaults to the elevated account's Windows SID. If you provide another administrator's credentials, enter your normal user's SID (run `whoami /user` before elevation). An upgrade must retain the existing installation's authorized SID. Driver/service installation failures are reported explicitly and logged to `%ProgramFiles%\GhostPad\installation.log`. Uninstall stops and removes the service before deleting application files, but preserves `%ProgramData%\GhostPad` configuration and the shared HIDMaestro driver/certificate.

To build an installer locally, install Inno Setup 6, then run:

```powershell
.\scripts\Build.ps1 -Version 0.3.0
.\scripts\Build-Installer.ps1 -Version 0.3.0
```

The EXE and checksum are written to `artifacts\installer`. Packaging does not install a driver or service on the build machine.

## Install and launch

From an **elevated PowerShell**, after building:

```powershell
.\scripts\Install-GhostPad.ps1
.\artifacts\publish\Settings\GhostPad.Settings.exe
```

Installation explicitly uses HIDMaestro's local certificate/trust-store model, already approved for this personal-use prototype. It does not install the USB/IP backend or disable Secure Boot/Memory Integrity. The service binaries are copied to Program Files. The service runs as LocalSystem because the provider requires privileged controller creation; its pipe ACL authorizes only SYSTEM and the installing user's SID. The settings window and SDK clients run without elevation.

For a different authorized user, pass `-UserSid` during installation. An existing service with a different binary path/SID is not overwritten.

Controller configuration lives in `%ProgramData%\GhostPad\controllers.json`. GhostPad keeps an icon in the Windows system tray while settings is running. Closing the window (including Alt+F4) hides it to the tray without stopping automation. Click the tray icon or choose **Open GhostPad** from its right-click menu to reopen the same window; choose **Exit GhostPad** to quit settings. Exiting settings does not stop the broker or automation. Windows controls whether the icon appears directly on the taskbar or in the hidden-icons overflow; enable GhostPad under **Settings > Personalization > Taskbar > Other system tray icons** to keep it visible. This does not enable automatic startup at Windows sign-in.

Use Connect/Disconnect to manage live devices; Delete requires disconnection. Xbox is the only selectable profile in this release. Saved controllers are disconnected at service startup unless auto-connect was explicitly enabled.

In controller settings, enable **companion chat pad keyboard** and save while the controller is disconnected. Connecting then creates a separate virtual HID keyboard for that controller; disconnecting removes it. It is not a physically attached Xbox chat pad and applications cannot associate its keyboard events with an XInput player. Keyboard input is system-wide and goes to the active Windows input context, not specifically to a game. The option defaults off.

## Updating

Settings automatically checks the public `SaViGnAnO/GhostPad` GitHub repository's latest stable release when it starts and every six hours while running, including in the tray. Use **About GhostPad > Check for updates** to check again. A newer version appears in an update banner; nothing is downloaded or installed until you choose **Install update** and confirm.

The updater downloads the Windows x64 setup executable and matching SHA-256 file over HTTPS from this repository's release assets. It checks the asset names, URLs, download sizes, and checksum before running anything. It rejects invalid version tags, incomplete releases, corrupt downloads, and installers larger than 512 MiB. Network and GitHub rate-limit failures are logged and shown in the About page; they do not interrupt the broker.

After verification, settings closes and opens the installer with the current user's SID. Approve Windows' normal administrator prompt and retain the existing authorized SID in setup. Installation restarts the broker, temporarily disconnecting controllers; it is not an unattended background service update. Releases remain unsigned: a checksum detects corruption, not publisher identity, and the updater does not bypass SmartScreen or administrator approval. Downloads and installer logs are under `%LocalAppData%\GhostPad\Updates`.

An older installed version without updater support (including `v0.1.0`) must first be upgraded manually.

The settings UI uses compact Windows controls, a smaller default window, and reduced card padding and headings. It follows the Windows light/dark/high-contrast theme. Its adaptive controller cards show connection and writer status, with settings and test input in expandable sections. Diagnostics and preview limitations have their own navigation page. Unsaved name/auto-connect edits survive status refreshes. Reset and test controls are unavailable while another writer owns a device; disconnect remains an explicit interruption action.

The custom ghost/gamepad icon is embedded in the settings executable and supplied to the window/taskbar. Its PNG and nine-resolution ICO assets are checked in under `src\GhostPad.Settings\Assets`; regenerate them on Windows with `scripts\Build-Icon.ps1`.

To stop the service, use elevated `Stop-Service GhostPad`. Graceful shutdown resets and removes live devices. Provider driver packages are shared dependencies and are not automatically uninstalled.

## .NET automation

Reference `src\GhostPad.Sdk\GhostPad.Sdk.csproj` (or the built SDK and Contracts assemblies).

```csharp
using GhostPad;

await using var client = new GhostPadClient();
await client.ConnectAsync();
var controllers = await client.ListAsync();
var controller = controllers[0]; // Create/configure in settings first.
await client.ConnectControllerAsync(controller.Id);
await using var writer = await client.AcquireAsync(controller.Id);
writer.OutputReceived += report => Console.WriteLine($"Output source {report.Source}");
await writer.SubmitAsync(new GamepadState(
    Buttons: Buttons.South, LeftX: 0.5f, LeftTrigger: 1));
await Task.Delay(100);
await writer.ResetAsync();
```

The SDK renews exclusive input ownership every 250 ms. Read `writer.Failure` to detect heartbeat/output-handler failures; subsequent submissions and disposal surface that failure. Dispose writers before clients. `PressAsync` sends a complete state, holds it for the requested duration, and resets on cancellation; it does not merge another concurrently submitted state.

With the companion chat pad enabled before connecting, the same exclusive writer can submit complete keyboard states:

```csharp
// HID keyboard usage 0x04 is A. This is a key command, not text injection;
// the active keyboard layout and Caps Lock determine the resulting character.
await writer.SubmitChatPadAsync(new ChatPadState(ChatPadModifiers.LeftShift, Key1: 0x04));
await Task.Delay(100);
await writer.SubmitChatPadAsync(default); // release all chat pad keys
```

`IsChatPadEnabledAsync` and `ConfigureChatPadAsync` query and change the saved option; changing it requires disconnection. A chat pad state holds up to six distinct HID Keyboard/Keypad usages (0x04–0xDD) and eight modifier bits. Each submission replaces the keyboard state without changing the gamepad state. `writer.ResetAsync()` and `PressAsync` reset only the gamepad; submit a default chat pad state to release keys. Releasing the writer, session loss, lease expiry, controller disconnect, and broker shutdown attempt to release both. These safeguards require a healthy broker; crash recovery and keyboard delivery to a particular application are not certified.

Sticks accept finite `[-1,1]` values with positive Y up. Triggers accept `[0,1]`. D-pad has neutral and eight directions. Names use positional face buttons; `South` means Xbox A. Unsupported buttons, invalid values, stale sequences/generations, and conflicting writers produce typed errors. Guide/PS and advanced controller features are not advertised.

## Native C ABI

Use [native/ghostpad.h](native/ghostpad.h), the matching architecture's `GhostPad.Native.lib`, and deploy `GhostPad.Native.dll` beside your executable. Builds are under `artifacts\native-x64\Release` and `artifacts\native-Win32\Release`. Structs use the compiler's default packing; callers must not change packing. `gp_id` is the 16-byte Windows/.NET GUID layout, not network byte order.

Open a client, create/list controllers, connect, acquire a `gp_writer`, and call `gp_submit`. Submit renews ownership; call `gp_heartbeat` every 250 ms while idle. It returns captured output into a caller-owned buffer (capacity 64 recommended). `gp_release` resets controls. Check every return value and call `gp_last_error()` for details. Do not reuse a writer after release/disconnection, use a handle after close, or close a handle concurrently with an outstanding operation. Calls on one live handle are serialized.

Use `gp_chatpad_enabled` and `gp_configure_chatpad` for the saved companion-keyboard option, and `gp_submit_chatpad` with a `gp_chatpad_state` to set or release keys. Keyboard and gamepad submissions share the writer sequence and lease. `gp_reset` resets only the gamepad; submit an all-zero chat pad state to release keyboard keys.

`GhostPad.Native.Sample.exe` lists configuration. Its explicit `--smoke` option creates a temporary device, presses A briefly, resets, and removes the configuration.

## Validation

```powershell
dotnet test .\tests\GhostPad.Tests\GhostPad.Tests.csproj -c Release
# Elevated; installs the approved provider and sends short test states:
.\scripts\Evaluate-Provider.ps1
# With the broker running:
.\tools\GhostPad.Probe\bin\Release\net10.0-windows10.0.26100.0\GhostPad.Probe.exe
# With exactly one configured controller connected: five 100 ms A presses,
# at 0/3/6/9/12 seconds during a 15-second test, after a 5-second countdown:
.\tools\GhostPad.Probe\bin\Release\net10.0-windows10.0.26100.0\GhostPad.Probe.exe --repeat-a
# Hold Xbox X and full right trigger simultaneously for 10 seconds, then reset:
.\tools\GhostPad.Probe\bin\Release\net10.0-windows10.0.26100.0\GhostPad.Probe.exe --hold-x-rt 10
# Keep right trigger held while tapping X for 50 ms every 200 ms, for 20 seconds:
.\tools\GhostPad.Probe\bin\Release\net10.0-windows10.0.26100.0\GhostPad.Probe.exe --pulse-x-rt 200 20
```

The independent native XInput calls in the provider probe check buttons, diagonal D-pad, both sticks and independent triggers, then neutral. SDK acknowledgments mean submission to the provider, not observation by a game. Unit tests use a fake device solely to test GhostPad ownership, validation, reset and persistence behavior; they are not driver compatibility evidence.

## Important limitations

- Input is system-wide. Background input, target selection/routing, process injection, and exclusivity to a particular application are out of scope.
- Four XInput slots are shared with physical controllers. Card order is not a guaranteed XInput player index.
- HIDMaestro's gamepad submission path is latest-state-wins. Short rapid presses can be coalesced; games may also miss states between polls. Use explicit hold durations. Lossless report delivery is **not** established.
- GhostPad neutralizes on writer disconnection/lease expiry while the broker is healthy. Expiry is one second plus up to one 100 ms sweep interval. Abrupt broker/UMDF host crash recovery is **not certified**: the pinned upstream gamepad path does not publish owner-exit release frames, and software devices can persist. This is a prototype, not a production-ready driver release. Stop the service gracefully; do not depend on crash recovery.
- Latency thresholds, full DirectInput/GameInput/WGI coverage, 1,000 hot-plug cycles, long soaks, sleep/resume and production signing gates remain separate validation work.
- WoW compatibility and permitted automation use are not certified. No anti-cheat bypass or automated gameplay is implemented.

## Licenses

GhostPad uses unmodified upstream HIDMaestro release binaries. Preserve its release `LICENSE` and `THIRD-PARTY-NOTICES.txt` when distributing provider files; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) identifies dependencies. No GhostPad redistribution license has been selected; current scope is local/personal use.

See [GhostPad-Plan.md](GhostPad-Plan.md) for the approved scope and remaining release gates.

For coding agents integrating another application, use [GhostPad-Agent-Guide.md](GhostPad-Agent-Guide.md). It documents the current SDK contract, complete-state semantics, ownership/heartbeats, and cleanup requirements without assuming a target game.
