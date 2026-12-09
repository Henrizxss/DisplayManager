using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DisplayManager.Services;

public enum ThemePreference
{
    System,
    Light,
    Dark
}

public sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ThemePreference Theme { get; set; } = ThemePreference.System;

    /// <summary>Segundos para confirmar uma nova configuração de telas antes da reversão automática.</summary>
    public int ConfirmationSeconds { get; set; } = 15;
}

public sealed class AppSettingsStore(string? filePath = null)
{
    private readonly string _filePath = Path.GetFullPath(filePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DisplayManager", "settings.json"));

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new AppSettings();

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath)) ?? new AppSettings();
            settings.ConfirmationSeconds = Math.Clamp(settings.ConfirmationSeconds, 5, 60);
            return settings;
        }
        catch (Exception)
        {
            // Preferências são opcionais: um arquivo corrompido não impede o app de abrir.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporaryPath, _filePath, overwrite: true);
    }
}
