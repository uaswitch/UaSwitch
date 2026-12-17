// Regression tests for startup refresh. The production method is called with a fake HKCU Run store.
// No real registry, Startup folder, or %APPDATA% is accessed by this harness.
using Microsoft.Win32;
using UaSwitch;

internal sealed class FakeRunStore : Settings.IRunStore
{
    public Settings.RawRunValue Raw = new();
    public readonly HashSet<string> ExistingFiles = new(StringComparer.OrdinalIgnoreCase);
    public int Reads, Writes;
    public bool ThrowOnRead, ThrowOnWrite;
    public string? WrittenExe;

    public Settings.RawRunValue Read()
    {
        Reads++;
        if (ThrowOnRead) throw new UnauthorizedAccessException("fake registry read denied");
        return Raw;
    }

    public void Write(string exe)
    {
        Writes++;
        if (ThrowOnWrite) throw new UnauthorizedAccessException("fake registry write denied");
        WrittenExe = exe;
        Raw = new Settings.RawRunValue { Exists = true, Kind = RegistryValueKind.String, Value = "\"" + exe + "\"" };
    }

    public void Set(RegistryValueKind kind, object? value) =>
        Raw = new Settings.RawRunValue { Exists = true, Kind = kind, Value = value };
}

internal static class Tests
{
    private const string Self = @"C:\Apps\UaSwitch\UaSwitch.exe";
    private const string Portable = @"D:\Portable\UaSwitch.exe";
    private static readonly List<string> LogLines = new();
    private static int passed, failed;

    private static FakeRunStore Fresh()
    {
        var run = new FakeRunStore();
        run.ExistingFiles.Add(Self);
        Settings.RunStore = run;
        Settings.CurrentExe = () => Self;
        Settings.RunDriveReady = _ => true;
        Settings.RunTargetAttributes = path =>
        {
            if (run.ExistingFiles.Contains(path)) return FileAttributes.Normal;
            throw new FileNotFoundException("fake file missing", path);
        };
        Settings.RunTargetVersion = path => path == Self ? ("UaSwitch", "2.0.0.0") : ("Other", "1.0.0.0");
        LogLines.Clear();
        Log.Sink = line => LogLines.Add(line);
        return run;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("assertion failed: " + message);
    }

    private static void Run(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + " :: " + e.Message); }
    }

    private static void Main()
    {
        var tests = new (string, Action)[]
        {
            ("current EXE: refresh is a no-op", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Self + "\"");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "current path not rewritten");
            }),
            ("other existing EXE: portable Run is not claimed by installed copy", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RefreshAutostart();
                Check(run.Writes == 0 && (string)run.Raw.Value! == "\"" + Portable + "\"", "existing portable path preserved");
            }),
            ("older UaSwitch EXE: Run is updated to current version", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetVersion = path => path == Self ? ("UaSwitch", "2.0.0.0") : ("UaSwitch", "1.9.9.9");
                Settings.RefreshAutostart();
                Check(run.Writes == 1 && run.WrittenExe == Self, "older UaSwitch replaced");
            }),
            ("same UaSwitch version: existing Run is preserved", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetVersion = _ => ("UaSwitch", "2.0.0.0");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "same version preserved");
            }),
            ("newer UaSwitch version: existing Run is preserved", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetVersion = path => path == Self ? ("UaSwitch", "2.0.0.0") : ("UaSwitch", "2.0.0.1");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "newer version preserved");
            }),
            ("unknown version: existing Run is preserved", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetVersion = _ => ("UaSwitch", "not-a-version");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "unparseable version preserved");
            }),
            ("third-party EXE: existing Run is preserved", () =>
            {
                var run = Fresh(); run.ExistingFiles.Add(Portable); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetVersion = path => path == Self ? ("UaSwitch", "2.0.0.0") : ("OtherApp", "1.0.0.0");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "third-party path preserved");
            }),
            ("temporary current EXE: Run is never set to temp path", () =>
            {
                var run = Fresh();
                string tempExe = Path.Combine(Path.GetTempPath(), "UaSwitch.exe");
                Settings.CurrentExe = () => tempExe;
                Settings.RunTargetVersion = _ => ("UaSwitch", "2.0.0.0");
                run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "temporary executable not written");
            }),
            ("missing old EXE: Run is refreshed to current EXE", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RefreshAutostart();
                Check(run.Writes == 1 && run.WrittenExe == Self, "current EXE written once");
                Check((string)run.Raw.Value! == "\"" + Self + "\"", "quoted Run value");
            }),
            ("missing and non-string Run values are preserved", () =>
            {
                var run = Fresh(); Settings.RefreshAutostart();
                Check(!run.Raw.Exists && run.Writes == 0, "missing value untouched");
                run.Set(RegistryValueKind.DWord, 7); Settings.RefreshAutostart();
                Check(run.Raw.Kind == RegistryValueKind.DWord && run.Writes == 0, "non-string value untouched");
            }),
            ("invalid, relative, malformed and argument-bearing values are preserved", () =>
            {
                var run = Fresh();
                foreach (string value in new[] { "", "UaSwitch.exe", "C:\\bad path\\UaSwitch.exe", "\"" + Portable,
                    "\"" + Portable + "\" --profile custom", Portable + " --profile custom" })
                {
                    run.Set(RegistryValueKind.String, value); Settings.RefreshAutostart();
                    Check((string)run.Raw.Value! == value && run.Writes == 0, "preserved: " + value);
                }
            }),
            ("read error does not write and is logged", () =>
            {
                var run = Fresh(); run.ThrowOnRead = true; Settings.RefreshAutostart();
                Check(run.Writes == 0 && LogLines.Any(x => x.Contains("Оновлення автозапуску")), "read failure contained");
            }),
            ("access denied while checking old file is not treated as missing", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunTargetAttributes = _ => throw new UnauthorizedAccessException("fake access denied");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "uncertain file state preserved");
            }),
            ("unavailable drive is not treated as a moved file", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RunDriveReady = _ => false; Settings.RefreshAutostart();
                Check(run.Writes == 0, "unready drive preserved");
            }),
            ("unavailable UNC target is preserved", () =>
            {
                const string network = @"\\server\share\UaSwitch.exe";
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + network + "\"");
                Settings.RefreshAutostart();
                Check(run.Writes == 0, "network path is not claimed while unreachable");
            }),
            ("write error is contained and logged", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Portable + "\""); run.ThrowOnWrite = true;
                Settings.RefreshAutostart();
                Check(run.Writes == 1 && (string)run.Raw.Value! == "\"" + Portable + "\"", "failed write leaves value unchanged");
                Check(LogLines.Any(x => x.Contains("Оновлення автозапуску")), "write failure logged");
            }),
            ("repeated refresh writes only once", () =>
            {
                var run = Fresh(); run.Set(RegistryValueKind.String, "\"" + Portable + "\"");
                Settings.RefreshAutostart(); Settings.RefreshAutostart();
                Check(run.Writes == 1, "idempotent after repair");
            }),
        };

        foreach (var (name, test) in tests) Run(name, test);
        Console.WriteLine($"TOTAL {tests.Length}  PASSED {passed}  FAILED {failed}");
        Log.Sink = null;
        if (failed != 0) Environment.ExitCode = 1;
    }
}
