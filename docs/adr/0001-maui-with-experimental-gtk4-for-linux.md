# MAUI on Windows, experimental GTK4 backend on Linux

The bar must run on Windows and Linux, and we chose to build it with .NET MAUI. MAUI has no supported Linux target, so the Linux build uses Microsoft's experimental `Microsoft.Maui.Platforms.Linux.Gtk4` backend from `dotnet/maui-labs`. It is a prerelease package outside the MAUI support policy, with no compatibility or security-fix commitment. The Windows build uses the regular MAUI workload.

## Considered Options

- **Avalonia on both platforms**: Linux is a supported target, but this means leaving MAUI. Rejected, because MAUI is a requirement.
- **MAUI on Windows only, Linux later**: no dependency on preview packages, but no Linux build. Rejected, because Linux is needed now.

## Consequences

- The GTK4 backend has no `-linux` target framework. It needs its own Linux head project that references the shared UI. Because of this, the domain logic, the Deriv feed and the view models live in projects with no platform dependency.
- If the GTK4 backend is dropped or breaks, only the Linux head project needs to be replaced. Avalonia is the fallback.
- Docking the bar to the screen edge (reserving screen space and keeping it on top) is not part of MAUI on either platform. Each head project implements it with native code.
