namespace DisplayManager.Services;

public sealed record LayoutRequest(string MonitorId, int Width, int Height, int? X, int? Y, bool IsPrimary);

public readonly record struct LayoutPosition(int X, int Y);

/// <summary>
/// Calcula a posição de cada tela na área de trabalho virtual.
/// A tela principal fica sempre em (0, 0), como o Windows exige.
/// </summary>
public static class DisplayLayoutPlanner
{
    public static IReadOnlyDictionary<string, LayoutPosition> Plan(IReadOnlyList<LayoutRequest> monitors)
    {
        if (monitors.Count == 0)
            return new Dictionary<string, LayoutPosition>();

        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        var raw = UseStoredPositions(monitors)
            ? monitors.ToDictionary(m => m.MonitorId, m => new LayoutPosition(m.X!.Value, m.Y!.Value),
                StringComparer.OrdinalIgnoreCase)
            : ArrangeHorizontally(monitors, primary);

        var origin = raw[primary.MonitorId];
        return raw.ToDictionary(
            pair => pair.Key,
            pair => new LayoutPosition(pair.Value.X - origin.X, pair.Value.Y - origin.Y),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Posições salvas só são reutilizadas se todas existirem e não houver sobreposição.</summary>
    private static bool UseStoredPositions(IReadOnlyList<LayoutRequest> monitors)
    {
        if (monitors.Any(m => m.X is null || m.Y is null))
            return false;

        for (var i = 0; i < monitors.Count; i++)
        for (var j = i + 1; j < monitors.Count; j++)
        {
            if (Overlaps(monitors[i], monitors[j]))
                return false;
        }

        return true;
    }

    private static bool Overlaps(LayoutRequest a, LayoutRequest b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width &&
        a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    /// <summary>Lado a lado, da esquerda para a direita, respeitando a ordem salva quando houver.</summary>
    private static Dictionary<string, LayoutPosition> ArrangeHorizontally(
        IReadOnlyList<LayoutRequest> monitors,
        LayoutRequest primary)
    {
        var ordered = monitors
            .Select((monitor, index) => (monitor, index))
            .OrderBy(item => item.monitor.X.HasValue ? 0 : 1)
            .ThenBy(item => item.monitor.X ?? 0)
            .ThenBy(item => item.index)
            .Select(item => item.monitor)
            .ToList();

        // Sem posições conhecidas, a principal vai à esquerda.
        if (monitors.All(m => m.X is null))
        {
            ordered.Remove(primary);
            ordered.Insert(0, primary);
        }

        var result = new Dictionary<string, LayoutPosition>(StringComparer.OrdinalIgnoreCase);
        var cursor = 0;
        foreach (var monitor in ordered)
        {
            result[monitor.MonitorId] = new LayoutPosition(cursor, 0);
            cursor += monitor.Width;
        }

        return result;
    }
}
