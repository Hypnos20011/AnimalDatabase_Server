using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/image-licenses/backfill")]
[RequireRole(Role.Admin)]
public sealed class AdminImageLicensesController : ControllerBase
{
    private readonly IImageLicenseBackfill _backfill;

    public AdminImageLicensesController(IImageLicenseBackfill backfill)
    {
        _backfill = backfill;
    }

    [HttpGet]
    public async Task<ActionResult<ImageLicenseBackfillStatus>> Get(CancellationToken cancellationToken)
    {
        return Ok(await _backfill.GetStatusAsync(cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<ImageLicenseBackfillStatus>> Start(CancellationToken cancellationToken)
    {
        var started = _backfill.TryStart();
        var status = await _backfill.GetStatusAsync(cancellationToken);
        return StatusCode(started ? StatusCodes.Status202Accepted : StatusCodes.Status200OK, status);
    }
}