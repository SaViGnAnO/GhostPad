# GhostPad: research, architecture, and implementation plan

**Status:** Xbox/XInput implementation authorized; provider validation in progress.
**Research date:** November 29, 2026.
**Platform:** Windows desktop.

## Implementation validation snapshot

Updated November 29, 2026:

- Implemented the Xbox-only provider adapter, persistent controller broker/service, WinUI settings application, .NET SDK, and x64/x86 native C ABI SDK.
- Managed builds, native builds, and four focused ownership/reset/persistence/protocol tests passed.
- Installed the authorized HIDMaestro UMDF2 provider and GhostPad service.
- Native XInput probes observed buttons, D-pad, sticks, independent triggers, neutral state, rumble output, and four independent controllers.
- Standard-user .NET and x64/x86 native SDK smoke checks passed.
- The user confirmed the running settings UI can create controllers and connect/disconnect them.
- Background input and target-specific routing are out of scope.
- **Still experimental:** abrupt broker/driver-host crash recovery, lossless rapid-transition delivery, cross-process latency acceptance, extended hot-plug/soak/power testing, broader input-API compatibility, and production distribution/signing gates are not complete. Upstream gamepad delivery coalesces states and does not establish owner-exit neutralization.

This document records the architecture and implementation plan for a Windows virtual-controller product with a settings UI and a programmatic automation interface. The validation snapshot above describes the implemented prototype; the remaining design sections retain proposal context. Performance targets and phase estimates below are proposals, not established results.

## Review decisions: November 29, 2026

The user selected:

- An existing open-source provider, starting with HIDMaestro evaluation.
- Permission for HIDMaestro's documented local-certificate installation on this machine. This is permission, not evidence of a successful installation or a production signing decision.
- Xbox 360-compatible / XInput as the only initial controller profile.
- Windows 11 x64, WinUI 3, .NET 10, and x86 automation clients.
- .NET and native C ABI SDKs; CLI and Python SDK deferred.
- Local/personal use, with no paid dependencies or signing purchases.
- Four controllers, exclusive input writers, one-second writer-loss neutralization, auto-connect off, and an independent settings UI.
- Background input, exclusive per-application delivery, and target-application selection are removed from the current implementation scope by the user's subsequent instruction.

On November 29, 2026, the user removed the background-input requirement and authorized proceeding with the previously selected system-wide Xbox/XInput architecture. The target-only design gate below is historical context, not an active blocker. No process injection or focus manipulation is in scope.

### Target-only background-input design gate

A system-enumerated XInput controller is machine-visible. Its driver does not choose which process reads controller state, and cannot force an arbitrary application to consume input while unfocused. Merely selecting an executable in GhostPad does not provide either guarantee.

Two distinct delivery modes must therefore be considered:

1. **Virtual XInput mode:** driver-backed, system-visible controller. No target-only or universal background-input guarantee. This mode is insufficient for the user's essential requirement.
2. **Cooperative target mode:** integrate a GhostPad adapter/plugin into an application the user controls or an application with a documented input-injection/automation extension API. Route input through an authenticated per-target channel instead of publishing it through a system-wide virtual controller. The target integration implements background consumption. Isolation and behavior can be guaranteed only for specifically supported, tested targets and integration contracts.

Cooperative target mode is not indistinguishable physical-controller emulation for arbitrary unmodified applications. If both arbitrary unmodified XInput compatibility and guaranteed exclusive background delivery are required, there is no supported general-purpose architecture established by this research. Do not promise those guarantees or silently replace them with focus changes, window messages, or a globally visible controller.

Do not add process injection, XInput proxy DLL deployment, or system-wide input filters as an assumed workaround. Such approaches require named target applications, explicit scope and permission, and a separate compatibility/design review; they still do not establish a universal guarantee.

**Next decision:** identify the actual target application(s) and whether a cooperative adapter or documented target API is available. Until then, provider feasibility cannot establish the full requested outcome.

### Target identified and feasibility outcome

The user identified **World of Warcraft: Forever, build 1.60.1.71139**, as an unmodified third-party target, with no known integration API. The user confirmed that both physical XInput-style emulation and guaranteed exclusive background delivery remain essential.

Blizzard's gamepad announcement confirms XInput controller support. It does not establish background controller consumption, per-process device isolation, or a supported external automation input API. The exact build's background-input behavior has not been tested. [S23]

**Historical outcome:** The exclusive-background design was blocked. That requirement has since been removed. The approved implementation is a system-visible XInput controller with no exclusive/background guarantees.

Possible ways to reopen implementation:

- Relax exclusive delivery and accept a system-visible XInput device, with the target's background behavior tested and explicitly bounded.
- Obtain a supported integration contract from the target developer that supplies exclusive background consumption.
- Use a separately isolated Windows environment for the target and controller, if acceptable. Isolation changes the deployment model and still requires testing the game's background behavior, graphics support, and platform-policy compatibility; it is not an already-validated solution.

The user selected the system-visible XInput route by removing the background requirement. Application implementation and the previously authorized HIDMaestro installation may proceed; injection/filter workarounds remain out of scope.

The product must not represent automated gameplay or input broadcasting as approved by Blizzard. Blizzard has an explicit policy against software mirroring inputs across multiple WoW clients; the permissibility of the intended automation use requires separate verification. [S24]

