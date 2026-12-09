using System.ComponentModel;
using System.Runtime.InteropServices;
using DisplayManager.Services;

namespace DisplayManager.Infrastructure;

/// <summary>
/// Interoperabilidade com a API CCD (Connecting and Configuring Displays) do Windows:
/// QueryDisplayConfig, DisplayConfigGetDeviceInfo e SetDisplayConfig.
/// </summary>
internal static class WindowsDisplayConfig
{
    private const uint QdcAllPaths = 0x00000001;
    private const uint QdcOnlyActivePaths = 0x00000002;

    private const uint SdcTopologyExtend = 0x00000004;
    private const uint SdcTopologySupplied = 0x00000010;
    private const uint SdcUseSuppliedDisplayConfig = 0x00000020;
    private const uint SdcValidate = 0x00000040;
    private const uint SdcApply = 0x00000080;
    private const uint SdcSaveToDatabase = 0x00000200;
    private const uint SdcAllowChanges = 0x00000400;
    private const uint SdcAllowPathOrderChanges = 0x00002000;

    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;
    private const uint DisplayConfigPathActive = 0x00000001;
    private const uint PathModeIndexInvalid = 0xFFFFFFFF;
    private const uint DeviceInfoGetSourceName = 1;
    private const uint DeviceInfoGetTargetName = 2;
    private const uint ModeInfoTypeSource = 1;
    private const uint TargetDeviceNameEdidIdsValid = 0x00000001;

    // ───────────────────────────── Leitura ─────────────────────────────

    /// <summary>
    /// Lista as telas conectadas: as ativas (com modo e posição) e as conectadas, porém desativadas.
    /// Uma tela inativa só é listada quando o driver informa o alvo como disponível e
    /// fornece um caminho de dispositivo (monitor realmente presente).
    /// </summary>
    internal static IReadOnlyList<MonitorSnapshot> GetConnectedMonitors()
    {
        var (paths, modes) = Query(QdcAllPaths);
        var targetNames = new Dictionary<(uint, int, uint), TargetDeviceName>();
        var monitors = new List<MonitorSnapshot>();
        var seenTargets = new HashSet<(uint, int, uint)>();

        // Caminhos ativos primeiro: são eles que carregam o modo atual.
        foreach (var path in paths.OrderByDescending(p => (p.Flags & DisplayConfigPathActive) != 0))
        {
            var key = TargetKey(path);
            if (seenTargets.Contains(key))
                continue;

            var isActive = (path.Flags & DisplayConfigPathActive) != 0;
            if (!isActive && path.TargetInfo.TargetAvailable == 0)
                continue;

            var target = GetTargetName(path, targetNames);
            var devicePath = NullTerminated(target.MonitorDevicePath);
            if (!isActive && string.IsNullOrWhiteSpace(devicePath))
                continue;

            seenTargets.Add(key);
            var stableId = BuildMonitorId(path, devicePath);
            var isEdidValid = (target.Flags & TargetDeviceNameEdidIdsValid) != 0;
            var friendlyName = NullTerminated(target.MonitorFriendlyDeviceName);

            if (isActive)
            {
                var gdiName = GetSourceGdiName(path);
                var sourceMode = GetSourceMode(modes, path.SourceInfo.ModeInfoIndex);
                monitors.Add(new MonitorSnapshot(
                    stableId,
                    string.IsNullOrWhiteSpace(friendlyName) ? gdiName : friendlyName,
                    gdiName,
                    IsActive: true,
                    checked((int)(sourceMode?.Width ?? 0)),
                    checked((int)(sourceMode?.Height ?? 0)),
                    sourceMode?.Position.X ?? 0,
                    sourceMode?.Position.Y ?? 0,
                    IsPrimary: sourceMode is { Position.X: 0, Position.Y: 0 },
                    GetRefreshRate(path.TargetInfo.RefreshRate),
                    isEdidValid ? DecodeManufacturer(target.EdidManufactureId) : null,
                    isEdidValid ? $"0x{target.EdidProductCodeId:X4}" : null));
            }
            else
            {
                monitors.Add(new MonitorSnapshot(
                    stableId,
                    string.IsNullOrWhiteSpace(friendlyName) ? "Tela desativada" : friendlyName,
                    string.Empty,
                    IsActive: false,
                    0, 0, 0, 0,
                    IsPrimary: false,
                    null,
                    isEdidValid ? DecodeManufacturer(target.EdidManufactureId) : null,
                    isEdidValid ? $"0x{target.EdidProductCodeId:X4}" : null));
            }
        }

        // Garante no máximo uma tela principal mesmo com caminhos clonados.
        var primaryFound = false;
        for (var i = 0; i < monitors.Count; i++)
        {
            if (!monitors[i].IsPrimary)
                continue;
            if (primaryFound)
                monitors[i] = monitors[i] with { IsPrimary = false };
            primaryFound = true;
        }

        return monitors;
    }

