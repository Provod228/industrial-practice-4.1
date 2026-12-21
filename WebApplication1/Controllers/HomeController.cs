using Microsoft.AspNetCore.Mvc;
using WebApplication1.Models;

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
}