## 1. Executive recommendation

Build GhostPad as three separate layers:

1. A Windows-native settings application for controller configuration, connection management, and diagnostics.
2. A headless local broker that owns virtual devices and exposes a stable automation API.
3. A driver-backed emulation provider that enumerates actual Windows input devices, rather than intercepting individual applications.

**Recommended starting direction:** Evaluate a maintained UMDF 2 HID-emulation provider first, with HIDMaestro as the open-source candidate. Compare a commercial VirtualPad provider if licensing is acceptable. Select exactly one production provider after compatibility, installation, signing, and failure-recovery testing.

Do not automatically adopt HIDMaestro's locally trusted self-signing installation model. Its upstream compatibility and latency statements are claims to verify, not GhostPad guarantees. If a redistributable, acceptably signed provider cannot meet the requirements, explicitly choose and fund an owned driver implementation.

For an owned implementation, prefer UMDF 2 where proven feasible; use KMDF plus Microsoft's Virtual HID Framework (VHF) for generic HID, and a separately validated Xbox-compatible device path where required. **VHF alone does not establish XInput compatibility.**

Do not base a new production product on the retired ViGEmBus. It is useful as a historical architectural reference and optional laboratory comparison, not the default dependency.

### Proposed initial scope

- Supported Windows 11 desktop releases on x64; exact tested builds recorded at release.
- Four configurable GhostPad controllers, using the Xbox profile only initially.
- Xbox 360-compatible / XInput only. DualShock 4-compatible and generic HID profiles are deferred.
- Buttons, two analog sticks, two independent analog triggers, and an eight-direction D-pad plus neutral.
- A .NET SDK and a native C-compatible SDK. Command-line and Python interfaces are deferred.
- Connect/disconnect and profile selection in the settings UI.
- Capture ordinary rumble/output requests as API events where the selected profile supports them.
- Local operation only; no cloud account or network listener.

Xbox One/Series-specific identity, DualSense, touch/gyro automation, adaptive triggers, audio, controller remapping, recording/replay, and remote input are later features unless explicitly promoted into scope.

## 2. Compatibility model: API versus controller identity

The UI should not treat "XInput," "Xbox," and "PlayStation" as three equivalent categories. XInput is an application API; Xbox and PlayStation identify controller families and protocols.

| Concept | What it means for GhostPad | Important limitations |
| --- | --- | --- |
| XInput | Applications retrieve a standard Xbox-style state through XInput. | Four user indices, 0-3. Physical and virtual XInput controllers compete for available slots. Generic HID and native PlayStation devices are not automatically XInput devices. |
| DirectInput | Legacy desktop applications enumerate controllers and their axes/buttons. | Layouts vary. The standard XUSB-to-DirectInput mapping combines both triggers onto one axis and does not expose XInput vibration. |
| HID | Windows enumerates descriptors, collections, input reports, feature reports, and output reports. | A valid gamepad descriptor does not guarantee recognition by XInput, SDL mappings, or a particular game. |
| GameInput / Windows.Gaming.Input | Modern Windows input consumers that must also be included in compatibility testing. | Admission and mappings must be verified for each profile. They are not substitutes for a device-emulation driver. |
| Xbox-compatible profile | A particular emulated identity/protocol, initially Xbox 360-compatible. | This does not imply Xbox One/Series fidelity, headset audio, or every Xbox feature. |
| PlayStation-compatible profile | Initially a DualShock 4-compatible HID identity and report protocol. | XInput-only applications need an Xbox profile or an external translation layer. Changing button labels does not create a native PlayStation controller. |

Microsoft documents the XInput limit and the standard XUSB/DirectInput behavior. [S1][S2][S3] GameInput is Microsoft's newer unified input-consumption API. [S4]

### Intended profile behavior

| UI profile | XInput | DirectInput / HID | Initial capability boundary |
| --- | --- | --- | --- |
| Xbox 360-compatible (XInput) | Required; independently measured. | Standard Xbox mapping expected, including combined triggers in the legacy view. | Standard controls and two-motor rumble events. No audio. |
| DualShock 4-compatible (PlayStation / HID) | Not advertised. | Required basic controls; native recognition tested in selected applications. | Standard controls. Required identification/feature reports must be valid; advanced touch and motion automation deferred. Rumble/light output only if validated. |
| Generic HID gamepad (DirectInput) | Not advertised. | Required descriptor-defined controls, including separate trigger axes. | Standard controls; no initial HID PID force-feedback engine. |

All entries are intended release requirements, not assertions that a backend already satisfies them. A profile that fails its gate is unavailable in release builds, with a visible explanation; it must not silently become another profile.

An Xbox profile will not offer simultaneous independent triggers through the standard legacy XUSB mapping. Users needing that behavior in DirectInput should select the generic HID profile. [S2][S3]

## 3. Technology and emulation options

### Driver frameworks and device presentation