    // ─────────────────────────── Backup / restauração ───────────────────────────

    /// <summary>Captura a configuração ativa atual (caminhos e modos) para restauração posterior.</summary>
    internal static DisplayConfigBackup CaptureActiveConfiguration()
    {
        var (paths, modes) = Query(QdcOnlyActivePaths);
        return new DisplayConfigBackup(paths, modes);
    }

    /// <summary>Restaura uma configuração capturada. Se falhar, estende todas as telas como último recurso.</summary>
    internal static void Restore(DisplayConfigBackup backup)
    {
        const uint flags = SdcApply | SdcUseSuppliedDisplayConfig | SdcSaveToDatabase | SdcAllowChanges;
        var result = SetDisplayConfig(
            (uint)backup.Paths.Length, backup.Paths,
            (uint)backup.Modes.Length, backup.Modes.Length == 0 ? null : backup.Modes,
            flags);

        if (result == ErrorSuccess)
            return;

        ExtendAllDisplays();
        throw new Win32Exception(result,
            "Não foi possível restaurar a configuração anterior; as telas foram estendidas como recuperação.");
    }

    /// <summary>Recuperação de emergência: ativa todas as telas conectadas no modo "Estender".</summary>
    internal static void ExtendAllDisplays()
    {
        ThrowIfFailed(SetDisplayConfig(0, null, 0, null, SdcApply | SdcTopologyExtend | SdcSaveToDatabase | SdcAllowChanges),
            "SetDisplayConfig (estender)");
    }

    // ───────────────────────────── Topologia ─────────────────────────────

    /// <summary>
    /// Ativa exatamente as telas indicadas (modo estendido, uma origem por tela) e desativa as demais.
    /// Os modos ficam a cargo do Windows; resolução, posição e tela principal são ajustadas depois.
    /// </summary>
    /// <returns><c>true</c> se a topologia foi alterada; <c>false</c> se já estava correta.</returns>
    internal static bool ApplyTopology(IReadOnlyCollection<string> enabledMonitorIds)
    {
        var plan = PlanTopology(enabledMonitorIds);
        if (!plan.ChangeNeeded)
            return false;

        var paths = plan.Paths;
        if (SetDisplayConfig((uint)paths.Length, paths, 0, null, SuppliedFlags | SdcValidate) == ErrorSuccess)
        {
            ThrowIfFailed(SetDisplayConfig((uint)paths.Length, paths, 0, null, SuppliedFlags | SdcApply),
                "SetDisplayConfig (aplicar topologia)");
            return true;
        }

        // 2ª tentativa: topologia fornecida, com modos vindos do banco de dados do Windows.
        var fallback = SetDisplayConfig((uint)paths.Length, paths, 0, null, TopologyFlags | SdcValidate);
        if (fallback != ErrorSuccess)
            throw new Win32Exception(fallback,
                "O Windows rejeitou a combinação de telas deste perfil (a validação falhou; nada foi alterado).");

        ThrowIfFailed(SetDisplayConfig((uint)paths.Length, paths, 0, null, TopologyFlags | SdcApply),
            "SetDisplayConfig (aplicar topologia)");
        return true;
    }

    /// <summary>
    /// Pergunta ao driver se a topologia seria aceita, sem aplicar nada (SDC_VALIDATE).
    /// Retorna 0 quando válida ou o código de erro Win32.
    /// </summary>
    internal static int ValidateTopology(IReadOnlyCollection<string> enabledMonitorIds)
    {
        var plan = PlanTopology(enabledMonitorIds);
        var result = SetDisplayConfig((uint)plan.Paths.Length, plan.Paths, 0, null, SuppliedFlags | SdcValidate);
        return result == ErrorSuccess
            ? result
            : SetDisplayConfig((uint)plan.Paths.Length, plan.Paths, 0, null, TopologyFlags | SdcValidate);
    }

    // Configuração fornecida, permitindo ao Windows escolher os modos.
    private const uint SuppliedFlags = SdcUseSuppliedDisplayConfig | SdcAllowChanges | SdcSaveToDatabase;
    private const uint TopologyFlags = SdcTopologySupplied | SdcAllowPathOrderChanges;

    internal sealed record TopologyPlan(DisplayConfigPathInfo[] Paths, bool ChangeNeeded);

