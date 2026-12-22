using Microsoft.AspNetCore.Mvc;
using WebApplication1.Models;
using WebApplication1.Services;

namespace WebApplication1.Controllers;

public class HomeController : Controller
{
    // GET / — главная страница
    [HttpGet]
    public IActionResult Index()
    {
        var ip = HttpContext.Items["RealIp"]?.ToString() ?? "unknown";
        var role = (Role)(HttpContext.Items["UserRole"] ?? Role.Client);

        ViewBag.RealIp = ip;
        ViewBag.UserRole = role;

        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View();
    }
    
    public async Task<IActionResult> TestParser(
        [FromServices] DoctorService service,
        [FromServices] IWebHostEnvironment environment)
    {
        string filePath = Path.Combine(
            environment.ContentRootPath,
            "data.xlsx");

        (int Count, List<string> Errors) result = await service.ImportAsync(filePath);

        return Json(new
        {
            Count = result.Count,
            Errors = result.Errors
        });
    }
}