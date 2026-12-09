using System.Collections.ObjectModel;
using System.Text.Json;
using DisplayManager.Models;
using DisplayManager.Services;

namespace DisplayManager.Tests;

public sealed class ProfileWorkflowTests
{
    [Fact]
    public async Task StoreReturnsEmptyCollectionWhenFileDoesNotExist()
    {
        using var directory = new TestDirectory();
        var store = new ProfileStore(directory.FilePath);

        var profiles = await store.LoadAsync();

        Assert.Empty(profiles);
    }

    [Fact]
    public async Task StoreRoundTripsProfileAndMonitorSettings()
    {
        using var directory = new TestDirectory();
        var store = new ProfileStore(directory.FilePath);
        var profile = CreateProfile();
        profile.Monitors.Add(new MonitorProfileEntry
        {
            MonitorId = @"\\?\DISPLAY#MONITOR-A",
            MonitorName = "Monitor A",
            Enabled = true,
            Primary = true,
            Width = 2560,
            Height = 1440,
            RefreshRateHz = 144
        });

        await store.SaveAsync([profile]);
        var loaded = await store.LoadAsync();

        var loadedProfile = Assert.Single(loaded);
        Assert.Equal(profile.Id, loadedProfile.Id);
        Assert.Equal(profile.Name, loadedProfile.Name);
        Assert.Equal(profile.Description, loadedProfile.Description);
        var monitor = Assert.Single(loadedProfile.Monitors);
        Assert.Equal(@"\\?\DISPLAY#MONITOR-A", monitor.MonitorId);
        Assert.Equal(2560, monitor.Width);
        Assert.Equal(144d, monitor.RefreshRateHz);
        Assert.True(monitor.Primary);
    }

    [Fact]
    public async Task StoreReportsInvalidJsonInsteadOfReplacingItWithDefaults()
    {
        using var directory = new TestDirectory();
        Directory.CreateDirectory(directory.DirectoryPath);
        await File.WriteAllTextAsync(directory.FilePath, "{ invalid");
        var store = new ProfileStore(directory.FilePath);

        await Assert.ThrowsAsync<JsonException>(() => store.LoadAsync());
        Assert.Equal("{ invalid", await File.ReadAllTextAsync(directory.FilePath));
    }

    [Fact]
    public async Task ManagerCreatesDuplicatesRenamesDeletesAndPersistsProfiles()
    {
        using var directory = new TestDirectory();
        var store = new ProfileStore(directory.FilePath);
        var manager = new ProfileManager(store);
        await manager.LoadAsync();

        var first = manager.Create("  Trabalho  ", "Configuração diária", [CreateMonitor()]);
        var second = manager.Duplicate(first.Id, "Jogos");
        manager.Rename(second.Id, "TV");

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotSame(first.Monitors[0], second.Monitors[0]);
        second.Monitors[0].Primary = false;
        second.Monitors[0].Enabled = false;
        Assert.True(first.Monitors[0].Enabled);

        await manager.SaveAsync();
        var reloaded = new ProfileManager(store);
        await reloaded.LoadAsync();

        Assert.Equal(new[] { "Trabalho", "TV" }, reloaded.Profiles.Select(profile => profile.Name));
        Assert.False(reloaded.Profiles[1].Monitors[0].Enabled);

        reloaded.Delete(reloaded.Profiles[0].Id);
        await reloaded.SaveAsync();
        await manager.LoadAsync();
        Assert.Equal("TV", Assert.Single(manager.Profiles).Name);
    }

    [Fact]
    public async Task ManagerRejectsDuplicateNamesAndInvalidMonitorSettings()
    {
        using var directory = new TestDirectory();
        var manager = new ProfileManager(new ProfileStore(directory.FilePath));
        await manager.LoadAsync();
        var profile = manager.Create("Trabalho", "", [CreateMonitor()]);

        Assert.Throws<ProfileValidationException>(() => manager.Create("trabalho", "", [CreateMonitor()]));

        profile.Monitors[0].RefreshRateHz = double.NaN;
        var error = await Assert.ThrowsAsync<ProfileValidationException>(() => manager.SaveAsync());
        Assert.Contains(error.Errors, message => message.Contains("frequência"));
    }

    [Fact]
    public void ApplyValidationRejectsUnavailableActiveDisplaysAndAcceptsAvailableOne()
    {
        var profile = CreateProfile();
        profile.Monitors.Add(new MonitorProfileEntry
        {
            MonitorId = "stable-monitor-id",
            MonitorName = "Monitor principal",
            Enabled = true,
            Primary = true,
            Width = 1920,
            Height = 1080,
            RefreshRateHz = 60
        });

        Assert.Empty(ProfileValidator.ValidateForApply(profile, ["stable-monitor-id"]));
        Assert.Contains(
            ProfileValidator.ValidateForApply(profile, []),
            message => message.Contains("não está disponível"));
    }

    [Fact]
    public void ApplyValidationRequiresExactlyOneEnabledPrimaryDisplay()
    {
        var profile = CreateProfile();
        profile.Monitors = new ObservableCollection<MonitorProfileEntry>
        {
            new() { MonitorId = "a", MonitorName = "A", Enabled = true, Primary = true },
            new() { MonitorId = "b", MonitorName = "B", Enabled = true, Primary = true }
        };

        Assert.Contains(
            ProfileValidator.ValidateForApply(profile, ["a", "b"]),
            message => message.Contains("apenas uma tela principal"));
    }

    private static DisplayProfile CreateProfile() => new()
    {
        Name = "Perfil teste",
        Description = "Perfil persistido em armazenamento temporário."
    };

    private static MonitorInfo CreateMonitor() => new(
        "stable-monitor-id",
        "Monitor principal",
        @"\\.\DISPLAY1",
        IsActive: true,
        1920,
        1080,
        PositionX: 0,
        PositionY: 0,
        IsPrimary: true,
        60,
        "ABC",
        "0x1234");

    [Fact]
    public async Task ManagerCapturesInactiveMonitorsAsDisabledEntriesWithoutMode()
    {
        using var directory = new TestDirectory();
        var manager = new ProfileManager(new ProfileStore(directory.FilePath));
        await manager.LoadAsync();
        var tv = new MonitorInfo("tv-id", "TV", "", IsActive: false, 0, 0, 0, 0, false, null, null, null);

        var profile = manager.Create("Mesa", "", [CreateMonitor(), tv]);

        var tvEntry = Assert.Single(profile.Monitors, m => m.MonitorId == "tv-id");
        Assert.False(tvEntry.Enabled);
        Assert.Null(tvEntry.Width);
        Assert.Null(tvEntry.PositionX);
        Assert.Equal(0, profile.Monitors[0].PositionX);
        await manager.SaveAsync();
    }

    private sealed class TestDirectory : IDisposable
    {
        public string DirectoryPath { get; } =
            Path.Combine(Path.GetTempPath(), "DisplayManager.Tests", Guid.NewGuid().ToString("N"));

        public string FilePath => Path.Combine(DirectoryPath, "profiles.json");

        public void Dispose()
        {
            if (Directory.Exists(DirectoryPath))
                Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
