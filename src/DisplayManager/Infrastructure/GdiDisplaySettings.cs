using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DisplayManager.Infrastructure;

/// <summary>
/// Ajusta resolução, frequência, posição e tela principal das telas já ativas,
/// usando EnumDisplaySettings/ChangeDisplaySettingsEx em lote (CDS_NORESET + aplicação única).
/// </summary>
internal static class GdiDisplaySettings
{
    private const int EnumCurrentSettings = -1;
    private const uint DmPosition = 0x00000020;
    private const uint DmPelsWidth = 0x00080000;
    private const uint DmPelsHeight = 0x00100000;
    private const uint DmDisplayFrequency = 0x00400000;

    private const uint CdsUpdateRegistry = 0x00000001;
    private const uint CdsTest = 0x00000002;
    private const uint CdsSetPrimary = 0x00000010;
    private const uint CdsNoReset = 0x10000000;

    internal sealed record ModeRequest(
        string DeviceName,
        string DisplayName,
        int? Width,
        int? Height,
        double? RefreshRateHz,
        int X,
        int Y,
        bool IsPrimary);

    /// <summary>Aplica as solicitações em lote. Retorna avisos sobre ajustes não suportados.</summary>
    internal static IReadOnlyList<string> Apply(IReadOnlyList<ModeRequest> requests)
    {
        var warnings = new List<string>();
        var staged = new List<(ModeRequest Request, DevMode Mode)>();

        foreach (var request in requests.OrderByDescending(r => r.IsPrimary))
        {
            var current = GetCurrentMode(request.DeviceName);
            var mode = current;
            mode.Fields = DmPosition;
            mode.PositionX = request.X;
            mode.PositionY = request.Y;

            var wantsSize = request.Width is > 0 && request.Height is > 0;
            var width = wantsSize ? (uint)request.Width!.Value : current.PelsWidth;
            var height = wantsSize ? (uint)request.Height!.Value : current.PelsHeight;
            var wantsHz = request.RefreshRateHz is > 0;

            var sizeChanged = width != current.PelsWidth || height != current.PelsHeight;
            var hzChanged = wantsHz && Math.Abs(request.RefreshRateHz!.Value - current.DisplayFrequency) >= 1;

            if (sizeChanged || hzChanged)
            {
                var supported = GetModes(request.DeviceName)
                    .Where(m => m.PelsWidth == width && m.PelsHeight == height && m.BitsPerPel == current.BitsPerPel)
                    .ToList();

                if (supported.Count == 0)
                {
                    warnings.Add($"{request.DisplayName}: a resolução {width} × {height} não é suportada; a atual foi mantida.");
                }
                else
                {
                    var targetHz = wantsHz ? request.RefreshRateHz!.Value : current.DisplayFrequency;
                    var best = supported
                        .OrderBy(m => Math.Abs(m.DisplayFrequency - targetHz))
                        .ThenByDescending(m => m.DisplayFrequency)
                        .First();

                    if (wantsHz && Math.Abs(best.DisplayFrequency - request.RefreshRateHz!.Value) >= 1)
                        warnings.Add($"{request.DisplayName}: {request.RefreshRateHz:0.##} Hz indisponível; usando {best.DisplayFrequency} Hz.");

                    mode.PelsWidth = best.PelsWidth;
                    mode.PelsHeight = best.PelsHeight;
                    mode.DisplayFrequency = best.DisplayFrequency;
                    mode.Fields |= DmPelsWidth | DmPelsHeight | DmDisplayFrequency;
                }
            }

            var test = ChangeDisplaySettingsEx(request.DeviceName, ref mode, IntPtr.Zero, CdsTest, IntPtr.Zero);
            if (test != 0)
            {
                // Mantém a resolução atual e tenta apenas a posição.
                warnings.Add($"{request.DisplayName}: o modo solicitado foi recusado pelo driver ({Describe(test)}).");
                mode.PelsWidth = current.PelsWidth;
                mode.PelsHeight = current.PelsHeight;
                mode.DisplayFrequency = current.DisplayFrequency;
                mode.Fields = DmPosition;
            }

            staged.Add((request, mode));
        }

        foreach (var (request, mode) in staged)
        {
            var copy = mode;
            var flags = CdsUpdateRegistry | CdsNoReset | (request.IsPrimary ? CdsSetPrimary : 0);
            var result = ChangeDisplaySettingsEx(request.DeviceName, ref copy, IntPtr.Zero, flags, IntPtr.Zero);
            if (result != 0)
                throw new Win32Exception(
                    $"Não foi possível preparar a tela {request.DisplayName}: {Describe(result)}.");
        }

        var commit = ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        if (commit != 0)
            throw new Win32Exception($"O Windows não aplicou as novas posições/resoluções: {Describe(commit)}.");

        return warnings;
    }

    private static DevMode GetCurrentMode(string deviceName)
    {
        var mode = NewDevMode();
        if (!EnumDisplaySettings(deviceName, EnumCurrentSettings, ref mode))
            throw new InvalidOperationException($"Não foi possível ler o modo atual de {deviceName}.");
        return mode;
    }

    private static IEnumerable<DevMode> GetModes(string deviceName)
    {
        for (var index = 0; ; index++)
        {
            var mode = NewDevMode();
            if (!EnumDisplaySettings(deviceName, index, ref mode))
                yield break;
            yield return mode;
        }
    }

    private static DevMode NewDevMode() => new()
    {
        DeviceName = string.Empty,
        FormName = string.Empty,
        Size = (ushort)Marshal.SizeOf<DevMode>()
    };

    private static string Describe(int code) => code switch
    {
        1 => "reinicialização necessária",
        -1 => "falha do driver",
        -2 => "modo não suportado",
        -3 => "falha ao gravar no registro",
        -4 => "parâmetros inválidos",
        -5 => "parâmetros inválidos",
        -6 => "operação não suportada pelo driver",
        _ => $"código {code}"
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, IntPtr devMode, IntPtr hwnd, uint flags, IntPtr param);

    /// <summary>DEVMODEW (variante de vídeo), 220 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }
}
