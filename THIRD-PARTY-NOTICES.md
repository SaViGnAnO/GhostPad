# Third-party components

- **HIDMaestro 2.4.1**, pinned commit `7a37ededb72673d605317ffc554be0424e3412a4`: <https://github.com/hifihedgehog/HIDMaestro>. The release license file contains MIT terms. The unmodified release includes additional notices for bundled components; preserve `.deps\provider\LICENSE` and `.deps\provider\THIRD-PARTY-NOTICES.txt` alongside distributed binaries. The full payload is embedded in the SDK; GhostPad explicitly selects UMDF2, not USB/IP.
- **Microsoft Windows App SDK 1.8.260921001** and its runtime components: <https://github.com/microsoft/WindowsAppSDK>. Preserve package/runtime notices in published application output.
- **Microsoft.Extensions.Hosting.WindowsServices 10.0.15**: <https://github.com/dotnet/runtime>.
- **H.NotifyIcon.WinUI 2.4.1** and its H.NotifyIcon dependencies (MIT): <https://github.com/HavenDV/H.NotifyIcon>. Provides the Windows system tray icon and context menu.
- Test-only dependencies: Microsoft.NET.Test.Sdk, xUnit, and xUnit Visual Studio runner. These are not included in application distribution.

Review original dependency/package licenses and redistribution obligations before any public release. This document identifies components; it does not replace their license texts.

## H.NotifyIcon license

MIT License

Copyright (c) 2020 havendv

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
