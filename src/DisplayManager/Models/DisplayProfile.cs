using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DisplayManager.Models;

public sealed class DisplayProfile : INotifyPropertyChanged
{
    public Guid Id { get; set; } = Guid.NewGuid();
    private string _name = "Novo perfil";
    private string _description = "";

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string Description
    {
        get => _description;
        set => SetField(ref _description, value);
    }

    public ObservableCollection<MonitorProfileEntry> Monitors { get; set; } = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class MonitorProfileEntry
{
    public string MonitorId { get; set; } = "";
    public string MonitorName { get; set; } = "";
    public bool Enabled { get; set; }
    public bool Primary { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? RefreshRateHz { get; set; }
    public int? PositionX { get; set; }
    public int? PositionY { get; set; }
}
