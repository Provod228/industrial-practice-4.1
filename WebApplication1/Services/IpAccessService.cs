using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;
using static WebApplication1.Services.ImportErrorHelper;

namespace WebApplication1.Services;

public class IpAccessService
{
    private const string SheetName = "IP-доступ";
    private readonly ApplicationDbContext _context;

    public IpAccessService(ApplicationDbContext context)
    {
        _context = context;
    }

    private static bool IsValidIPv4(string value)
    {
        // Исключаем сокращённые адреса и нестандартную запись октетов.
        return IPAddress.TryParse(value, out IPAddress? address)
            && address.AddressFamily == AddressFamily.InterNetwork
            && address.ToString() == value;
    }

    private static List<(int Row, IpAccess Rule)> Parsing(
        string filePath, ImportRun run, List<ImportError> errors)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet sheet = workbook.Worksheet(SheetName);
        List<(int Row, IpAccess Rule)> rules = new();
        HashSet<string> addresses = new();

        foreach (IXLRow row in sheet.RowsUsed())
        {
            int number = row.RowNumber();
            if (number < 5) continue;

            string Text(int column) => row.Cell(column).GetString().Trim();
            string ip = Text(2);
            string roleText = Text(3);
            string device = Text(4);
            string comment = Text(5);
            string ttl = Text(6);
            if (ip.Length + roleText.Length + device.Length + comment.Length + ttl.Length == 0)
                continue;

            run.TotalRows++;
            int before = errors.Count;
            void Error(string code, string message) =>
                AddError(errors, SheetName, number, ip, code, message);

            if (!IsValidIPv4(ip))
                Error("INVALID_IP", "Укажите IPv4 в формате 192.168.1.10.");

            Role? role = roleText switch
            {
                "Администратор" => Role.Administrator,
                "Клиент" => Role.Client,
                "Запрещён" or "Запрещен" => Role.Forbidden,
                _ => null
            };
            if (role == null)
                Error("INVALID_ROLE", "Неизвестная роль доступа.");

            int? ttlHours = null;
            if (ttl is not ("" or "—" or "–" or "-"))
            {
                if (!int.TryParse(ttl, NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
                    || hours <= 0 || hours > (DateTimeOffset.MaxValue - run.StartedAt).TotalHours)
                    Error("INVALID_TTL", "TTL должен быть положительным целым числом часов или прочерком.");
                else
                    ttlHours = hours;
            }

            if (errors.Count != before || role == null) continue;
            if (!addresses.Add(ip))
            {
                Error("DUPLICATE_IP", $"IP-адрес {ip} повторяется в файле.");
                continue;
            }

            rules.Add((number, new IpAccess
            {
                IpAddress = ip,
                UserRole = role.Value,
                Device = device,
                Comment = comment,
                TtlHours = ttlHours,
                ExpiresAt = ttlHours.HasValue ? run.StartedAt.AddHours(ttlHours.Value) : null
            }));
        }

        return rules;
    }

    public async Task<(int Saved, List<string> Errors)> ImportAsync(string filePath)
    {
        ImportRun run = new()
        {
            FileName = Path.GetFileName(filePath),
            StartedAt = DateTimeOffset.UtcNow
        };
        List<ImportError> errors = new();
        List<(int Row, IpAccess Rule)> rows = Parsing(filePath, run, errors);
        string[] ips = rows.Select(r => r.Rule.IpAddress).ToArray();

        await using var transaction = await _context.Database.BeginTransactionAsync();
        // Два параллельных импорта не должны добавить один и тот же адрес.
        await _context.Database.ExecuteSqlRawAsync(
            """LOCK TABLE "IpAccesses" IN SHARE ROW EXCLUSIVE MODE""");

        HashSet<string> existing = (await _context.IpAccesses
            .Where(r => ips.Contains(r.IpAddress))
            .Select(r => r.IpAddress)
            .ToListAsync()).ToHashSet();

        List<IpAccess> toSave = new();
        foreach (var (row, rule) in rows)
        {
            if (existing.Contains(rule.IpAddress))
            {
                AddError(errors, SheetName, row, rule.IpAddress, "EXISTING_IP",
                    $"Правило для {rule.IpAddress} уже есть в БД.");
                continue;
            }
            toSave.Add(rule);
        }

        run.SucceededRows = toSave.Count;
        run.FailedRows = run.TotalRows - toSave.Count;
        run.FinishedAt = DateTimeOffset.UtcNow;
        foreach (ImportError error in errors) error.ImportRunId = run.Id;

        _context.IpAccesses.AddRange(toSave);
        _context.ImportRuns.Add(run);
        _context.ImportErrors.AddRange(errors);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        List<string> messages = errors.OrderBy(e => e.RowNumber)
            .Select(e => $"Строка {e.RowNumber}: {e.Message}").ToList();
        return (toSave.Count, messages);
    }
}
