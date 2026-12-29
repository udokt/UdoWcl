namespace UdoWcl.Models.Enums;

/// <summary>Whether a receipt's stored lines add up to its total.</summary>
public enum ReceiptLinesStatus
{
    /// <summary>No lines were stored.</summary>
    None = 0,
    Reconciled = 1,
    Unreconciled = 2
}
