namespace UdoWcl.Models.Enums;

/// <summary>What a company stores about the lines of each scanned receipt.</summary>
public enum LineCaptureMode
{
    /// <summary>No lines and no product names.</summary>
    Off = 0,
    /// <summary>Quantities and amounts only; product names are never stored.</summary>
    WithoutDescriptions = 1,
    /// <summary>Lines and product names.</summary>
    Full = 2
}
