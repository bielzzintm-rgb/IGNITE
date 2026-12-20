using System.Runtime.InteropServices;

// Security hardening (C-03): prevent DLL search-order hijacking in Desktop host (psapi, shell32, user32).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
