# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Repository overview

`d2dlib` is a .NET library that wraps Direct2D for hardware-accelerated, immediate-mode 2D rendering on Windows. It is split across a native C++ DLL and several .NET projects that consume it via P/Invoke.

The exposed programming model mirrors Windows Forms `Graphics`: subclass `D2DForm` / `D2DControl`, override `OnRender(D2DGraphics g)` (NOT `OnPaint`), and draw with `g`.

- GitHub: `unvell/d2dlib` (transferred from `jingwood/d2dlib` on 2026-12-03; old URLs redirect). Local path: `F:\Projects\unvell\d2dlib`.
- Default branch is `master` (last release v1.5.0). v2 (Direct2D 1.1) work happens on the `v2.0` branch and is merged into `master` at release.
- NuGet: v2 ships a single `unvell.D2DLib` (AnyCPU assemblies + the native DLL for x86 and x64). 1.x had `unvell.D2DLib` (x86) and `unvell.D2DLib-x64`; the `-x64` package ends with 1.x.

## Building

The solution is `src/D2DLib.sln`. There are only two solution platforms, `x86` and `x64`: the native DLL is architecture-specific, and Examples / SmokeTest run as that architecture. The managed libraries (`D2DLibExport`, `D2DWinForm`) are always built AnyCPU (`PlatformTarget` in their `.csproj`), whatever the platform.

```shell
# Build the whole solution (run from src/)
msbuild D2DLib.sln /p:Configuration=Release /p:Platform=x64
msbuild D2DLib.sln /p:Configuration=Debug   /p:Platform=x86
```

No `/p:PlatformToolset` is needed: `D2DLib.vcxproj` names v143 (Visual Studio 2022) and switches to v145 when built by Visual Studio 2026 (`VisualStudioVersion` >= 18). A `/p:PlatformToolset=...` on the command line still overrides it.

The native `d2dlib` C++ project must build first; the .NET projects depend on it and copy the resulting DLL into their output via [src/NativeLibraries.props](src/NativeLibraries.props). The native DLL is **`d2dlib.dll` for every configuration and architecture** (since v2; 1.x had `d2dlib32[d].dll` / `d2dlib64[d].dll`); the output folder tells them apart: `src/d2dlib/<Configuration>/Win32/d2dlib.dll` and `src/d2dlib/<Configuration>/x64/d2dlib.dll`. Every `[DllImport]` in [src/D2DLibExport/D2DLib.cs](src/D2DLibExport/D2DLib.cs) uses the one `DLL_NAME` — no `#if` per architecture.

Which copy gets loaded: built as x86 / x64, `d2dlib.dll` sits next to the assemblies. Built AnyCPU (and in the NuGet package) both sit under `runtimes/win-x86/native/` and `runtimes/win-x64/native/`, and [NativeLibraryLoader](src/D2DLibExport/NativeLibraryLoader.cs) (run from the static constructor of `D2D`) picks the one for the process: a `DllImport` resolver on .NET, a preload by full path on .NET Framework (whose P/Invokes then bind to the loaded module). For .NET Framework consumers the package's `build/` + `buildTransitive/` [unvell.D2DLib.targets](package/unvell.D2DLib.targets) copies both to the output in that layout (`runtimes/` is not resolved there by itself; this also covers `packages.config`).

Packing needs both native builds: `pwsh ./pack.ps1 [-Version 2.0.0-preview.1]` (repo root) builds `D2DLib.vcxproj` for Win32 and x64 (finds MSBuild with vswhere) and runs `dotnet pack` on `D2DWinForm` into `artifacts/`. `D2DWinForm.csproj` fails the pack when either native DLL is missing.

CI: [.github/workflows/CI.yaml](.github/workflows/CI.yaml) — one `windows-latest` job on every push, PR and `v*` tag: `pack.ps1` (both native builds + pack), the smoke test against that nupkg (`-NoWindow`, all platforms; it installs the x86 .NET runtime for the 32-bit runs), an Examples build for x64/x86, and the nupkg/snupkg uploaded as an artifact. Tag builds must be `v<Version>` and pack exactly `<Version>`; other builds pack `<Version>.ci.<run number>`. Nothing is pushed to nuget.org — that stays manual, from the artifact of a tag build. There is no unit-test framework; the smoke test below is the automated check.

## Architecture

Three layers, each in its own project:

1. **`src/d2dlib/`** — Native C++ wrapper (`D2DLib.vcxproj`, output `d2dlib.dll`).
   Wraps Direct2D 1.1 / DirectWrite / WIC into a flat C ABI (`extern "C"`, `__cdecl`) so it can be P/Invoked from .NET. Central type is `D2DContext` in [src/d2dlib/Context.h](src/d2dlib/Context.h), which holds the `ID2D1Factory1`, the D3D11/DXGI device chain, the swap chain, the `ID2D1DeviceContext` (for the effects pipeline), the active `ID2D1RenderTarget`, the matrix stack, and VSync state. The same `D2DContext` is used for both HWND-backed contexts and off-screen `BitmapRenderTarget` contexts — the `isBitmapRenderTarget` flag and the `renderTarget` vs `deviceContext` split exist so the same drawing primitives work for both.
   Files are organized by Direct2D concept: `Context`, `Brush`, `Bitmap`, `Geometry`, `Pen`, `Text`, `Transform`, `Effect`, `Style`, `Simple` (one-off draw helpers).
   `TextLayout` holds the device-independent DirectWrite API (formats/layouts on the process-wide shared factory, usable without a context). Color-taking draw calls go through `GetSolidBrush` (one cached brush per context) — don't create a brush per call. `CreateContextEx` adds flags (blt-model `GDI_COMPATIBLE`, `OPAQUE`, `VSYNC`, `FORCE_WARP`) and device sharing; `CreateWicBitmapContext` renders off-screen with pixel read-back.

