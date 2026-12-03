using System.Windows.Forms;
using unvell.D2DLib;
using unvell.D2DLib.WinForm;

namespace unvell.D2DLib.SmokeTest;

/// <summary>
/// Exercises the native interop on the running framework and architecture: off-screen drawing read
/// back pixel by pixel, which native DLL was loaded, transforms, geometry hit tests, text layout and a
/// D2DForm with an effect.
/// Exit code = number of failed checks. Pass --no-window to skip the window test (headless CI).
/// </summary>
static class Program
{
	static int failures;

	static void Check(string name, bool ok, string detail = "")
	{
		Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {name} {detail}");
		if (!ok) failures++;
	}

	[STAThread]
	static int Main(string[] args)
	{
#if NETFRAMEWORK
		string runtime = ".NET Framework " + Environment.Version;
#else
		string runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
#endif
		Console.WriteLine($"== {runtime} {(Environment.Is64BitProcess ? "x64" : "x86")}");
		Console.WriteLine($"   {typeof(D2DDevice).Assembly.Location}");

		Run("offscreen", Offscreen);
		Run("native", Native);
		Run("geometry", Geometry);
		Run("text", Text);
		if (!args.Contains("--no-window")) Run("window", Window);

		Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
		return failures;
	}

	static void Run(string name, Action test)
	{
		Console.WriteLine($"-- {name}");
		try { test(); }
		catch (Exception ex) { Check("threw", false, ex.ToString()); }
	}

	struct Pixel
	{
		public byte B, G, R, A;
		public override string ToString() => $"(r={R} g={G} b={B} a={A})";
	}

	static Pixel PixelAt(byte[] bgra, int width, int x, int y)
	{
		int i = (y * width + x) * 4;
		return new Pixel { B = bgra[i], G = bgra[i + 1], R = bgra[i + 2], A = bgra[i + 3] };
	}

	static bool Is(Pixel p, int r, int g, int b) =>
		Math.Abs(p.R - r) <= 4 && Math.Abs(p.G - g) <= 4 && Math.Abs(p.B - b) <= 4 && p.A == 255;

	static void Offscreen()
	{
		const int W = 200, H = 100;
		using var device = D2DDevice.CreateOffscreen(W, H);
		var g = new D2DGraphics(device);
		g.BeginRender(D2DColor.White);
		g.FillRectangle(10, 10, 40, 40, D2DColor.Red);
		g.FillEllipse(new D2DPoint(100, 30), 15, D2DColor.Blue);                       // D2DPoint inside a struct
		g.DrawLine(new D2DPoint(150, 10), new D2DPoint(150, 90), new D2DColor(1, 0, 1, 0), 6); // D2DPoint by value
		g.PushTransform();
		g.SetTransform(Matrix3x2.CreateTranslation(170, 60));
		var matrix = g.GetTransform();
		g.FillRectangle(0, 0, 20, 20, D2DColor.Black);
		g.PopTransform();
		using var format = D2DTextFormat.Create("Segoe UI", 24);
		using var layout = D2DTextLayout.Create("Hello", format, 200, 100);
		g.DrawText(layout, new D2DPoint(10, 60), D2DColor.Black);
		g.EndRender();

		var pixels = new byte[W * H * 4];
		int hr = device.CopyPixels(pixels, W * 4);
		Check("CopyPixels", hr >= 0, $"hr=0x{hr:X8}");
		Check("GetTransform round trip", matrix.M31 == 170 && matrix.M32 == 60, matrix.ToString());

		var p = PixelAt(pixels, W, 5, 5); Check("background", Is(p, 255, 255, 255), p.ToString());
		p = PixelAt(pixels, W, 30, 30); Check("FillRectangle", Is(p, 255, 0, 0), p.ToString());
		p = PixelAt(pixels, W, 100, 30); Check("FillEllipse", Is(p, 0, 0, 255), p.ToString());
		p = PixelAt(pixels, W, 150, 50); Check("DrawLine", Is(p, 0, 255, 0), p.ToString());
		p = PixelAt(pixels, W, 180, 70); Check("transformed FillRectangle", Is(p, 0, 0, 0), p.ToString());

		int dark = 0;
		for (int y = 60; y < H; y++)
			for (int x = 10; x < 140; x++)
				if (PixelAt(pixels, W, x, y).R < 128) dark++;
		Check("DrawText (layout)", dark > 50, $"dark pixels={dark}");
	}

	// Which d2dlib.dll the P/Invokes bound to. x86 and x64 share the name, so in an AnyCPU build the
	// wrong one is easy to pick up; it has to be a single module built for this process's architecture.
	static void Native()
	{
		var modules = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
			.Where(m => string.Equals(m.ModuleName, "d2dlib.dll", StringComparison.OrdinalIgnoreCase))
			.ToList();
		foreach (var m in modules) Console.WriteLine($"   {m.FileName} ({MachineOf(m.FileName)})");

		string expected = Environment.Is64BitProcess ? "x64" : "x86";
		Check("d2dlib.dll loaded once", modules.Count == 1, $"count={modules.Count}");
		Check($"d2dlib.dll is {expected}", modules.Count > 0 && modules.All(m => MachineOf(m.FileName) == expected));
	}

	static string MachineOf(string path)
	{
		using var reader = new BinaryReader(File.OpenRead(path));
		reader.BaseStream.Position = 0x3C;                   // e_lfanew
		reader.BaseStream.Position = reader.ReadInt32() + 4; // skip "PE\0\0" to IMAGE_FILE_HEADER.Machine
		return reader.ReadUInt16() switch { 0x14C => "x86", 0x8664 => "x64", 0xAA64 => "arm64", var m => $"0x{m:X}" };
	}

