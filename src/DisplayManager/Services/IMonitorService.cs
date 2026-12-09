using DisplayManager.Models;

namespace DisplayManager.Services;

public interface IMonitorService
{
    /// <summary>Telas conectadas: ativas e desativadas.</summary>
    IReadOnlyList<MonitorInfo> GetConnectedMonitors();
}
