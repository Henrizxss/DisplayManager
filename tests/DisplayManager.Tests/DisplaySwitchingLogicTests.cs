using DisplayManager.Services;

namespace DisplayManager.Tests;

/// <summary>Lógica de troca de telas que não depende de hardware.</summary>
public sealed class DisplaySwitchingLogicTests
{
    // Adaptador com 2 origens e 3 alvos (A ativo na origem 0, B ativo na origem 1, TV inativa).
    private static readonly DisplayPathCandidate[] ThreeTargets =
    [
        new(0, "A", "S0", "mon-a", IsActive: true, IsTargetAvailable: true),
        new(1, "B", "S1", "mon-b", IsActive: true, IsTargetAvailable: true),
        new(2, "A", "S1", "mon-a", false, true),
        new(3, "B", "S0", "mon-b", false, true),
        new(4, "TV", "S0", "tv", false, true),
        new(5, "TV", "S1", "tv", false, true),
    ];

    [Fact]
    public void SelectorKeepsCurrentlyActivePaths()
    {
        var selected = DisplayPathSelector.Select(ThreeTargets, ["mon-a", "mon-b"]);
        Assert.Equal(new[] { 0, 1 }, selected.Order());
    }

    [Fact]
    public void SelectorReusesFreedSourceWhenSwitchingToAnotherTarget()
    {
        // Desliga B e liga a TV: a TV precisa da origem S1, que B libera.
        var selected = DisplayPathSelector.Select(ThreeTargets, ["mon-a", "tv"]);
        Assert.Equal(new[] { 0, 5 }, selected.Order());
    }

    [Fact]
    public void SelectorReassignsSourcesWhenNeeded()
    {
        // A TV só aceita a origem S0, que está com A; A deve migrar para S1.
        DisplayPathCandidate[] candidates =
        [
            new(0, "A", "S0", "mon-a", true, true),
            new(1, "A", "S1", "mon-a", false, true),
            new(2, "TV", "S0", "tv", false, true),
        ];

        var selected = DisplayPathSelector.Select(candidates, ["tv", "mon-a"]);
        Assert.Equal(new[] { 1, 2 }, selected.Order());
    }

    [Fact]
    public void SelectorRejectsMoreDisplaysThanSources()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DisplayPathSelector.Select(ThreeTargets, ["mon-a", "mon-b", "tv"]));
        Assert.Contains("saídas suficientes", error.Message);
    }

    [Fact]
    public void SelectorRejectsDisconnectedDisplay()
    {
        DisplayPathCandidate[] candidates =
        [
            new(0, "A", "S0", "mon-a", true, true),
            new(1, "X", "S1", "gone", false, IsTargetAvailable: false),
        ];

        Assert.Throws<InvalidOperationException>(() => DisplayPathSelector.Select(candidates, ["gone"]));
    }

    [Fact]
    public void SelectorRequiresAtLeastOneDisplay() =>
        Assert.Throws<InvalidOperationException>(() => DisplayPathSelector.Select(ThreeTargets, []));

    [Fact]
    public void PlannerKeepsStoredLayoutAndMovesPrimaryToOrigin()
    {
        var layout = DisplayLayoutPlanner.Plan(
        [
            new LayoutRequest("left", 1920, 1080, 0, 0, IsPrimary: false),
            new LayoutRequest("right", 2560, 1440, 1920, -180, IsPrimary: true),
        ]);

        Assert.Equal(new LayoutPosition(0, 0), layout["right"]);
        Assert.Equal(new LayoutPosition(-1920, 180), layout["left"]);
    }

    [Fact]
    public void PlannerArrangesSideBySideWhenPositionsAreMissing()
    {
        var layout = DisplayLayoutPlanner.Plan(
        [
            new LayoutRequest("tv", 3840, 2160, null, null, IsPrimary: false),
            new LayoutRequest("main", 1920, 1080, null, null, IsPrimary: true),
        ]);

        Assert.Equal(new LayoutPosition(0, 0), layout["main"]);
        Assert.Equal(new LayoutPosition(1920, 0), layout["tv"]);
    }

    [Fact]
    public void PlannerFallsBackWhenStoredPositionsOverlap()
    {
        // A resolução foi aumentada no perfil e agora as telas se sobrepõem.
        var layout = DisplayLayoutPlanner.Plan(
        [
            new LayoutRequest("a", 2560, 1440, 0, 0, IsPrimary: true),
            new LayoutRequest("b", 1920, 1080, 1920, 0, IsPrimary: false),
        ]);

        Assert.Equal(new LayoutPosition(0, 0), layout["a"]);
        Assert.Equal(new LayoutPosition(2560, 0), layout["b"]);
    }
}