| Approach | Advantages | Limitations and risks | GhostPad assessment |
| --- | --- | --- | --- |
| KMDF + VHF | Microsoft-supported virtual HID construction; WDF handles much PnP/power/queue infrastructure; suitable for generic gamepads and controlled report delivery. | Custom kernel code requires production signing, security review, and kernel debugging. VHF is kernel-mode-only; it does not supply an Xbox protocol implementation. | Strong owned generic-HID option, not a complete Xbox solution. |
| UMDF 2 HID minidriver | Custom driver logic runs in user mode, reducing kernel crash exposure; supported HID minidriver model and Microsoft samples. | Still a driver package, installed with elevation and subject to trust/policy. More HID handling than VHF. XInput requires an additional, verified compatibility path. User-mode driver failure can still disrupt input. | First framework to evaluate for maintainability and fault isolation. |
| Owned KMDF virtual bus / virtual USB-style devices | Can reproduce device enumeration and vendor-specific behavior for Xbox and PlayStation profiles without application changes. | Considerably more PnP, identity, request, feature-report, output, and power-management work. Proprietary or incompletely documented protocol behavior is a major risk. | Viable if driver ownership is a requirement and the schedule supports it. |
| WDM without WDF | Maximum low-level control. | More manual lifetime, cancellation, IRQL, synchronization, and PnP/power handling. No clear benefit for this project's baseline. | Avoid unless a specific unsupported requirement demands it. |
| USB emulation frameworks / USB-IP | Can provide USB-device behavior, including composite interfaces where justified. | Does not implement controller protocols automatically. Additional host-controller/kernel dependencies, licensing, signing, deployment, and possibly transport complexity. | Investigate only for a demonstrated requirement, not the standard-input MVP. |

Microsoft documents that VHF currently supports kernel-mode HID sources, and separately documents both KMDF and UMDF HID minidrivers with the `vhidmini2` sample. These are different approaches: UMDF does not directly use VHF. [S5][S6]

### Existing projects and alternatives

| Option | Advantages | Limitations / current evidence | Recommendation |
| --- | --- | --- | --- |
| ViGEmBus + ViGEmClient | Established Xbox 360 and DualShock 4 virtual-device architecture; BSD-3-Clause driver source; extensive historical adoption. | Officially retired; no future updates promised. Older updater configurations reference a transferred domain. Existing signed binaries do not confer signing rights on modified builds. | Do not choose as the new production foundation. [S7][S8] |
| Nefarius VirtualPad | Commercial peripherals-emulation framework; potential route to maintained driver technology and support. | Public documentation establishes commercial business-partner availability, not price, exact profiles, redistribution rights, signing coverage, or service-level guarantees. | Request terms and an evaluation before selection. [S9] |
| HIDMaestro | Current upstream describes UMDF 2 HID emulation, an XUSB companion path, multiple profiles, hot-plug, and .NET integration. Potentially avoids writing a complete driver stack. | Upstream x64 installation uses a locally created/trusted certificate; ARM64/composite cases can use a USB/IP kernel dependency. API churn, physical-device identity interactions, package trust, and independent compatibility need evaluation. | Leading open-source feasibility candidate, not yet production-approved. [S10][S11][S12] |
| vJoy | Virtual joystick interface with rich axes/buttons/POVs; useful for DirectInput/simulation tooling. | Not a general XInput or native PlayStation solution. BRUNNER's fork provides signed Windows 10/11 builds but explicitly promises limited maintenance effort. | Not the primary provider; consider only for a specific joystick requirement. [S13][S14] |
| XInput proxy DLLs / API hooks | Fast experimentation in a cooperating target process. | Per-application installation, architecture/version differences, application policy conflicts, and no true system-wide controller enumeration. | Reject as the product architecture. |
| SendInput / window messages | No controller driver needed for keyboard/mouse automation. | SendInput synthesizes keyboard and mouse input, not gamepad devices. | Cannot satisfy GhostPad's core requirement. [S15] |
| Higher-level wrappers such as vgamepad | Convenient scripting surface. | A wrapper inherits its underlying driver's compatibility, support lifecycle, and installation requirements. | Potential API reference; not a replacement for backend selection. |

### Research snapshot and evidence limits

- HIDMaestro's latest release observed through GitHub was **v2.4.1, November 28, 2026**. Its source license file contains MIT terms; GitHub's automated license metadata returned `NOASSERTION`. Review the actual license and every bundled component before redistribution.
- Its release notes include corrected controller mappings/names and a prior slow controller-creation path. This reinforces the need to pin a release and test exact profiles, not rely on broad marketing claims.
- BRUNNER vJoy's latest release observed was **v2.2.2.0, December 19, 2023**; its README explicitly limits maintenance commitment.
- No candidate was installed or benchmarked during this research. No vendor pricing or private SDK access was obtained.
- Availability of source or a signed binary is not proof of future Windows compatibility, acceptable redistribution, or accurate hardware impersonation.

### Backend selection rule

After plan approval, evaluate only the leading candidate and, if approved, one commercial alternative. Choose one provider for the initial product.

Selection requires:

1. Correct Xbox state through real XInput calls, not just appearance in Game Controllers.
2. Correct DualShock 4 and generic HID controls through independent consumers.
3. Four-controller lifecycle support and clear behavior with physical controllers present.
4. A documented deployment/trust path accepted for the intended audience.
5. Neutral-state recovery after writer, broker, and driver-host failure.
6. Measured latency, bounded resource use, and supported PnP/power behavior.
7. Acceptable licenses, redistribution terms, maintenance policy, and identity handling.

If no provider passes, stop and review an owned-driver budget and revised schedule. Do not substitute a generic HID-only implementation and call it XInput support.

## 4. Proposed architecture

