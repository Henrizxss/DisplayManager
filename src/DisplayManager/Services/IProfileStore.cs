using DisplayManager.Models;

namespace DisplayManager.Services;

public interface IProfileStore
{
    Task<IReadOnlyList<DisplayProfile>> LoadAsync();
    Task SaveAsync(IEnumerable<DisplayProfile> profiles);
}
