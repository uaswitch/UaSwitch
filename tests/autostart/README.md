# Autostart regression tests

The focused regression tests compile the real application sources in the same assembly as the harness. They call `Settings.RefreshAutostart` directly and replace the Run store, executable path, file attributes, drive readiness, and log sink with fakes.

The tests do not access the real HKCU Run key, the Startup folder, or %APPDATA%. The Windows-looking paths inside the cases are synthetic test values. Scenarios cover current/other/missing targets, older/equal/newer and unknown UaSwitch versions, third-party executables, temporary launches, moved portable files, malformed and argument-bearing values, unavailable drives and UNC paths, access/write failures, and repeated refresh. Legacy Startup shortcut migration remains the upstream implementation and is not covered by this focused harness.

## Windows

Run from the repository root in PowerShell:

    .\tests\autostart\run.ps1

Requires the .NET SDK (Roslyn) and .NET Framework 4.8 reference assemblies. Set NET48_REFS if the reference assemblies are installed in a non-default directory.

## Ubuntu with the existing CI toolchain

After installing the .NET SDK and mono-devel as in .github/workflows/build.yml:

    bash tests/autostart/run.sh

The script uses /usr/lib/mono/4.8-api by default. Set REFS or NET48_REFS to override it. The executable is built in a unique temporary directory and run with Mono.