```text
Automation application                 GhostPad settings UI
(.NET / native SDK / CLI)               (configuration and diagnostics)
           |                                      |
           +---------- authenticated local IPC ---+
                                  |
                     GhostPad Broker Windows service
                     - controller configuration and IDs
                     - device lifecycle / writer leases
                     - validation / bounded input delivery
                     - output events / health / diagnostics
                                  |
                     Selected emulation-provider adapter
                     (one production implementation)
                                  |
                  Installed UMDF or KMDF driver/device stack
                  - enumeration / identity / report protocol
                  - state submission / output handling
                  - validated failure cleanup
                                  |
              Windows input consumers in other applications
              XInput | DirectInput | HID | GameInput | WGI
```

The settings application is not in the input delivery path. Closing it must not interrupt an automation session. The broker must work without an interactive UI.

### 4.1 Broker responsibilities and boundaries

- Own device handles and serialize lifecycle changes.
- Assign stable GhostPad controller IDs independent of Windows' XInput user indices.
- Keep configuration persistence separate from the existence of a live device.
- Allow one input-writer lease per controller; multiple clients may observe state/events.
- Authorize clients by Windows identity and explicit controller access policy.
- Use bounded queues, monotonic sequence numbers, cancellation, and explicit backpressure.
- Return structured errors rather than silently ignoring unsupported operations.
- Read output/rumble asynchronously and expose it to the owning client.
- Persist configuration transactionally; reconcile actual device state after restart.
- Report provider, driver, API, and schema versions separately.

No dynamic profile plugins, arbitrary HID descriptors supplied by untrusted callers, kernel scripting, or remote endpoints in the MVP.

### 4.2 Input transport

Start with local named pipes and a versioned, length-prefixed binary protocol. Use an asynchronous connection for commands/input and a separate event stream so observers cannot block input delivery.

Begin with provider-supported submission APIs; do not expose raw driver IOCTLs to arbitrary automation clients. For an owned driver, use narrowly scoped, size-validated requests and a service-only device-interface ACL.

Use complete controller-state snapshots as the primary submission operation. Provide convenience setters in SDKs that update a local state builder and explicitly commit it. A commit publishes one controller's complete state atomically.

Preserve ordered button transitions and accepted report order. Do not introduce "latest state wins" coalescing that drops a quick press/release pair. Reject submissions with an explicit queue-full/timeout result when capacity is exhausted. Reserve lifecycle/reset handling so queue saturation cannot prevent neutralization.

Shared memory is a measured optimization only if named-pipe overhead prevents the agreed target. Any such change requires defined ownership, memory ordering, validation, bounded storage, and equivalent error semantics.

### 4.3 Driver/provider responsibilities

- Enumerate and remove actual devices and their input interfaces.
- Translate canonical state into fixed, approved profile reports.
- Supply identification, feature, and output behavior necessary for each claimed identity.
- Handle cancellation, concurrent output reads, device removal, and power transitions safely.
- Provide the failure-recovery behavior required below, including broker-loss recovery.

For an owned generic-HID KMDF implementation, use a root/software-enumerated parent and per-controller device contexts, with VHF-created HID devices. Validate child removal and re-enumeration before fixing the exact device-tree design.

For Xbox-compatible emulation, validate the XInput/XUSB or applicable HID-to-XInput path separately. Advertising a familiar VID/PID, adding an `IG_` string, or copying a descriptor is not sufficient proof.

Use reviewed, fixed profiles. Generic HID should use an appropriately assigned/authorized identity. Branded compatibility identities require legal and redistribution review; do not imply affiliation or official certification.

## 5. Proposed technology stack

| Component | Proposed technology | Rationale |
| --- | --- | --- |
| Settings application | C# / .NET 10 LTS, WinUI 3, Windows App SDK, MVVM | Windows-native UI and accessibility without a web runtime or cross-platform abstraction. [S16][S17] |
| Broker | C# / .NET 10 Worker Service with Windows service hosting | Headless lifecycle, asynchronous IPC, maintainable service management. Benchmark managed-runtime behavior before accepting latency targets. |
| Native boundary | Small C ABI library and native Windows interop | Stable automation access without requiring .NET in native clients. |
| Driver, if owned | C/C++ with WDK; UMDF 2 or KMDF according to the approved provider/design | Keep kernel code small and framework-based. |
| Development tools | Microsoft-supported Visual Studio, matching Windows SDK/WDK, MSBuild, WinDbg | Pin compatible versions after provider evaluation; do not automatically install toolchains. [S18] |
| Installation | Signed bootstrapper/MSI, provisionally WiX | Install app, service, and driver with rollback. Packaging/tool licensing must be reviewed. |
| Tests | .NET unit/integration tests; native XInput/DirectInput/HID/GameInput probes; WDF/driver validation tools | Verify consumer-visible behavior, not only SDK returns. |
| Diagnostics | ETW/EventSource, service event log, opt-in diagnostic export | Low-overhead instrumentation and actionable installation/runtime errors. |

Microsoft's current WDK guidance pairs the latest WDK with Visual Studio 2026 and provides an older compatible WDK path for Visual Studio 2022. Provider build requirements may differ. Choose a supported, reproducible pairing rather than mixing arbitrary latest versions. [S18]

