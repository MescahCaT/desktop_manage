using System;

namespace DeskRegions.Desktop;

public enum EditSessionMode
{
    None,
    Creating,
    Moving,
    Resizing
}

public sealed class EditSessionState
{
    public EditSessionMode Mode { get; private set; }
    public string? MonitorId { get; private set; }
    public Guid? RegionId { get; private set; }
    public bool IsActive => Mode != EditSessionMode.None;
    public event EventHandler? Changed;

    public void Begin(EditSessionMode mode, string monitorId, Guid? regionId = null)
    {
        Mode = mode;
        MonitorId = monitorId;
        RegionId = regionId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetMode(EditSessionMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void End()
    {
        Mode = EditSessionMode.None;
        MonitorId = null;
        RegionId = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
