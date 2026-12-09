using DisplayManager.Infrastructure;
using DisplayManager.Models;

namespace DisplayManager.Services;

public sealed class MonitorService : IMonitorService
{
    public IReadOnlyList<MonitorInfo> GetConnectedMonitors() =>
        WindowsDisplayConfig.GetConnectedMonitors()
            .Select(monitor => new MonitorInfo(
                monitor.Id,
                monitor.Name,
                monitor.DeviceName,
                monitor.IsActive,
                monitor.Width,
                monitor.Height,
                monitor.PositionX,
                monitor.PositionY,
                monitor.IsPrimary,
                monitor.RefreshRateHz,
                monitor.Manufacturer,
                monitor.Model))
            .OrderByDescending(monitor => monitor.IsActive)
            .ThenBy(monitor => monitor.PositionX)
            .ThenBy(monitor => monitor.PositionY)
            .ToList();
}