The native SDK should ship x64 and x86 client libraries so 32-bit automation can communicate with the x64 broker. This does not require a 32-bit Windows driver. ARM64 drivers and clients are a separate support decision.

## 6. Programmatic interface and state semantics

### Proposed operations

| Operation | Contract |
| --- | --- |
| ListProfiles / GetCapabilities | Enumerate available, verified profiles and their exact supported features. |
| CreateController / DeleteController | Create/remove a configuration record with a stable ID; live removal requires authorized disconnect. |
| Connect / Disconnect | Perform device arrival/removal and report completion or timeout/failure. |
| AcquireWriter / ReleaseWriter | Obtain exclusive input ownership; conflicting ownership is an explicit error. |
| SubmitState | Publish a complete validated state with sequence number and controller generation. |
| Reset | Publish neutral controls, not disconnect the device. |
| GetStatus / SubscribeEvents | Observe connection, ownership, driver health, output requests, and errors. |

Use separate acknowledgments for request acceptance and provider submission where applicable. Neither acknowledgment proves a target application has sampled a state.

### Canonical input model

- Face buttons use positional names: south, east, west, north, with Xbox and PlayStation aliases.
- Include shoulders, stick clicks, menu/start, view/back, and profile-specific system buttons.
- Sticks: normalized finite values in `[-1, 1]`; positive Y means up in GhostPad's API. Convert sign/range per profile.
- Triggers: normalized finite values in `[0, 1]`, independently represented.
- D-pad: neutral plus eight directions; contradictory directions are rejected by the convenience API.
- No dead zones, response curves, or automatic trigger thresholds in the base API. Games may apply their own.
- Reject NaN, infinity, out-of-range values, unsupported controls, stale generations, malformed messages, and invalid handles with typed errors.
- Define deterministic rounding and exact neutral/minimum/maximum report values in the protocol specification.
- Do not claim Guide/PS behavior through every public XInput version; expose system-button support as a profile/consumer-specific capability.

Two controllers cannot be updated atomically from the target application's perspective. A multi-controller convenience operation may batch transport, but must not promise synchronized sampling.

### Input visibility and automation timing

A game polling once per frame can miss a short press even if GhostPad delivered both transitions correctly. SDK documentation must explain this and provide a timed press helper with caller-selected hold duration and cancellation cleanup. Do not promise that arbitrary rapid taps are visible to every application.

The virtual controller is system-visible, not injected into a chosen process. GhostPad does not guarantee background-input behavior or restrict a device's input to one target application; each application decides which controllers and focus states it consumes. Background input and target-specific routing are explicitly outside the approved implementation scope.

### Ownership and failure behavior

Proposed default: heartbeat every 250 ms; expire an input lease after 1 second without a heartbeat. These values require approval and measurement.

- Writer loss: neutralize controls; retain connection for UI-managed controllers.
- Ephemeral SDK-created controllers: disconnect after owner loss or disposal.
- UI closure: do not affect a writer owned by another process.
- Broker crash: driver/provider must neutralize or remove devices within the approved recovery bound. A broker-only timer cannot satisfy this case.
- Driver-host crash, sleep/resume, and service restart: publish neutral state before accepting new input; require fresh ownership and generation.
- Profile changes: neutralize, disconnect, recreate the device, then reconnect if requested. No in-place mutation of an active device descriptor.
- Default startup: do not automatically reconnect saved controllers. Auto-connect is an explicit per-controller option.

If a provider cannot demonstrate broker-loss recovery, reject it or revise the requirement explicitly before shipping.

## 7. Settings UI

### Controller page

Each controller card should show:

- User-assigned name and stable GhostPad ID.
- Profile selector with the explicit labels in Section 2.
- Desired and actual connection state: disconnected, connecting, connected, disconnecting, or error.
- Connect/disconnect control; a separate delete-configuration action.
- Capability summary: XInput/HID support, legacy trigger caveat, and supported output features.
- Input-writer owner/status and an authorized "release input / reset" action.
- Actual XInput index when reliably determined; otherwise "not determined." Never present the card number as a guaranteed player index.
- Optional auto-connect setting, off by default.

While connected, changing the profile requires confirmation that the controller will disconnect/reconnect and may receive a new player index. Active automation must receive an explicit interruption event.

### Diagnostics and test page

- Show service/driver versions, provider, architecture, health, and signing/installation status.
- Display button, stick, trigger, and D-pad state at a UI-friendly refresh rate, independent of report submission.
- Offer an explicit test-input mode that acquires the same exclusive writer lease as automation.
- Release test input on focus loss, test-mode exit, and window closure.
- Show actionable errors for exhausted XInput slots, access denied, unsupported profiles, missing service/driver, signature/policy failures, and failed removal.
- Export logs only on request; exclude input contents and sensitive process/path details by default.
- Use keyboard navigation, screen-reader labels, high-DPI support, and non-color-only status cues.

The UI must not claim successful connection until required device interfaces are present. If a game caches enumeration until restart, explain that application-specific limitation rather than repeatedly cycling controllers.

## 8. Installation, signing, security, and distribution

### 8.1 Owned kernel driver

For normal modern Windows retail deployment, plan for a Microsoft dashboard-signed driver package, not just an ordinary application signature.

