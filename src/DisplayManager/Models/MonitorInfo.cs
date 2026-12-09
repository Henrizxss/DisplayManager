namespace DisplayManager.Models;

public sealed record MonitorInfo(
    string Id,
    string Name,
    string DeviceName,
    bool IsActive,
    int Width,
    int Height,
    int PositionX,
    int PositionY,
    bool IsPrimary,
    double? RefreshRateHz,
    string? Manufacturer,
    string? Model)
{
    public string Resolution => IsActive ? $"{Width} × {Height}" : "Conectada, desativada";
    public string RefreshRateLabel => RefreshRateHz is > 0
        ? $"{RefreshRateHz:0.##} Hz"
        : IsActive ? "Frequência indisponível" : "—";
    public string ManufacturerModel => string.Join(" ", new[] { Manufacturer, Model }
        .Where(value => !string.IsNullOrWhiteSpace(value)));
    public string PrimaryLabel => IsPrimary ? "PRINCIPAL" : IsActive ? "SECUNDÁRIA" : "DESLIGADA";
    public string StatusLabel => IsActive ? "Ativa" : "Desativada";
}
