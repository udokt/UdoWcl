namespace UdoWcl.MobileApp.Models;

public class FaqItem
{
    public int Id { get; set; }
    public int SortOrder { get; set; }
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public bool IsExpanded { get; set; }
}