    /// <summary>Monta o conjunto de caminhos ativos para as telas desejadas, sem tocar no sistema.</summary>
    internal static TopologyPlan PlanTopology(IReadOnlyCollection<string> enabledMonitorIds)
    {
        var (paths, _) = Query(QdcAllPaths);
        var targetNames = new Dictionary<(uint, int, uint), TargetDeviceName>();

        var candidates = new List<DisplayPathCandidate>(paths.Length);
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var isActive = (path.Flags & DisplayConfigPathActive) != 0;
            var available = path.TargetInfo.TargetAvailable != 0;
            string? monitorId = null;
            if (isActive || available)
            {
                var devicePath = NullTerminated(GetTargetName(path, targetNames).MonitorDevicePath);
                monitorId = isActive || !string.IsNullOrWhiteSpace(devicePath)
                    ? BuildMonitorId(path, devicePath)
                    : null;
            }

            candidates.Add(new DisplayPathCandidate(
                i,
                $"{path.TargetInfo.AdapterId.HighPart:X8}{path.TargetInfo.AdapterId.LowPart:X8}:{path.TargetInfo.Id}",
                $"{path.SourceInfo.AdapterId.HighPart:X8}{path.SourceInfo.AdapterId.LowPart:X8}:{path.SourceInfo.Id}",
                monitorId,
                isActive,
                available));
        }

        var selected = DisplayPathSelector.Select(candidates, enabledMonitorIds.ToList());
        var currentlyActive = candidates.Where(c => c.IsActive).Select(c => c.Index).ToHashSet();
        var changeNeeded = !currentlyActive.SetEquals(selected) || HasCloneGroups(candidates);

        var newPaths = selected.Select(index =>
        {
            var path = paths[index];
            path.Flags = DisplayConfigPathActive;
            path.SourceInfo.ModeInfoIndex = PathModeIndexInvalid;
            path.TargetInfo.ModeInfoIndex = PathModeIndexInvalid;
            return path;
        }).ToArray();

