using System.Runtime.InteropServices;

// Security hardening (C-03): prevent DLL search-order hijacking inside elevated AdminBroker.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