	static void Geometry()
	{
		using var device = D2DDevice.CreateOffscreen(16, 16);
		using var path = device.CreatePathGeometry();
		path.SetStartPoint(new D2DPoint(10, 10));
		path.AddLines(new[] { new D2DPoint(90, 10), new D2DPoint(90, 90), new D2DPoint(10, 90) });
		path.ClosePath();

		// The native side returns a C++ bool; these also catch a garbage high byte in the return register.
		Check("FillContainsPoint inside", path.FillContainsPoint(new D2DPoint(50, 50)));
		Check("FillContainsPoint outside", !path.FillContainsPoint(new D2DPoint(150, 50)));
		Check("StrokeContainsPoint on edge", path.StrokeContainsPoint(new D2DPoint(10, 50), 4));
		Check("StrokeContainsPoint off edge", !path.StrokeContainsPoint(new D2DPoint(50, 50), 4));

		var bounds = path.GetBounds();
		Check("GetBounds", bounds.left == 10 && bounds.top == 10 && bounds.right == 90 && bounds.bottom == 90,
			$"{bounds.left},{bounds.top},{bounds.right},{bounds.bottom}");
	}

	static void Text()
	{
		using var format = D2DTextFormat.Create("Segoe UI", 20, D2DFontWeight.Bold);
		using var layout = D2DTextLayout.Create("Hello, world", format, 1000, 1000);
		var metrics = layout.Metrics;
		Check("layout metrics",
			metrics.Width > 50 && metrics.Width < 300 && metrics.Height > 15 && metrics.Height < 60 && metrics.LineCount == 1,
			$"w={metrics.Width} h={metrics.Height} lines={metrics.LineCount}");

		layout.SetMaxSize(60, 1000);
		Check("wraps after SetMaxSize", layout.Metrics.LineCount >= 2, $"lines={layout.Metrics.LineCount}");

		Check("HasCharacters (installed family)", D2DFonts.HasCharacters("Segoe UI", "Abc") == true);
		Check("HasCharacters (unknown family)", D2DFonts.HasCharacters("No Such Font Family 123", "A") == null);
	}

	static void Window()
	{
		using var form = new SmokeForm();
		Application.Run(form);
		Check("frames rendered", form.Frames >= 5, $"frames={form.Frames}");
		Check("no exception while rendering", form.Error == null, form.Error?.ToString() ?? "");
		// Known issue: D2DForm's AnimationDraw loop keeps the message queue busy, so WM_TIMER never
		// arrives and UI-thread WinForms Timers stop. Informational until that is fixed.
		Console.WriteLine($"  INFO WinForms Timer ticked during AnimationDraw: {form.TimerTicked}");
	}
}

/// <summary>Renders for about two seconds (shapes, a Gaussian blur of an off-screen bitmap, a text
/// layout) and closes itself. It closes from OnRender, not from a Timer: AnimationDraw starves WM_TIMER.</summary>
sealed class SmokeForm : D2DForm
{
	public int Frames { get; private set; }
	public Exception? Error { get; private set; }
	public bool TimerTicked { get; private set; }

	readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
	readonly System.Windows.Forms.Timer probe = new() { Interval = 100 };
	bool closing;

	D2DBitmapGraphics? source;
	D2DGaussianBlurEffect? blur;
	D2DTextFormat? format;
	D2DTextLayout? layout;

	public SmokeForm()
	{
		Text = "d2dlib smoke test";
		ClientSize = new System.Drawing.Size(400, 300);
		AnimationDraw = true;
		probe.Tick += (s, e) => TimerTicked = true;
	}

	protected override void OnLoad(EventArgs e)
	{
		base.OnLoad(e);
		try
		{
			source = Device.CreateBitmapGraphics(100, 100);
			if (source == null) throw new InvalidOperationException("CreateBitmapGraphics returned null");
			source.BeginRender(D2DColor.Transparent);
			source.FillEllipse(new D2DPoint(50, 50), 30, D2DColor.Yellow);
			source.EndRender();

			var bitmap = source.GetBitmap();
			if (bitmap == null) throw new InvalidOperationException("GetBitmap returned null");
			blur = Device.CreateGaussianBlurEffect();
			blur.StandardDeviation = 6;
			blur.SetInput(0, bitmap);

			format = D2DTextFormat.Create("Segoe UI", 18);
			layout = D2DTextLayout.Create("d2dlib smoke test", format, 380, 40);
		}
		catch (Exception ex) { Error = ex; }
		probe.Start();
	}

	protected override void OnRender(D2DGraphics g)
	{
		try
		{
			g.Clear(D2DColor.DarkSlateGray);
			g.FillRectangle(20, 20, 80, 60, D2DColor.Orange);
			g.DrawLine(new D2DPoint(0, 0), new D2DPoint(400, 300), D2DColor.White, 2);
			if (blur != null) g.DrawEffect(blur, new D2DPoint(200, 100));
			if (layout != null) g.DrawText(layout, new D2DPoint(10, 250), D2DColor.White);
			Frames++;
		}
		catch (Exception ex) { Error ??= ex; }

		if (!closing && clock.ElapsedMilliseconds > 2000)
		{
			closing = true;
			BeginInvoke(new Action(Close));
		}
	}

	// Device resources go before the device: D2DForm destroys its device on WM_DESTROY, which comes
	// after FormClosed but before Dispose — releasing an effect or bitmap from Dispose(bool) crashes.
	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		base.OnFormClosed(e);
		probe.Dispose();
		blur?.Dispose();
		layout?.Dispose();
		format?.Dispose();
		source?.Dispose();
	}
}