- Establish an eligible Partner Center / Hardware Dev Center account and certificate ownership.
- Microsoft currently requires at least one valid EV certificate associated with the account for attestation and WHCP submissions.
- Individual submissions may use an associated Authenticode certificate under Microsoft's documented rules; EV account enrollment and signing every submission are not the same requirement.
- Use SHA-256 signing, appropriate catalogs/package signatures, protected signing keys, and a controlled release pipeline.
- Budget for identity verification, certificates/key storage, signing operations, HLK infrastructure, and ongoing maintenance.
- Modified third-party drivers require a new appropriate signing submission. Their existing signatures do not cover changes.

Current Microsoft documentation describes **attestation signing as for testing purposes only**. It does not require HLK and is not Windows certification; it cannot publish to Windows Update for retail audiences. Plan WHCP/HLK-tested dashboard signing for a production owned-driver release, and confirm applicable device tests and eligibility with Microsoft before committing the launch schedule. [S19][S20]

### 8.2 UMDF and third-party packages

UMDF reduces custom kernel code, not the need for package installation, trust, and policy compliance. Verify the actual submitted binaries, package catalog, supported architectures, and deployment route.

HIDMaestro's upstream describes local self-signing and adding a certificate to machine trust stores on x64; it also documents different ARM64/backend constraints. Do not treat this as universal Windows signing policy, an enterprise-approved route, or Microsoft certification. [S10]

For a commercial provider, obtain written redistribution/update rights and confirm who signs and supports every included driver package. An unchanged signed dependency should not be rebranded as a GhostPad-authored driver.

### 8.3 Test environments versus customer environments

- Kernel development, Driver Verifier, test signing, and failure injection belong on dedicated disposable VMs and dedicated test hardware.
- Test-signed kernel code normally requires an explicitly configured test environment; Secure Boot can protect against test-mode changes. Never alter the shared development machine's boot/security configuration for this project. [S21]
- Production acceptance requires Secure Boot and Memory Integrity/HVCI enabled.
- No installer should ask users to disable those protections or automatically add broad root trust.
- For owned kernel code: use non-executable allocations, no writable/executable pages, no dynamic kernel code, and current WDK compatibility checks. [S22]

### 8.4 Least privilege and lifecycle

- Elevation for installation, service registration, repair/update, and driver removal only.
- Routine approved automation should run as a standard user.
- Choose a least-privileged service identity that can access the selected provider; do not default to LocalSystem without a demonstrated requirement.
- Enforce named-pipe ACLs, reject remote pipe clients, authenticate identities, and prevent cross-user controller takeover.
- Validate all messages again at the driver boundary where applicable.
- Bound controller counts, queue sizes, payload sizes, and callback work.
- Do not install unrelated filters or hide physical controllers by default.
- Keep driver ownership separate from app ownership during uninstall; never remove a shared provider used by other applications without an explicit safe policy.
- Support interrupted-install rollback, reboot-required reporting, upgrade compatibility, and removal of present virtual devices.

Driver signing is not an anti-cheat approval. Compatibility with protected applications is title/vendor-specific and must be tested only in permitted scenarios. GhostPad will not bypass anti-cheat, application authentication, or platform restrictions.

## 9. Technical challenges and mitigation

| Challenge | Mitigation / decision |
| --- | --- |
| XInput discovery and behavior | Prove real calls through Windows XInput versions; test capabilities, state, output, slot contention, and reconnects. Do not infer success from HID enumeration. |
| Branded HID fidelity | Review descriptors plus feature/output protocols and initialization. Test exact DS4 identity; do not promise complete hardware equivalence. |
| Four-slot XInput limit | Show actual availability and errors; account for physical controllers; no promise of fixed indices or more than four XInput slots. |
| Duplicate observations | Verify one logical device is not accidentally delivered twice to applications combining input APIs. Test Steam Input enabled and disabled. |
| Axis/trigger/D-pad conversion | Golden report vectors and independent consumers; exact neutral/extrema, diagonal hats, simultaneous triggers, and profile mappings. |
| Input ordering versus low latency | Bounded ordered delivery; no silent edge dropping; explicit backpressure and documented game-polling limitations. |
| Removal races and stuck input | Per-device generations, cancellation-safe teardown, neutralization, watchdog/failure cleanup, and reconnect stress tests. |
| Scheduling and managed-runtime pauses | Measure tail latency under load and GC; keep input work off UI threads; optimize only demonstrated bottlenecks. |
| Suspend/resume and session changes | Defined neutral/reset policy; service/device reconciliation; dedicated power and logon/logoff tests. |
| Hardware identity collisions | Avoid global registry changes that rename or alter matching physical devices; test a real controller with the same branded identity. |
| Backend maintenance and signing | Pin dependencies; track exact packages and notices; own an update/rollback policy; revalidate after Windows/provider changes. |

## 10. Verification and proposed acceptance targets

Agree on these targets before implementation. They are goals to measure on a published reference machine/configuration, not hard real-time guarantees.

### Functional and lifecycle acceptance

