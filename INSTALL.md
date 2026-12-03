# Installation Notice

Install the `unvell.D2DLib` package. It works for applications that target `x86`, `x64` or `Any CPU`
(with or without "Prefer 32-bit"), on .NET and on .NET Framework 4.6.2 or later: the package carries the
native `d2dlib.dll` for both architectures and the one that matches the process is loaded at run time.

Upgrading from 1.x: replace `unvell.D2DLib-x64` with `unvell.D2DLib`. The x86/x64-only platform target
and the "Prefer 32-bit" setting that 1.x needed are no longer required.

# Getting Started

- Make your windows form or control inherited from `D2DForm` or `D2DControl` class.
- Override `OnRender` method to draw anything on the form or control (Do not override `OnPaint` method)

Learn more at [GitHub](https://github.com/unvell/d2dlib)
