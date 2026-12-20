using System.ServiceProcess;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record WindowsServiceInfo(
    string ServiceName,
    string DisplayName,
    string Status,
    string StartType,
    int DependentServicesCount,
    int ServicesDependedOnCount,
    bool IsProtected,
    string Classification);

/// <summary>
/// Read-only Windows Service Control Manager inventory with dependency awareness and critical service protection (F08, AC09).
/// </summary>
public sealed class ServiceInventoryService
{
    public IReadOnlyList<WindowsServiceInfo> GetServices()
    {
        var list = new List<WindowsServiceInfo>();
        ServiceController[] services;
        try
        {
            services = ServiceController.GetServices();
        }
        catch
        {
            return list;
        }

        foreach (var svc in services)
        {
            try
            {
                string name = svc.ServiceName;
                string display = svc.DisplayName;
                string status = svc.Status.ToString();
                string startType;
                try { startType = svc.StartType.ToString(); }
                catch { startType = "Desconhecido"; }

                int depBy = 0;
                int depOn = 0;
                try { depBy = svc.DependentServices.Length; } catch { /* ignore */ }
                try { depOn = svc.ServicesDependedOn.Length; } catch { /* ignore */ }

                bool isProtected = SafetyPolicy.IsProtectedService(name) || depBy > 0;
                string classification = SafetyPolicy.IsProtectedService(name)
                    ? "Protegido (crítico/segurança)"
                    : (depBy > 0 ? $"Com dependentes ({depBy}) — bloqueado" : "Terceiro / opcional (somente inspeção)");

                list.Add(new WindowsServiceInfo(name, display, status, startType, depBy, depOn, isProtected, classification));
            }
            catch
            {
                // Skip inaccessible service safely
            }
            finally
            {
                svc.Dispose();
            }
        }

        return list
            .OrderByDescending(s => s.Status == "Running")
            .ThenBy(s => s.DisplayName)
            .ToList();
    }
}