- Exercise every supported button, both stick axes at center/extrema and representative intermediate values, simultaneous triggers, all D-pad directions, and neutral.
- Validate actual consumer-visible output with native XInput, DirectInput, raw HID, GameInput, and WGI probes as applicable to the profile.
- Test 32-bit and 64-bit applications, four simultaneous devices, mixed profiles, and physical-controller coexistence.
- Test empty/full XInput slots, disconnect during submission/output, writer conflicts, stale handles, and profile switching.
- Complete 1,000 connect/disconnect cycles per initial profile with no orphaned present devices or leaked live handles. Historical non-present PnP records are not automatically a leak.
- Complete an eight-hour, four-controller soak at 1,000 submissions/second/controller with bounded queues and no sustained resource growth after warm-up.
- Kill the writer, broker, and UMDF host where applicable; demonstrate neutralization or removal within the approved 1-second recovery goal.
- Verify clean install, update, rollback, service restart, uninstall, sleep/resume, and reboot with Secure Boot and HVCI enabled.
- Driver-specific WDF/Verifier, static analysis, applicable HLK, and package-validation gates must pass on dedicated test systems.

### Latency and responsiveness

- Proposed state-observation target: SDK submission to an independent native consumer seeing the state, **p95 <= 2 ms and p99 <= 5 ms**, under a defined nominal load.
- Run separately for each profile/API, one and four controllers, and idle and CPU-load conditions.
- Use QPC timestamps across processes on the same machine; have the probe sample sufficiently often, record its sampling interval/overhead, and use distinguishable state sequences.
- Publish sample count, loss/skipped observations, p50/p95/p99/max, report cadence, CPU use, OS build, hardware, and security configuration.
- Measure IPC/provider-submit latency separately so application polling is not mistaken for driver overhead.
- Proposed hot-plug goal: required Windows probe interfaces reflect connect/disconnect within **2 seconds at p95**; game-level cached enumeration is documented separately.
- No UI rendering, synchronous logging, or observer callbacks on the critical input path.

At 60 Hz, a game can add approximately one frame of sampling delay. Do not advertise the SDK-to-probe target as universal in-game latency. Upstream microsecond latency claims are not substitutes for this benchmark.

### Compatibility matrix

Maintain a release matrix covering:

1. Windows XInput consumers, including the versions used by target applications.
2. Legacy DirectInput desktop applications.
3. Raw HID consumers and SDL-based applications.
4. GameInput and Windows.Gaming.Input consumers.
5. At least one browser Gamepad API consumer, accounting for browser permission/focus rules.
6. The user's named priority applications, with Steam Input on/off where relevant.

Record pass/fail, controller profile, application/build, OS/build, translation layers, and known restrictions. Do not claim compatibility with every Windows application.

## 11. Phased implementation plan

**Every phase involving code, installations, prototypes, or certificate changes starts only after explicit approval of this plan.** A feasibility failure may require a second design review before continuing.

| Phase | Deliverables | Exit gate | Planning estimate |
| --- | --- | --- | --- |
| 0. Review and decisions | Approved scope, ownership model, target applications, distribution route, budget, and acceptance targets. | Written agreement; no unresolved release-blocking assumptions. | Review-dependent |
| 1. Provider feasibility | Disposable test harness; pinned HIDMaestro evaluation; VirtualPad evaluation only if authorized; minimal Xbox/DS4/generic-device tests; trust/licensing findings. | One candidate passes core compatibility, service access, lifecycle, failure recovery, and installation gates; otherwise pause for owned-driver review. | 1-3 engineering weeks, excluding vendor response time |
| 2. Core lifecycle and protocol | Broker, configuration records, provider adapter, IPC schema, writer leases, reset, errors, .NET SDK. | Four devices controlled headlessly; independent probes verify state; failure/ownership tests pass. | 2-4 weeks |
| 3. Profiles and automation API | Final mappings/capabilities, native C ABI clients, CLI, output events, SDK documentation. | Every required input and transition passes cross-API tests; x86/x64 clients interoperate. | 2-4 weeks |
| 4. Settings UI | Controller cards, profile changes, connect/disconnect, test mode, diagnostics, accessibility. | UI actions match actual device state; closing UI leaves automation intact; safe test-mode cleanup. | 2-3 weeks |
| 5. Packaging and hardening | Installer/service permissions, upgrade/rollback/uninstall, signing pipeline, load/soak/power tests, measured performance. | Supported clean systems install without weakened security; release gates pass. | 3-6 weeks plus external signing/certification time |
| 6. Pilot and release | Target-application matrix, versioned SDKs, support documentation, known limitations, rollback package. | Approved pilot results and production signing/distribution readiness. | 1-2 weeks plus remediation |

These ranges assume an experienced Windows developer using a passing existing provider, not a guaranteed deadline. Some UI/API work can overlap after the core contract is stable; certification and provider changes may dominate elapsed time.

**Owned-driver branch:** Insert a separately estimated driver project after Phase 1 if required. Allocate several additional months for Xbox protocol/device emulation, HID profiles, PnP/power/cancellation, security and certification, with specialist Windows-driver expertise. Do not equate a small VHF generic-gamepad prototype with a completed three-profile driver.

Begin signing-account/certificate and HLK eligibility discussions early once the ownership/distribution route is approved. Do not defer them until the final installer.

## 12. Decisions required before implementation

