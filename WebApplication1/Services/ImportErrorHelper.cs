using WebApplication1.Models;

namespace WebApplication1.Services;

public static class ImportErrorHelper
{
    public static void AddError(List<ImportError> errors, string sheetName, int row, string id,
        string code, string message, bool aggregate = false)
    {
        errors.Add(new ImportError
        {
            SheetName = sheetName,
            RowNumber = row,
            RecordId = id,
            ErrorCode = code,
            ErrorType = aggregate ? "Aggregate" : "Row",
            Message = message
        });
    }
}