        return new TopologyPlan(newPaths, changeNeeded);
    }

    private static bool HasCloneGroups(IEnumerable<DisplayPathCandidate> candidates) =>
        candidates.Where(c => c.IsActive)
            .GroupBy(c => c.SourceKey)
            .Any(group => group.Count() > 1);

    // ───────────────────────────── Auxiliares ─────────────────────────────

    private static (DisplayConfigPathInfo[] Paths, DisplayConfigModeInfo[] Modes) Query(uint flags)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            ThrowIfFailed(GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount),
                "GetDisplayConfigBufferSizes");

            var paths = new DisplayConfigPathInfo[Math.Max(1, checked((int)pathCount))];
            var modes = new DisplayConfigModeInfo[Math.Max(1, checked((int)modeCount))];
            var actualPathCount = (uint)paths.Length;
            var actualModeCount = (uint)modes.Length;

            var result = QueryDisplayConfig(flags, ref actualPathCount, paths, ref actualModeCount, modes, IntPtr.Zero);
            if (result == ErrorInsufficientBuffer)
                continue;

            ThrowIfFailed(result, "QueryDisplayConfig");
            Array.Resize(ref paths, checked((int)actualPathCount));
            Array.Resize(ref modes, checked((int)actualModeCount));
            return (paths, modes);
        }

        throw new InvalidOperationException("A configuração de telas mudou repetidamente durante a consulta.");
    }

    private static (uint, int, uint) TargetKey(DisplayConfigPathInfo path) =>
        (path.TargetInfo.AdapterId.LowPart, path.TargetInfo.AdapterId.HighPart, path.TargetInfo.Id);

    private static string BuildMonitorId(DisplayConfigPathInfo path, string devicePath) =>
        string.IsNullOrWhiteSpace(devicePath)
            ? $"{path.TargetInfo.AdapterId.HighPart:X8}:{path.TargetInfo.AdapterId.LowPart:X8}:{path.TargetInfo.Id}"
            : devicePath;

    private static TargetDeviceName GetTargetName(
        DisplayConfigPathInfo path,
        Dictionary<(uint, int, uint), TargetDeviceName> cache)
    {
        var key = TargetKey(path);
        if (cache.TryGetValue(key, out var cached))
            return cached;

        var targetName = new TargetDeviceName
        {
            MonitorFriendlyDeviceName = string.Empty,
            MonitorDevicePath = string.Empty,
            Header = new DeviceInfoHeader
            {
                Type = DeviceInfoGetTargetName,
                Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
                AdapterId = path.TargetInfo.AdapterId,
                Id = path.TargetInfo.Id
            }
        };

        if (DisplayConfigGetDeviceInfo(ref targetName) != ErrorSuccess)
        {
            targetName.MonitorFriendlyDeviceName = string.Empty;
            targetName.MonitorDevicePath = string.Empty;
            targetName.Flags = 0;
        }

        cache[key] = targetName;
        return targetName;
    }

    private static string GetSourceGdiName(DisplayConfigPathInfo path)
    {
        var sourceName = new SourceDeviceName
        {
            ViewGdiDeviceName = string.Empty,
            Header = new DeviceInfoHeader
            {
                Type = DeviceInfoGetSourceName,
                Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                AdapterId = path.SourceInfo.AdapterId,
                Id = path.SourceInfo.Id
            }
        };
        ThrowIfFailed(DisplayConfigGetDeviceInfo(ref sourceName), "DisplayConfigGetDeviceInfo (origem)");
        return NullTerminated(sourceName.ViewGdiDeviceName);
    }

    private static SourceMode? GetSourceMode(DisplayConfigModeInfo[] modes, uint modeIndex)
    {
        if (modeIndex == PathModeIndexInvalid || modeIndex >= modes.Length)
            return null;

        var mode = modes[modeIndex];
        return mode.InfoType == ModeInfoTypeSource ? mode.Data.SourceMode : null;
    }

    private static double? GetRefreshRate(Rational refreshRate) =>
        refreshRate.Denominator == 0 ? null : (double)refreshRate.Numerator / refreshRate.Denominator;

    private static string DecodeManufacturer(ushort manufacturerId)
    {
        // O EDID armazena o código PnP em big-endian.
        var id = (ushort)((manufacturerId >> 8) | (manufacturerId << 8));
        var characters = new[]
        {
            (char)(((id >> 10) & 0x1F) + 64),
            (char)(((id >> 5) & 0x1F) + 64),
            (char)((id & 0x1F) + 64)
        };
        return characters.All(c => c is >= 'A' and <= 'Z') ? new string(characters) : string.Empty;
    }

    private static string NullTerminated(string? value)
    {
        if (value is null)
            return string.Empty;
        var terminator = value.IndexOf('\0');
        return terminator < 0 ? value : value[..terminator];
    }

    private static void ThrowIfFailed(int result, string operation)
    {
        if (result != ErrorSuccess)
            throw new Win32Exception(result, $"{operation} falhou (código {result}).");
    }

    // ───────────────────────────── P/Invoke ─────────────────────────────

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements, [Out] DisplayConfigPathInfo[] pathArray,
        ref uint numModeInfoArrayElements, [Out] DisplayConfigModeInfo[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetDisplayConfig(
        uint numPathArrayElements, [In] DisplayConfigPathInfo[]? pathArray,
        uint numModeInfoArrayElements, [In] DisplayConfigModeInfo[]? modeInfoArray,
        uint flags);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName requestPacket);

    // Todas as estruturas abaixo são blittable para que os bytes (incluindo uniões) sejam
    // preservados sem alteração entre QueryDisplayConfig e SetDisplayConfig.

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public uint Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayConfigPathInfo
    {
        public DisplayConfigPathSourceInfo SourceInfo;
        public DisplayConfigPathTargetInfo TargetInfo;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayConfigPathSourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIndex;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayConfigPathTargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public Rational RefreshRate;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayConfigModeInfo
    {
        public uint InfoType;
        public uint Id;
        public Luid AdapterId;
        public DisplayConfigModeInfoUnion Data;
    }

    // A união tem 48 bytes (DISPLAYCONFIG_TARGET_MODE é o maior membro, alinhado a 8).
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    internal struct DisplayConfigModeInfoUnion
    {
        [FieldOffset(0)] public SourceMode SourceMode;
        [FieldOffset(0)] public ulong PixelRate; // força o alinhamento de 8 bytes do membro TargetMode
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SourceMode
    {
        public uint Width;
        public uint Height;
        public uint PixelFormat;
        public PointL Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PointL
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string MonitorDevicePath;
    }

    internal sealed record MonitorSnapshot(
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
        string? Model);

    /// <summary>Cópia opaca da configuração ativa, usada para desfazer uma aplicação.</summary>
    internal sealed class DisplayConfigBackup(DisplayConfigPathInfo[] paths, DisplayConfigModeInfo[] modes)
    {
        public DisplayConfigPathInfo[] Paths { get; } = paths;
        public DisplayConfigModeInfo[] Modes { get; } = modes;
    }
}
