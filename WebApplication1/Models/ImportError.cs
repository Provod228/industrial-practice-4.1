namespace WebApplication1.Models;

public class ImportError
{
    public int Id { get; set; }
    public Guid ImportRunId { get; set; }
    public string SheetName { get; set; } = "";
    public int RowNumber { get; set; }
    public string? RecordId { get; set; }
    public string ErrorCode { get; set; } = "";
    public string ErrorType { get; set; } = "Row";
    public string Message { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}