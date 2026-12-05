using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace SecretSanta.ApiService.Controllers;

internal static class ControllerBaseExtensions
{
    public static IActionResult GameResult(this ControllerBase controller, Services.GameError? error) =>
        error is null ? controller.Ok() : controller.ApiError(error.StatusCode, error.Code);

    public static ObjectResult ApiError(this ControllerBase controller, int statusCode, string code) =>
        controller.StatusCode(statusCode, new ProblemDetails
        {
            Status = statusCode,
            Title = code,
            Extensions = { ["code"] = code }
        });

    public static bool TryGetCurrentUserId(this ControllerBase controller, out int userId)
    {
        var value = controller.User.FindFirstValue("uid");
        return int.TryParse(value, out userId) && userId > 0;
    }
}

