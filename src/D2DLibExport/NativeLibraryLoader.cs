using System.Reflection;
using System.Runtime.InteropServices;

namespace unvell.D2DLib;

/// <summary>
/// Makes the P/Invokes in <see cref="D2D"/> bind to the native d2dlib.dll that matches the running process.
/// </summary>
/// <remarks>
/// The x86 and x64 builds of the native library share one file name. The NuGet package carries both, as
/// runtimes/win-x86/native/d2dlib.dll and runtimes/win-x64/native/d2dlib.dll, and the managed assemblies are
/// AnyCPU, so one application build can run as a 32-bit or a 64-bit process. When that folder layout is found
/// next to this assembly (or the application base), the copy for the current architecture is used; otherwise
/// the normal search applies (deps.json, the application directory, PATH), which covers applications built
/// for x86 or x64 with d2dlib.dll next to the executable.
/// <list type="bullet">
/// <item>.NET: a DllImport resolver for this assembly. deps.json usually points at the same file already;
/// the resolver also covers hosts that don't read the application's deps.json, and project references.</item>
/// <item>.NET Framework: there is no resolver, so the matching DLL is loaded up front by full path; the
/// P/Invokes, which ask for "d2dlib.dll" by name, then bind to that already-loaded module. The package's
/// build/ and buildTransitive/ .targets copy both architectures to the output in the same layout.
/// The runtime tries the file next to the declaring assembly before the loaded module, so that file is
/// taken first when it fits the process (an SDK-style x86 / x64 project also gets a copy there);
/// otherwise the process would hold two copies of the library.</item>
/// </list>
/// </remarks>
internal static class NativeLibraryLoader
{
	internal const string DllName = "d2dlib.dll";

	/// <summary>Called once, from the static constructor of <see cref="D2D"/>.</summary>
	internal static void Initialize()
	{
#if NET
		try
		{
			NativeLibrary.SetDllImportResolver(typeof(NativeLibraryLoader).Assembly, Resolve);
		}
		catch (InvalidOperationException)
		{
			// The application installed its own resolver for this assembly; leave the choice to it.
		}
#else
		// A DLL built for the other architecture fails to load (ERROR_BAD_EXE_FORMAT) and is skipped.
		foreach (string path in CandidatePaths())
		{
			if (File.Exists(path) && LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH) != IntPtr.Zero)
				return;
		}
#endif
	}

#if NET
	static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
	{
		if (string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase))
		{
			foreach (string path in CandidatePaths())
			{
				if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle))
					return handle;
			}
		}

		return IntPtr.Zero; // default probing
	}

	static string? RuntimeIdentifier => RuntimeInformation.ProcessArchitecture switch
	{
		Architecture.X86 => "win-x86",
		Architecture.X64 => "win-x64",
		Architecture.Arm64 => "win-arm64",
		_ => null,
	};
#else
	static string? RuntimeIdentifier => Environment.Is64BitProcess ? "win-x64" : "win-x86";

	const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	static extern IntPtr LoadLibraryEx(string lpLibFileName, IntPtr hFile, uint dwFlags);
#endif

	/// <summary>runtimes/&lt;rid&gt;/native/d2dlib.dll under this assembly's directory and the application base
	/// (on .NET Framework, d2dlib.dll next to this assembly before those).</summary>
	static IEnumerable<string> CandidatePaths()
	{
		string? rid = RuntimeIdentifier;
		if (rid == null) yield break;

		string? assemblyDir = null;
		try
		{
			string location = typeof(NativeLibraryLoader).Assembly.Location; // empty in a single-file app
			if (!string.IsNullOrEmpty(location)) assemblyDir = Path.GetDirectoryName(location);
		}
		catch (NotSupportedException)
		{
			// dynamic or in-memory assembly
		}

#if !NET
		if (assemblyDir is { Length: > 0 })
			yield return Path.Combine(assemblyDir, DllName);
#endif

		// Usually the same folder; they differ for shadow-copied assemblies and plug-ins loaded from elsewhere.
		foreach (string? dir in new[] { assemblyDir, AppDomain.CurrentDomain.BaseDirectory })
		{
			if (dir is { Length: > 0 })
				yield return Path.Combine(dir, "runtimes", rid, "native", DllName);
		}
	}
}
