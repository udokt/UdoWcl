namespace UdoWcl.Web.Services;

/// <summary>
/// Scoped service that holds the "active company" context for the current session.
/// PlatformAdmin selects a company after login; Operators have it fixed from JWT.
/// </summary>
public class CompanyContext
{
    public int CompanyId { get; private set; } = 1;
    public string? CompanyName { get; private set; }
    public bool IsSet => CompanyId > 0;

    public event Action? OnChanged;

    public void Set(int companyId, string? companyName)
    {
        CompanyId   = companyId;
        CompanyName = companyName;
        OnChanged?.Invoke();
    }

    public void Clear()
    {
        CompanyId   = 0;
        CompanyName = null;
        OnChanged?.Invoke();
    }
}
