using Microsoft.AspNetCore.Mvc;
using RoutePlanner.Models;

namespace RoutePlanner.Controllers;

public sealed class PlannerController(PlannerService planner) : Controller
{
    [HttpGet("/")]
    public IActionResult Index()
    {
        var example = new PlannerInput
        {
            Hubs = ["Karachi"], Start = "B001", End = "B002", Required = ["C0001", "C0002"]
        };
        return View("Index", planner.Plan(example));
    }

    [HttpPost("/")]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 10000)]
    public IActionResult Calculate(PlannerInput input)
    {
        if (!ModelState.IsValid)
            return View("Index", planner.Page(input, error: "Check that all amounts are valid numbers and each required field is filled."));

        try
        {
            return View("Index", planner.Plan(input));
        }
        catch (ArgumentException ex)
        {
            return View("Index", planner.Page(input, error: ex.Message));
        }
    }
}
