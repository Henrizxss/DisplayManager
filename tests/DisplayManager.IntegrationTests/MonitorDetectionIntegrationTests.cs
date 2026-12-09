using DisplayManager.Services;

namespace DisplayManager.IntegrationTests;

public sealed class MonitorDetectionIntegrationTests
{
    [Fact]
    [Trait("Category", "Hardware")]
    public void NativeDisplayQueryReturnsConsistentConnectedMonitorRecords()
    {
        var monitors = new MonitorService().GetConnectedMonitors();

        Assert.Contains(monitors, monitor => monitor.IsActive);
        Assert.All(monitors.Where(monitor => monitor.IsActive), monitor =>
        {
            Assert.False(string.IsNullOrWhiteSpace(monitor.Id));
            Assert.False(string.IsNullOrWhiteSpace(monitor.DeviceName));
            Assert.True(monitor.Width > 0);
            Assert.True(monitor.Height > 0);
        });
        Assert.All(monitors.Where(monitor => !monitor.IsActive), monitor =>
            Assert.False(string.IsNullOrWhiteSpace(monitor.Id)));

        Assert.Single(monitors, monitor => monitor.IsPrimary);
        Assert.Equal(monitors.Count, monitors.Select(monitor => monitor.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count());
    }
}

/// <summary>
/// Validação da troca de telas contra o driver real usando SDC_VALIDATE:
/// nenhuma configuração é aplicada e as telas não piscam.
/// </summary>
public sealed class DisplaySwitchValidationIntegrationTests
{
    [Fact]
    [Trait("Category", "Hardware")]
    public void CurrentConfigurationNeedsNoTopologyChange()
    {
        var activeIds = new MonitorService().GetConnectedMonitors()
            .Where(monitor => monitor.IsActive)
            .Select(monitor => monitor.Id)
            .ToList();

        var plan = DisplayManager.Infrastructure.WindowsDisplayConfig.PlanTopology(activeIds);

        Assert.False(plan.ChangeNeeded);
        Assert.Equal(activeIds.Count, plan.Paths.Length);
    }

    [Fact]
    [Trait("Category", "Hardware")]
    public void DriverAcceptsEachSingleDisplayAndAllConnectedDisplays()
    {
        var connected = new MonitorService().GetConnectedMonitors();

        foreach (var monitor in connected)
        {
            var result = DisplayManager.Infrastructure.WindowsDisplayConfig.ValidateTopology([monitor.Id]);
            Assert.True(result == 0, $"Somente \"{monitor.Name}\": SetDisplayConfig(SDC_VALIDATE) retornou {result}.");
        }

        var all = DisplayManager.Infrastructure.WindowsDisplayConfig.ValidateTopology(
            connected.Select(monitor => monitor.Id).ToList());
        Assert.True(all == 0, $"Todas as telas: SetDisplayConfig(SDC_VALIDATE) retornou {all}.");
    }
}
