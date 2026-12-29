namespace UdoWcl.Web.Models;

// Mirrors ReceiptLinesDto / ReceiptLineDto / LineCoverageDto / CompanyProductDto from the API.

public class ReceiptLinesModel
{
    public string? DocumentType { get; set; }
    public int? LineCount { get; set; }
    public string LinesStatus { get; set; } = "None";
    public List<ReceiptLineModel> Lines { get; set; } = [];
}

public class ReceiptLineModel
{
    public int LineNumber { get; set; }
    public string? ProductName { get; set; }
    public decimal Quantity { get; set; }
    public string? UnitCode { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatPercent { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal? GrossAmount { get; set; }
}

public class LineCoverageModel
{
    public string? Provider { get; set; }
    public int Receipts { get; set; }
    public int WithLines { get; set; }
    public int Reconciled { get; set; }
}

public class CompanyProductModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime FirstSeen { get; set; }
    public int LineCount { get; set; }
}
