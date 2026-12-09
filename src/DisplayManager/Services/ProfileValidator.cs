using DisplayManager.Models;

namespace DisplayManager.Services;

public static class ProfileValidator
{
    public static IReadOnlyList<string> ValidateForStorage(IEnumerable<DisplayProfile?> profiles)
    {
        var errors = new List<string>();
        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var profile in profiles)
        {
            if (profile is null)
            {
                errors.Add("A lista contém um perfil vazio.");
                continue;
            }

            if (profile.Id == Guid.Empty || !ids.Add(profile.Id))
                errors.Add($"O perfil \"{profile.Name}\" possui um identificador inválido ou duplicado.");

            if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Trim().Length > 80)
                errors.Add("O nome do perfil é obrigatório e deve ter até 80 caracteres.");
            else if (!names.Add(profile.Name.Trim()))
                errors.Add($"Já existe um perfil chamado \"{profile.Name.Trim()}\".");

            if (profile.Description is null || profile.Description.Length > 500)
                errors.Add($"A descrição do perfil \"{profile.Name}\" deve ter até 500 caracteres.");

            if (profile.Monitors is null)
            {
                errors.Add($"O perfil \"{profile.Name}\" não possui uma lista de telas válida.");
                continue;
            }

            var monitorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var primaryCount = 0;
            foreach (var monitor in profile.Monitors)
            {
                if (monitor is null)
                {
                    errors.Add($"O perfil \"{profile.Name}\" contém uma tela inválida.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(monitor.MonitorId) || !monitorIds.Add(monitor.MonitorId))
                    errors.Add($"O perfil \"{profile.Name}\" contém um identificador de tela vazio ou duplicado.");

                if (monitor.Primary)
                {
                    primaryCount++;
                    if (!monitor.Enabled)
                        errors.Add($"A tela principal do perfil \"{profile.Name}\" precisa estar ativa.");
                }

                if (monitor.Width.HasValue != monitor.Height.HasValue ||
                    (monitor.Width.HasValue && (monitor.Width <= 0 || monitor.Height <= 0)))
                    errors.Add($"A resolução da tela \"{monitor.MonitorName}\" é inválida.");

                if (monitor.PositionX.HasValue != monitor.PositionY.HasValue)
                    errors.Add($"A posição da tela \"{monitor.MonitorName}\" está incompleta.");

                if (monitor.RefreshRateHz is { } refreshRate &&
                    (!double.IsFinite(refreshRate) || refreshRate <= 0))
                    errors.Add($"A frequência da tela \"{monitor.MonitorName}\" é inválida.");
            }

            if (primaryCount > 1)
                errors.Add($"O perfil \"{profile.Name}\" pode ter apenas uma tela principal.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateForApply(
        DisplayProfile profile,
        IEnumerable<string> availableMonitorIds)
    {
        var errors = ValidateForStorage([profile]).ToList();
        if (profile.Monitors is null)
            return errors;

        var enabledMonitors = profile.Monitors
            .OfType<MonitorProfileEntry>()
            .Where(monitor => monitor.Enabled)
            .ToList();

        if (enabledMonitors.Count == 0)
            errors.Add("Ative ao menos uma tela no perfil.");

        if (enabledMonitors.Count(monitor => monitor.Primary) != 1)
            errors.Add("Defina exatamente uma tela principal ativa.");

        var availableIds = new HashSet<string>(availableMonitorIds, StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in enabledMonitors.Where(monitor => !availableIds.Contains(monitor.MonitorId)))
            errors.Add($"A tela \"{monitor.MonitorName}\" não está disponível no momento.");

        return errors;
    }
}
