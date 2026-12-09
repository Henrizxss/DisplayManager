using System.IO;
using System.Text.Json;
using DisplayManager.Models;

namespace DisplayManager.Services;

public sealed class ProfileStore : IProfileStore
{
    private readonly string _filePath;

    public ProfileStore(string? filePath = null)
    {
        _filePath = Path.GetFullPath(filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DisplayManager", "profiles.json"));
    }

    public async Task<IReadOnlyList<DisplayProfile>> LoadAsync()
    {
        if (!File.Exists(_filePath))
            return [];

        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<DisplayProfile>>(stream)
               ?? [];
    }

    public async Task SaveAsync(IEnumerable<DisplayProfile> profiles)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, profiles,
                    new JsonSerializerOptions { WriteIndented = true });
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
