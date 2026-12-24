using System.ComponentModel.DataAnnotations;

public record FaqItemDto(int Id, string Question, string Answer, int SortOrder, bool IsActive);

public class CreateFaqItemRequest
{
    public string Question { get; set; } = string.Empty;
    public string Answer   { get; set; } = string.Empty;
    public int    SortOrder { get; set; }
    public bool   IsActive  { get; set; } = true;
}

public class FaqFormModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Question is required.")]
    [MaxLength(500, ErrorMessage = "Question must be 500 characters or fewer.")]
    public string Question { get; set; } = string.Empty;

    [Required(ErrorMessage = "Answer is required.")]
    [MaxLength(4000, ErrorMessage = "Answer must be 4000 characters or fewer.")]
    public string Answer { get; set; } = string.Empty;

    [Range(0, 9999, ErrorMessage = "Sort order must be between 0 and 9999.")]
    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public static FaqFormModel FromDto(FaqItemDto dto) => new()
    {
        Id        = dto.Id,
        Question  = dto.Question,
        Answer    = dto.Answer,
        SortOrder = dto.SortOrder,
        IsActive  = dto.IsActive,
    };
}
