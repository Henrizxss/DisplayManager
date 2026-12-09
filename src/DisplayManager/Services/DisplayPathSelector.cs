namespace DisplayManager.Services;

/// <summary>Um caminho origem → tela devolvido por QueryDisplayConfig(QDC_ALL_PATHS).</summary>
public sealed record DisplayPathCandidate(
    int Index,
    string TargetKey,
    string SourceKey,
    string? MonitorId,
    bool IsActive,
    bool IsTargetAvailable);

/// <summary>
/// Escolhe um caminho por tela desejada, cada um com uma origem exclusiva (modo estendido).
/// Preserva os caminhos já ativos sempre que possível para minimizar a reconfiguração.
/// </summary>
public static class DisplayPathSelector
{
    public static IReadOnlyList<int> Select(
        IReadOnlyList<DisplayPathCandidate> candidates,
        IReadOnlyList<string> desiredMonitorIds)
    {
        if (desiredMonitorIds.Count == 0)
            throw new InvalidOperationException("Ative ao menos uma tela no perfil.");

        var desired = desiredMonitorIds
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Opções por tela desejada: caminhos ativos primeiro, depois os demais na ordem do Windows.
        var options = new List<List<DisplayPathCandidate>>();
        foreach (var monitorId in desired)
        {
            var paths = candidates
                .Where(c => c.MonitorId is not null &&
                            string.Equals(c.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase) &&
                            (c.IsActive || c.IsTargetAvailable))
                .OrderByDescending(c => c.IsActive)
                .ThenBy(c => c.Index)
                .ToList();

            if (paths.Count == 0)
                throw new InvalidOperationException($"A tela \"{monitorId}\" não está conectada no momento.");

            options.Add(paths);
        }

        // Emparelhamento bipartido (tela → origem) com caminhos aumentantes.
        var sourceOwner = new Dictionary<string, int>(StringComparer.Ordinal);
        var chosen = new DisplayPathCandidate?[desired.Count];

        // Telas que já estão ativas são processadas primeiro, para manterem a origem atual.
        var order = Enumerable.Range(0, desired.Count)
            .OrderByDescending(i => options[i][0].IsActive)
            .ToList();

        foreach (var monitorIndex in order)
        {
            if (!TryAssign(monitorIndex, new HashSet<string>(StringComparer.Ordinal)))
                throw new InvalidOperationException(
                    "A placa de vídeo não possui saídas suficientes para ativar todas as telas deste perfil ao mesmo tempo.");
        }

        return chosen.Select(c => c!.Index).ToList();

        bool TryAssign(int monitorIndex, HashSet<string> visitedSources)
        {
            // Primeiro uma origem livre: só remaneja outras telas se for inevitável.
            foreach (var path in options[monitorIndex])
            {
                if (sourceOwner.ContainsKey(path.SourceKey) || visitedSources.Contains(path.SourceKey))
                    continue;

                sourceOwner[path.SourceKey] = monitorIndex;
                chosen[monitorIndex] = path;
                return true;
            }

            foreach (var path in options[monitorIndex])
            {
                if (!visitedSources.Add(path.SourceKey))
                    continue;

                if (!sourceOwner.TryGetValue(path.SourceKey, out var owner) ||
                    TryAssign(owner, visitedSources))
                {
                    sourceOwner[path.SourceKey] = monitorIndex;
                    chosen[monitorIndex] = path;
                    return true;
                }
            }

            return false;
        }
    }
}
