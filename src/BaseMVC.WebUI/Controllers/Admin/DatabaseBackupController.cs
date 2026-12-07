using System.Security.Claims;
using BaseMVC.Application.DatabaseBackups;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BaseMVC.WebUI.Controllers.Admin;

[Route("Admin/DatabaseBackup")]
[Authorize]
public sealed class DatabaseBackupController(ISender sender, IAuthorizationService authorization) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var canBackup = (await authorization.AuthorizeAsync(User, "Permissions.Database.Backup")).Succeeded;
        var canRestore = (await authorization.AuthorizeAsync(User, "Permissions.Database.Restore")).Succeeded;
        return canBackup || canRestore ? View("~/Views/Admin/DatabaseBackup/Index.cshtml") : Forbid();
    }

    [HttpPost("download")]
    [Authorize(Policy = "Permissions.Database.Backup")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Download(CancellationToken cancellationToken)
    {
        var stream = await sender.Send(new DownloadDatabaseBackupQuery(CurrentUserId()), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return File(stream, "application/vnd.sqlite3", $"basemvc-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");
    }

    [HttpPost("restore")]
    [DatabaseRestoreOperation]
    [Authorize(Policy = "Permissions.Database.Restore")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(1073741824)]
    [RequestFormLimits(MultipartBodyLengthLimit = 1073741824)]
    public async Task<IActionResult> Restore(IFormFile? database, CancellationToken cancellationToken)
    {
        if (database is null || database.Length == 0)
            return InvalidDatabase("Vui lòng chọn file cơ sở dữ liệu không rỗng.");

        await using var stream = database.OpenReadStream();
        var result = await sender.Send(new RestoreDatabaseCommand(stream, CurrentUserId()), cancellationToken);
        if (!result.Succeeded)
            return InvalidDatabase(result.Error!);

        ViewData["AuditFailed"] = result.AuditFailed;
        return View("~/Views/Admin/DatabaseBackup/RestoreResult.cshtml");
    }

    private string? CurrentUserId() =>
        User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private IActionResult InvalidDatabase(string error)
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        ViewData["Error"] = error;
        return View("~/Views/Admin/DatabaseBackup/Index.cshtml");
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class DatabaseRestoreOperationAttribute : Attribute;
