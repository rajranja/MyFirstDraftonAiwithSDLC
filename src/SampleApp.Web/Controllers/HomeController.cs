using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Web.Models;

namespace SampleApp.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    // Anonymous: error pages must render for visitors who are not signed in.
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = RequestId() });
    }

    /// <summary>Target of the status-code pages middleware; the original status code is preserved on the response.</summary>
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Status(int code)
    {
        var model = code switch
        {
            404 => new ErrorViewModel { StatusCode = 404, Heading = "Page not found", Message = "The page you requested could not be found." },
            403 => new ErrorViewModel { StatusCode = 403, Heading = "Access denied", Message = "You do not have permission to view this page." },
            _ => new ErrorViewModel { StatusCode = code, Heading = "Something went wrong", Message = "The request could not be completed." },
        };
        model.RequestId = RequestId();
        return View("Error", model);
    }

    private string RequestId() => Activity.Current?.Id ?? HttpContext.TraceIdentifier;
}