2. **`src/D2DLibExport/`** — Managed wrapper (`d2dlibexport.dll`, namespace `unvell.D2DLib`, targets `net10.0;net462`; v1.5 and earlier targeted `net462;netstandard2.0`).
   [D2DLib.cs](src/D2DLibExport/D2DLib.cs) is the `internal static class D2D` containing every `[DllImport]` into the native DLL. Everything else in this project (`D2DDevice`, `D2DGraphics`, `D2DBitmap`, `D2DBrush`, `D2DPen`, `D2DGeometry` and subclasses, `D2DEffect`, `D2DLayer`, …) is an object-oriented facade over those P/Invokes. `D2DStructs.cs` defines the blittable structs (e.g. `D2DRect`, `D2DPoint`, `D2DColor`, `D2DEllipse`) that cross the boundary — keep them blittable and matching the C++ side. `D2DObject` is the common base for handle-owning wrappers; new wrapper types should inherit from it for consistent disposal.

3. **`src/D2DWinForm/`** — Windows Forms integration (`d2dwinform.dll`, namespace `unvell.D2DLib.WinForm`, targets `net10.0-windows;net462`). This is the project that produces the NuGet package (package metadata lives in its `.csproj`).
   Provides `D2DControl` and `D2DForm` (in [D2DControl.cs](src/D2DWinForm/D2DControl.cs) / [D2DWinForm.cs](src/D2DWinForm/D2DWinForm.cs)). They lazily create a `D2DDevice` from `this.Handle`, set `DoubleBuffered = false`, and route paints into a `D2DGraphics` passed to a virtual `OnRender`. `FpsCounter` powers the optional `ShowFPS` overlay.

All managed projects are SDK-style; there are no separate "Core" variant projects any more.

### Examples and tests

- [src/Examples/](src/Examples/) — WinForms demo gallery (referenced by `D2DLib.sln`). `MenuForm` / `DemoSelectionForm` launch individual demos under `src/Examples/Demos/`. This is the primary place to look for "how do I use feature X" answers and also serves as the manual smoke-test surface.
- [src/Examples/](src/Examples/) targets `net10.0-windows`. Its `.csproj` still has leftover `PropertyGroup`s conditioned on `net462` / `netcoreapp3.1` / `net8.0-windows`; they are inert.
- [src/SmokeTest/](src/SmokeTest/) — console smoke test of the interop on every shipped target. `pwsh src/SmokeTest/run.ps1` builds and runs it for x64/x86/AnyCPU × net462/net10.0-windows; AnyCPU on .NET also runs as a 32-bit process through the x86 dotnet host (each run exits with its number of failed checks and `run.ps1` with 1 on any failure; needs the native DLL built first — both architectures for AnyCPU). It checks off-screen drawing pixel by pixel via `CopyPixels`, that exactly one `d2dlib.dll` of the process's architecture is loaded, transforms, geometry hit tests, text layout and a `D2DForm` with an effect. `-NoWindow` skips the window part (headless CI); `-PackageVersion <v> -PackageSource <dir>` tests a packed nupkg (e.g. from `pack.ps1`) instead of the projects. Run it after changing P/Invoke signatures, structs, target frameworks or packaging, and add a check when adding native API.
- `src/WindowsFormsApp1/` may exist on disk but is untracked and not in `D2DLib.sln` — ignore it.

## Conventions

- The `Directory.Build.props` adds many global `using`s and type aliases (`UINT`, `HWND`, `HANDLE`, `HRESULT`, `BOOL`, `FLOAT`, plus `using System.Numerics`). Don't redeclare them in individual files.
- Nullable reference types are enabled project-wide (Examples opts out); `LangVersion` is `latest`.
- The library also builds for .NET Framework 4.6.2, so managed code in `D2DLibExport` / `D2DWinForm` must stay within the net462 BCL: no `Span<T>`, `ValueTuple`, `Math.Clamp`, `MathF`, `HashCode`, `ArgumentNullException.ThrowIfNull`, `init`/`record`, etc. Nullable attributes (`[NotNull]` …) come from the source-only `Nullable` package on .NET Framework; `Vector2` / `Matrix3x2` are in-box (`System.Numerics.dll`). `System.Drawing.Common` is referenced only for `net10.0` — net462 uses the framework's `System.Drawing`.
- Assemblies are public-signed with [src/d2dlib.snk](src/d2dlib.snk) — don't disable signing.
- Package version is set centrally via `<Version>` in `Directory.Build.props` (`2.0.0-preview.N` during the preview). To release, set it, then push the tag `v<Version>`.
- Matching the existing C++/C# pairs is important: a new native function needs (a) the C++ implementation in the right `d2dlib/*.cpp`, (b) an `extern "C"` export, (c) a `[DllImport]` in `D2DLibExport/D2DLib.cs`, and (d) a method on the appropriate managed wrapper class.
- Off-screen rendering uses `Device.CreateBitmapGraphics(...)`, which produces another `D2DGraphics` whose work must be bracketed by `BeginRender()` / `EndRender()` before its bitmap can be drawn back to the screen.
- Transforms are stack-based: pair every `PushTransform()` with a `PopTransform()`.
