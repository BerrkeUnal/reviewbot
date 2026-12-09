using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ReviewBot.Api.Controllers;

// contracts/API.md: hatalar application/problem+json ve kararlı bir
// errorCode alanı ile döner.
public static class ApiProblems
{
    public static ObjectResult Create(
        HttpContext context,
        int status,
        string title,
        string detail,
        string errorCode)
    {
        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = title,
            Status = status,
            Detail = detail,
            Instance = context.Request.Path
        };

        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["traceId"] =
            Activity.Current?.Id ?? context.TraceIdentifier;

        return new ObjectResult(problem)
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };
    }

    public static ObjectResult InvalidFilter(HttpContext context, string detail) =>
        Create(context, StatusCodes.Status400BadRequest,
            "Geçersiz filtre", detail, "invalid_filter");
}
