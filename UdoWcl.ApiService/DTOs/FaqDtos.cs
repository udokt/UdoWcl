namespace UdoWcl.ApiService.DTOs;

public record FaqItemDto(int Id, string Question, string Answer, int SortOrder, bool IsActive);

public class CreateFaqItemRequest
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UpdateFaqItemRequest
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
