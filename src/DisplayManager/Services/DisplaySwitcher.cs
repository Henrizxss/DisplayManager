using DisplayManager.Infrastructure;
using DisplayManager.Models;

namespace DisplayManager.Services;

public interface IDisplaySwitcher
{
    /// <summary>Aplica o perfil. Em caso de erro, a configuração anterior é restaurada antes de lançar.</summary>
    DisplayApplyResult Apply(DisplayProfile profile);

    /// <summary>Desfaz uma aplicação, restaurando a configuração capturada antes dela.</summary>
    void Revert(DisplayApplyResult result);

    /// <summary>Recuperação de emergência: estende a área de trabalho para todas as telas conectadas.</summary>
    void ExtendAll();
}

public sealed class DisplayApplyResult
{
    internal DisplayApplyResult(object backup, bool changed, IReadOnlyList<string> warnings)
    {
        Backup = backup;
        Changed = changed;
        Warnings = warnings;
    }

    internal object Backup { get; }

    /// <summary>Indica se algo foi efetivamente alterado no Windows.</summary>
    public bool Changed { get; }

    public IReadOnlyList<string> Warnings { get; }
}

public sealed class DisplaySwitcher(IMonitorService monitorService) : IDisplaySwitcher
{
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(4);

    public DisplayApplyResult Apply(DisplayProfile profile)
    {
        var connected = monitorService.GetConnectedMonitors();
        var errors = ProfileValidator.ValidateForApply(profile, connected.Select(m => m.Id));
        if (errors.Count > 0)
            throw new ProfileValidationException(errors);

        var enabled = profile.Monitors.Where(m => m.Enabled).ToList();
        var enabledIds = enabled.Select(m => m.MonitorId).ToList();
        var backup = WindowsDisplayConfig.CaptureActiveConfiguration();
        var warnings = new List<string>();
        var changed = false;

        try
        {
            // 1. Topologia: quais telas ficam ligadas.
            changed |= WindowsDisplayConfig.ApplyTopology(enabledIds);
            var active = WaitForActiveMonitors(enabledIds);

            // 2. Modos, posições e tela principal.
            var requests = BuildModeRequests(enabled, active);
            if (requests.Count > 0)
            {
                changed = true;
                warnings.AddRange(GdiDisplaySettings.Apply(requests));
            }

            // 3. Verificação do estado final.
            warnings.AddRange(Verify(enabled, monitorService.GetConnectedMonitors()));
            return new DisplayApplyResult(backup, changed, warnings);
        }
        catch
        {
            if (changed)
            {
                try { WindowsDisplayConfig.Restore(backup); }
                catch { /* Restore já tenta estender as telas como último recurso. */ }
            }
            throw;
        }
    }

    public void Revert(DisplayApplyResult result)
    {
        if (result.Backup is WindowsDisplayConfig.DisplayConfigBackup backup)
            WindowsDisplayConfig.Restore(backup);
    }

    public void ExtendAll() => WindowsDisplayConfig.ExtendAllDisplays();

    /// <summary>O Windows pode levar alguns instantes para publicar os nomes GDI das telas recém-ativadas.</summary>
    private Dictionary<string, MonitorInfo> WaitForActiveMonitors(IReadOnlyList<string> enabledIds)
    {
        var deadline = DateTime.UtcNow + SettleTimeout;
        while (true)
        {
            var active = monitorService.GetConnectedMonitors()
                .Where(m => m.IsActive && !string.IsNullOrEmpty(m.DeviceName))
                .ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

            if (enabledIds.All(active.ContainsKey) || DateTime.UtcNow >= deadline)
                return active;

            Thread.Sleep(200);
        }
    }

    private static List<GdiDisplaySettings.ModeRequest> BuildModeRequests(
        IReadOnlyList<MonitorProfileEntry> enabled,
        IReadOnlyDictionary<string, MonitorInfo> active)
    {
        var missing = enabled.Where(m => !active.ContainsKey(m.MonitorId)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"O Windows não ativou: {string.Join(", ", missing.Select(m => m.MonitorName))}.");

        var layout = DisplayLayoutPlanner.Plan(enabled.Select(entry =>
        {
            var current = active[entry.MonitorId];
            return new LayoutRequest(
                entry.MonitorId,
                entry.Width ?? current.Width,
                entry.Height ?? current.Height,
                entry.PositionX,
                entry.PositionY,
                entry.Primary);
        }).ToList());

        var requests = enabled.Select(entry =>
        {
            var current = active[entry.MonitorId];
            var position = layout[entry.MonitorId];
            return new
            {
                Current = current,
                Request = new GdiDisplaySettings.ModeRequest(
                    current.DeviceName,
                    entry.MonitorName,
                    entry.Width,
                    entry.Height,
                    entry.RefreshRateHz,
                    position.X,
                    position.Y,
                    entry.Primary)
            };
        }).ToList();

        // Nada a fazer se tudo já corresponde ao perfil (evita piscar a tela à toa).
        var upToDate = requests.All(item =>
            item.Current.PositionX == item.Request.X &&
            item.Current.PositionY == item.Request.Y &&
            item.Current.IsPrimary == item.Request.IsPrimary &&
            (item.Request.Width is null || item.Request.Width == item.Current.Width) &&
            (item.Request.Height is null || item.Request.Height == item.Current.Height) &&
            (item.Request.RefreshRateHz is null || item.Current.RefreshRateHz is null ||
             Math.Abs(item.Request.RefreshRateHz.Value - item.Current.RefreshRateHz.Value) < 1));

        return upToDate ? [] : requests.Select(item => item.Request).ToList();
    }

    private static IEnumerable<string> Verify(
        IReadOnlyList<MonitorProfileEntry> enabled,
        IReadOnlyList<MonitorInfo> after)
    {
        var activeIds = after.Where(m => m.IsActive).Select(m => m.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in enabled.Where(e => !activeIds.Contains(e.MonitorId)))
            yield return $"{entry.MonitorName} não ficou ativa.";

        var expectedPrimary = enabled.FirstOrDefault(e => e.Primary);
        var actualPrimary = after.FirstOrDefault(m => m.IsPrimary);
        if (expectedPrimary is not null && actualPrimary is not null &&
            !string.Equals(expectedPrimary.MonitorId, actualPrimary.Id, StringComparison.OrdinalIgnoreCase))
            yield return $"A tela principal ficou em {actualPrimary.Name}, não em {expectedPrimary.MonitorName}.";

        var enabledIds = enabled.Select(e => e.MonitorId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var extra in after.Where(m => m.IsActive && !enabledIds.Contains(m.Id)))
            yield return $"{extra.Name} continua ativa, embora esteja desligada no perfil.";
    }
}
