# Third-party components

- **HIDMaestro 2.4.1**, pinned commit `7a37ededb72673d605317ffc554be0424e3412a4`: <https://github.com/hifihedgehog/HIDMaestro>. The release license file contains MIT terms. The unmodified release includes additional notices for bundled components; preserve `.deps\provider\LICENSE` and `.deps\provider\THIRD-PARTY-NOTICES.txt` alongside distributed binaries. The full payload is embedded in the SDK; GhostPad explicitly selects UMDF2, not USB/IP.
- **Microsoft Windows App SDK 1.8.260921001** and its runtime components: <https://github.com/microsoft/WindowsAppSDK>. Preserve package/runtime notices in published application output.
- **Microsoft.Extensions.Hosting.WindowsServices 10.0.15**: <https://github.com/dotnet/runtime>.
- Test-only dependencies: Microsoft.NET.Test.Sdk, xUnit, and xUnit Visual Studio runner. These are not included in application distribution.

Review original dependency/package licenses and redistribution obligations before any public release. This document identifies components; it does not replace their license texts.
