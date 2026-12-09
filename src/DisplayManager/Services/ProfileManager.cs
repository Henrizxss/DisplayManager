using DisplayManager.Models;

namespace DisplayManager.Services;

public sealed class ProfileManager(IProfileStore store)
{
    private readonly List<DisplayProfile> _profiles = [];

    public IReadOnlyList<DisplayProfile> Profiles => _profiles;

    public async Task LoadAsync()
    {
        var profiles = await store.LoadAsync();
        var errors = ProfileValidator.ValidateForStorage(profiles);
        if (errors.Count > 0)
            throw new ProfileValidationException(errors);

        _profiles.Clear();
        _profiles.AddRange(profiles);
    }

    public DisplayProfile Create(
        string name,
        string description,
        IReadOnlyList<MonitorInfo> connectedMonitors)
    {
        if (!connectedMonitors.Any(monitor => monitor.IsActive))
            throw new InvalidOperationException("Nenhuma tela ativa está disponível para criar o perfil.");

        var profile = new DisplayProfile
        {
            Name = NormalizeName(name),
            Description = description.Trim(),
            Monitors = new System.Collections.ObjectModel.ObservableCollection<MonitorProfileEntry>(
                connectedMonitors.Select(FromMonitor))
        };

        EnsureNameAvailable(profile.Name, null);
        _profiles.Add(profile);
        return profile;
    }

    public DisplayProfile Duplicate(Guid profileId, string newName)
    {
        var source = GetProfile(profileId);
        var duplicate = new DisplayProfile
        {
            Name = NormalizeName(newName),
            Description = source.Description,
            Monitors = new System.Collections.ObjectModel.ObservableCollection<MonitorProfileEntry>(
                source.Monitors.Select(CloneMonitor))
        };

        EnsureNameAvailable(duplicate.Name, null);
        _profiles.Add(duplicate);
        return duplicate;
    }

    public void Rename(Guid profileId, string newName)
    {
        var profile = GetProfile(profileId);
        var normalizedName = NormalizeName(newName);
        EnsureNameAvailable(normalizedName, profileId);
        profile.Name = normalizedName;
    }

    public void Delete(Guid profileId)
    {
        var profile = GetProfile(profileId);
        _profiles.Remove(profile);
    }

    public async Task SaveAsync()
    {
        var errors = ProfileValidator.ValidateForStorage(_profiles);
        if (errors.Count > 0)
            throw new ProfileValidationException(errors);

        await store.SaveAsync(_profiles);
    }

    private DisplayProfile GetProfile(Guid profileId) =>
        _profiles.FirstOrDefault(profile => profile.Id == profileId)
        ?? throw new KeyNotFoundException("O perfil solicitado não foi encontrado.");

    private void EnsureNameAvailable(string name, Guid? exceptProfileId)
    {
        if (_profiles.Any(profile =>
                profile.Id != exceptProfileId &&
                string.Equals(profile.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            throw new ProfileValidationException([$"Já existe um perfil chamado \"{name}\"."]);
    }

    private static string NormalizeName(string? name)
    {
        var normalizedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName) || normalizedName.Length > 80)
            throw new ProfileValidationException(["O nome do perfil é obrigatório e deve ter até 80 caracteres."]);

        return normalizedName;
    }

    /// <summary>Captura o estado atual de uma tela (ativa ou não) como entrada de perfil.</summary>
    public static MonitorProfileEntry FromMonitor(MonitorInfo monitor) => monitor.IsActive
        ? new MonitorProfileEntry
        {
            MonitorId = monitor.Id,
            MonitorName = monitor.Name,
            Enabled = true,
            Primary = monitor.IsPrimary,
            Width = monitor.Width,
            Height = monitor.Height,
            RefreshRateHz = monitor.RefreshRateHz,
            PositionX = monitor.PositionX,
            PositionY = monitor.PositionY
        }
        : new MonitorProfileEntry
        {
            MonitorId = monitor.Id,
            MonitorName = monitor.Name,
            Enabled = false,
            Primary = false
        };

    private static MonitorProfileEntry CloneMonitor(MonitorProfileEntry monitor) => new()
    {
        MonitorId = monitor.MonitorId,
        MonitorName = monitor.MonitorName,
        Enabled = monitor.Enabled,
        Primary = monitor.Primary,
        Width = monitor.Width,
        Height = monitor.Height,
        RefreshRateHz = monitor.RefreshRateHz,
        PositionX = monitor.PositionX,
        PositionY = monitor.PositionY
    };
}

public sealed class ProfileValidationException(IReadOnlyList<string> errors)
    : InvalidOperationException(string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}
