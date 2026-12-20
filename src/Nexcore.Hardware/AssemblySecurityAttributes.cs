using System.Runtime.InteropServices;

// Security hardening (C-03): prevent DLL search-order hijacking for all native Win32 P/Invokes.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
