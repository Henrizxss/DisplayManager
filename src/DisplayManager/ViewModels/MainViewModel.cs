using System.Collections.ObjectModel;
using DisplayManager.Models;
using DisplayManager.Services;
using DisplayManager.Themes;

namespace DisplayManager.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IMonitorService _monitorService;
    private readonly IDisplaySwitcher _displaySwitcher;
    private readonly ProfileManager _profileManager = new(new ProfileStore());
    private bool _isBusy;
    private string _statusMessage = "Pronto.";
    private string _monitorCountLabel = "Detectando telas...";
    private bool _isProfileStoreReady;
    private DisplayProfile? _selectedProfile;
    private MonitorInfo? _selectedMonitorToAdd;
    private MonitorProfileEntry? _selectedMonitorEntry;

    public ObservableCollection<MonitorInfo> Monitors { get; } = [];
    public ObservableCollection<DisplayProfile> Profiles { get; } = [];

    public RelayCommand CreateProfileCommand { get; }
    public RelayCommand DuplicateProfileCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }
    public RelayCommand SaveProfilesCommand { get; }
    public RelayCommand AddMonitorCommand { get; }
    public RelayCommand RemoveMonitorCommand { get; }
    public RelayCommand ApplyProfileCommand { get; }
    public RelayCommand RecoverDisplaysCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }

    /// <summary>
    /// Fornecido pela janela: pergunta se o usuário quer manter a nova configuração.
    /// Recebe os segundos até a reversão automática e eventuais avisos; retorna <c>true</c> para manter.
    /// </summary>
    public Func<int, IReadOnlyList<string>, Task<bool>>? ConfirmKeepChanges { get; set; }

    /// <summary>Fornecido pela janela: confirmação simples (sim/não).</summary>
    public Func<string, bool>? Confirm { get; set; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            OnPropertyChanged();
            NotifyProfileCommandsCanExecuteChanged();
        }
    }

    public string VersionLabel { get; } =
        $"v{typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}  ·  Windows 10/11";

    public bool HasNoProfiles => IsProfileStoreReady && Profiles.Count == 0;

    public string ThemeGlyph => ThemeManager.Preference switch
    {
        ThemePreference.Light => "\uE706",
        ThemePreference.Dark => "\uE708",
        _ => "\uE770"
    };

    public string ThemeToolTip => ThemeManager.Preference switch
    {
        ThemePreference.Light => "Tema: claro (clique para escuro)",
        ThemePreference.Dark => "Tema: escuro (clique para seguir o Windows)",
        _ => "Tema: seguindo o Windows (clique para claro)"
    };

    public string StatusMessage
    {
        get => _statusMessage;
        private set { _statusMessage = value; OnPropertyChanged(); }
    }

    public string MonitorCountLabel
    {
        get => _monitorCountLabel;
        private set { _monitorCountLabel = value; OnPropertyChanged(); }
    }

    public bool IsProfileStoreReady
    {
        get => _isProfileStoreReady;
        private set
        {
            if (_isProfileStoreReady == value)
                return;

            _isProfileStoreReady = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNoProfiles));
            NotifyProfileCommandsCanExecuteChanged();
        }
    }

    public DisplayProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (_selectedProfile == value)
                return;

            _selectedProfile = value;
            SelectedMonitorEntry = null;
            SelectedMonitorToAdd = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedProfile));
            OnPropertyChanged(nameof(AvailableMonitorsToAdd));
            NotifyProfileCommandsCanExecuteChanged();
        }
    }

    public bool HasSelectedProfile => SelectedProfile is not null;

    public MonitorInfo? SelectedMonitorToAdd
    {
        get => _selectedMonitorToAdd;
        set
        {
            if (_selectedMonitorToAdd == value)
                return;

            _selectedMonitorToAdd = value;
            OnPropertyChanged();
            AddMonitorCommand.NotifyCanExecuteChanged();
        }
    }

    public MonitorProfileEntry? SelectedMonitorEntry
    {
        get => _selectedMonitorEntry;
        set
        {
            if (_selectedMonitorEntry == value)
                return;

            _selectedMonitorEntry = value;
            OnPropertyChanged();
            RemoveMonitorCommand.NotifyCanExecuteChanged();
        }
    }

    public IReadOnlyList<MonitorInfo> AvailableMonitorsToAdd
    {
        get
        {
            if (SelectedProfile is null || SelectedProfile.Monitors is null)
                return [];

            var configuredIds = SelectedProfile.Monitors
                .Select(monitor => monitor.MonitorId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Monitors.Where(monitor => !configuredIds.Contains(monitor.Id)).ToList();
        }
    }

    public RelayCommand RefreshMonitorsCommand { get; }

    public MainViewModel() : this(new MonitorService())
    {
    }

    private MainViewModel(IMonitorService monitorService)
    {
        _monitorService = monitorService;
        _displaySwitcher = new DisplaySwitcher(monitorService);
        Profiles.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoProfiles));
        ApplyProfileCommand = new RelayCommand(
            parameter => _ = ApplyProfileAsync(parameter as DisplayProfile),
            _ => CanApplyProfile());
        RecoverDisplaysCommand = new RelayCommand(() => _ = RecoverDisplaysAsync(), () => !IsBusy);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        RefreshMonitorsCommand = new RelayCommand(RefreshMonitors);
        CreateProfileCommand = new RelayCommand(() => _ = CreateProfileAsync(), CanCreateProfile);
        DuplicateProfileCommand = new RelayCommand(() => _ = DuplicateProfileAsync(), CanSelectProfile);
        DeleteProfileCommand = new RelayCommand(() => _ = DeleteProfileAsync(), CanSelectProfile);
        SaveProfilesCommand = new RelayCommand(() => _ = SaveProfilesAsync(), CanSelectProfile);
        AddMonitorCommand = new RelayCommand(AddMonitor, CanAddMonitor);
        RemoveMonitorCommand = new RelayCommand(
            parameter => RemoveMonitor(parameter as MonitorProfileEntry),
            parameter => IsProfileStoreReady && SelectedProfile is not null && parameter is MonitorProfileEntry);
        RefreshMonitors();
        _ = LoadProfilesAsync();
    }

    public void RefreshMonitors()
    {
        try
        {
            var detectedMonitors = _monitorService.GetConnectedMonitors();
            if (!detectedMonitors.SequenceEqual(Monitors))
            {
                Monitors.Clear();
                foreach (var monitor in detectedMonitors)
                    Monitors.Add(monitor);
            }

            var active = Monitors.Count(monitor => monitor.IsActive);
            var inactive = Monitors.Count - active;
            MonitorCountLabel = inactive == 0
                ? $"{active} tela(s) ativa(s)"
                : $"{active} ativa(s) · {inactive} desativada(s)";
            StatusMessage = $"Última detecção: {DateTime.Now:HH:mm:ss}.";
            OnPropertyChanged(nameof(AvailableMonitorsToAdd));
            CreateProfileCommand.NotifyCanExecuteChanged();
            AddMonitorCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível enumerar as telas: {ex.Message}";
        }
    }

    private async Task ApplyProfileAsync(DisplayProfile? target)
    {
        if (target is not null)
            SelectedProfile = target;
        if (SelectedProfile is null || IsBusy)
            return;

        var profile = Snapshot(SelectedProfile);
        IsBusy = true;
        StatusMessage = $"Aplicando \u201c{profile.Name}\u201d…";
        try
        {
            var result = await Task.Run(() => _displaySwitcher.Apply(profile));
            RefreshMonitors();

            if (!result.Changed)
            {
                StatusMessage = $"As telas já estão configuradas como \u201c{profile.Name}\u201d.";
                return;
            }

            var seconds = App.Settings.ConfirmationSeconds;
            var keep = ConfirmKeepChanges is null || await ConfirmKeepChanges(seconds, result.Warnings);
            if (keep)
            {
                StatusMessage = result.Warnings.Count == 0
                    ? $"\u201c{profile.Name}\u201d aplicado às {DateTime.Now:HH:mm:ss}."
                    : $"\u201c{profile.Name}\u201d aplicado com avisos: {string.Join(" ", result.Warnings)}";
            }
            else
            {
                StatusMessage = "Revertendo para a configuração anterior…";
                await Task.Run(() => _displaySwitcher.Revert(result));
                StatusMessage = "Configuração anterior restaurada.";
            }
        }
        catch (ProfileValidationException ex)
        {
            StatusMessage = $"Perfil não pode ser aplicado: {string.Join(" ", ex.Errors)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível aplicar o perfil: {ex.Message} A configuração anterior foi restaurada.";
        }
        finally
        {
            IsBusy = false;
            RefreshMonitors();
        }
    }

    private async Task RecoverDisplaysAsync()
    {
        if (Confirm is not null && !Confirm(
                "Ativar todas as telas conectadas no modo Estender?\n\nUse esta opção se alguma tela ficou apagada ou inacessível."))
            return;

        IsBusy = true;
        try
        {
            await Task.Run(_displaySwitcher.ExtendAll);
            StatusMessage = "Todas as telas conectadas foram ativadas (modo Estender).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível recuperar as telas: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            RefreshMonitors();
        }
    }

    private void ToggleTheme()
    {
        var next = ThemeManager.Preference switch
        {
            ThemePreference.System => ThemePreference.Light,
            ThemePreference.Light => ThemePreference.Dark,
            _ => ThemePreference.System
        };
        ThemeManager.Apply(next);
        App.Settings.Theme = next;
        App.SaveSettings();
        OnPropertyChanged(nameof(ThemeGlyph));
        OnPropertyChanged(nameof(ThemeToolTip));
    }

    /// <summary>Cópia independente para uso fora da thread de interface.</summary>
    private static DisplayProfile Snapshot(DisplayProfile profile) => new()
    {
        Id = profile.Id,
        Name = profile.Name,
        Description = profile.Description,
        Monitors = new ObservableCollection<MonitorProfileEntry>(profile.Monitors.Select(monitor => new MonitorProfileEntry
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
        }))
    };

    private async Task LoadProfilesAsync()
    {
        try
        {
            await _profileManager.LoadAsync();
            Profiles.Clear();
            foreach (var profile in _profileManager.Profiles)
                Profiles.Add(profile);

            SelectedProfile = Profiles.FirstOrDefault();
            IsProfileStoreReady = true;
            StatusMessage = Profiles.Count == 0
                ? "Nenhum perfil salvo. Crie um perfil para começar."
                : $"{Profiles.Count} perfil(is) carregado(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível carregar os perfis: {ex.Message}";
        }
    }

    private async Task CreateProfileAsync()
    {
        try
        {
            var profile = _profileManager.Create(
                GetUniqueName("Novo perfil"),
                string.Empty,
                Monitors.ToList());
            Profiles.Add(profile);
            SelectedProfile = profile;
            await SaveProfilesAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível criar o perfil: {ex.Message}";
        }
    }

    private async Task DuplicateProfileAsync()
    {
        try
        {
            if (SelectedProfile is null)
                return;

            var duplicate = _profileManager.Duplicate(
                SelectedProfile.Id,
                GetUniqueName($"Cópia de {SelectedProfile.Name}"));
            Profiles.Add(duplicate);
            SelectedProfile = duplicate;
            await SaveProfilesAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível duplicar o perfil: {ex.Message}";
        }
    }

    private async Task DeleteProfileAsync()
    {
        try
        {
            if (SelectedProfile is null)
                return;

            var profile = SelectedProfile;
            _profileManager.Delete(profile.Id);
            Profiles.Remove(profile);
            SelectedProfile = null;
            await SaveProfilesAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível excluir o perfil: {ex.Message}";
        }
    }

    private async Task SaveProfilesAsync()
    {
        try
        {
            await _profileManager.SaveAsync();
            StatusMessage = $"Perfis salvos às {DateTime.Now:HH:mm:ss}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Não foi possível salvar os perfis: {ex.Message}";
        }
    }

    private void AddMonitor()
    {
        if (SelectedProfile is null || SelectedMonitorToAdd is null)
            return;

        var entry = ProfileManager.FromMonitor(SelectedMonitorToAdd);
        entry.Enabled = true;
        entry.Primary = !SelectedProfile.Monitors.Any(existing => existing.Enabled && existing.Primary);
        SelectedProfile.Monitors.Add(entry);

        SelectedMonitorToAdd = null;
        OnPropertyChanged(nameof(AvailableMonitorsToAdd));
        SaveProfilesCommand.NotifyCanExecuteChanged();
    }

    private void RemoveMonitor(MonitorProfileEntry? monitorEntry)
    {
        if (SelectedProfile is null || monitorEntry is null)
            return;

        SelectedProfile.Monitors.Remove(monitorEntry);
        if (SelectedMonitorEntry == monitorEntry)
            SelectedMonitorEntry = null;
        OnPropertyChanged(nameof(AvailableMonitorsToAdd));
        AddMonitorCommand.NotifyCanExecuteChanged();
        SaveProfilesCommand.NotifyCanExecuteChanged();
    }

    private string GetUniqueName(string baseName)
    {
        var existingNames = Profiles.Select(profile => profile.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!existingNames.Contains(baseName))
            return baseName;

        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName} ({suffix})";
            if (!existingNames.Contains(candidate))
                return candidate;
        }
    }

    private bool CanCreateProfile() => IsProfileStoreReady && !IsBusy && Monitors.Any(monitor => monitor.IsActive);
    private bool CanSelectProfile() => IsProfileStoreReady && !IsBusy && SelectedProfile is not null;
    private bool CanApplyProfile() => IsProfileStoreReady && !IsBusy;
    private bool CanAddMonitor() =>
        IsProfileStoreReady && SelectedProfile is not null && SelectedMonitorToAdd is not null;

    private void NotifyProfileCommandsCanExecuteChanged()
    {
        CreateProfileCommand?.NotifyCanExecuteChanged();
        DuplicateProfileCommand?.NotifyCanExecuteChanged();
        DeleteProfileCommand?.NotifyCanExecuteChanged();
        SaveProfilesCommand?.NotifyCanExecuteChanged();
        AddMonitorCommand?.NotifyCanExecuteChanged();
        RemoveMonitorCommand?.NotifyCanExecuteChanged();
        ApplyProfileCommand?.NotifyCanExecuteChanged();
        RecoverDisplaysCommand?.NotifyCanExecuteChanged();
    }
}