| Decision | Proposed default | Why approval matters |
| --- | --- | --- |
| Own driver versus integrate existing technology | Integrate a maintained provider first, preserving GhostPad's API; owned driver only if necessary or explicitly required. | Determines cost, licensing, support responsibilities, and whether GhostPad is a driver product or an application over another driver's technology. |
| Paid provider allowed? | Evaluate only with approved budget/terms; no assumed pricing. | VirtualPad availability and rights are not established by public docs. |
| Production trust model | No automatic machine-root installation or disabled security; approved signed package route. | Can disqualify a technically capable provider or require funded signing work. |
| Windows/architecture scope | Supported Windows 11 x64; x86 clients, no initial ARM64/Server/S mode support. | ARM64/backend and policy differences add significant deployment testing. |
| Initial personas | Xbox 360-compatible, DualShock 4-compatible, generic HID. | Xbox One/Series and DualSense are separate fidelity projects. |
| Number of controllers | Four GhostPad records/devices initially. | XInput's four-slot limit remains regardless of other HID capacity. |
| Automation languages | .NET and native C ABI first; CLI; Python binding later unless a primary need. | A Python-first requirement may change SDK delivery order. |
| Priority applications | User to name the initial test list. | "Compatible with Windows" is not an actionable universal guarantee. |
| Failure and persistence policy | Exclusive writers; 1-second lease expiry; saved devices disconnected unless auto-connect is enabled. | Affects long-running automation and safety versus convenience. |
| Service/session policy | Standard-user clients, explicit authorized user group, local-only; no cross-user takeover. | Windows devices are machine-visible even when commands are user-scoped. |
| Advanced feedback/features | Ordinary output events where validated; no initial motion/touch/audio/adaptive-trigger implementation. | Full PlayStation hardware fidelity is much larger than standard input. |
| Product/license/distribution | Decide open-source versus commercial model and intended release channel before dependency selection. | Controls license obligations, signing investment, installer choices, and support policy. |
| Performance goals | Approve the measurable targets in Section 10 after selecting reference hardware. | Prevents untestable "low latency" claims or unfunded guarantees. |

The review decisions above supersede unselected defaults in this initial proposal. Only the Xbox profile and .NET/native SDKs are in the approved initial scope; multi-profile verification and delivery are deferred. The background-input requirement has been removed and implementation is authorized. Production distribution remains a subsequent documented gate.

## 13. Sources

Primary Microsoft documentation and upstream project material were used. Project statements about compatibility, performance, and installation remain upstream claims until independently validated. Web pages and release status can change; re-check before implementation and release.

- **[S1]** Microsoft: [Getting started with XInput](https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput).
- **[S2]** Microsoft: [XInput and DirectInput comparison](https://learn.microsoft.com/en-us/windows/win32/xinput/xinput-and-directinput).
- **[S3]** Microsoft: [DirectInput and XUSB device mappings](https://learn.microsoft.com/en-us/windows/win32/xinput/directinput-and-xusb-devices).
- **[S4]** Microsoft: [GameInput introduction](https://learn.microsoft.com/en-us/gaming/gdk/docs/features/common/input/overviews/input-overview).
- **[S5]** Microsoft: [Virtual HID Framework](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/virtual-hid-framework--vhf-).
- **[S6]** Microsoft: [Creating WDF HID minidrivers](https://learn.microsoft.com/en-us/windows-hardware/drivers/wdf/creating-umdf-hid-minidrivers), including its linked [vhidmini2 sample](https://github.com/microsoft/Windows-driver-samples/tree/main/hid/vhidmini2).
- **[S7]** Nefarius: [ViGEm end-of-life statement](https://docs.nefarius.at/projects/ViGEm/End-of-Life/).
- **[S8]** Nefarius: [ViGEmBus upstream](https://github.com/nefarius/ViGEmBus).
- **[S9]** Nefarius: [VirtualPad commercial framework](https://docs.nefarius.at/projects/VirtualPad/).
- **[S10]** HIDMaestro: [Upstream README](https://github.com/hifihedgehog/HIDMaestro/blob/master/README.md).
- **[S11]** HIDMaestro: [v2.4.1 release](https://github.com/hifihedgehog/HIDMaestro/releases/tag/v2.4.1).
- **[S12]** HIDMaestro: [Source license file](https://github.com/hifihedgehog/HIDMaestro/blob/master/LICENSE).
- **[S13]** BRUNNER: [vJoy upstream and maintenance statement](https://github.com/BrunnerInnovation/vJoy).
- **[S14]** BRUNNER: [vJoy v2.2.2.0 release](https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0).
- **[S15]** Microsoft: [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput).
- **[S16]** Microsoft: [WinUI 3](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/).
- **[S17]** Microsoft: [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).
- **[S18]** Microsoft: [Windows Driver Kit and supported toolchain pairing](https://learn.microsoft.com/en-us/windows-hardware/drivers/download-the-wdk).
- **[S19]** Microsoft: [Driver signing options](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings).
- **[S20]** Microsoft: [Driver code signing requirements](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs).
- **[S21]** Microsoft: [Loading test-signed code](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/the-testsigning-boot-configuration-option).
- **[S22]** Microsoft: [Driver compatibility with Memory Integrity/HVCI](https://learn.microsoft.com/en-us/windows-hardware/test/hlk/testref/driver-compatibility-with-device-guard).
- **[S23]** Blizzard: [Explore WoW: Forever with a gamepad](https://news.blizzard.com/en-us/article/24316974/explore-wow-forever-with-a-gamepad).
- **[S24]** Blizzard: [Policy update for input broadcasting software](https://news.blizzard.com/en-gb/article/23558957/policy-update-for-input-broadcasting-software).
