using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Security hardening (C-03): prevent DLL search-order hijacking (wintrust, powrprof, crypt32, setupapi, cfgmgr32).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: InternalsVisibleTo("Nexcore.Tests.Security")]
[assembly: InternalsVisibleTo("Nexcore.Tests.Integration")]
