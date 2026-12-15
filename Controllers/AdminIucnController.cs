using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/iucn/backfill")]
[RequireRole(Role.Admin)]
public sealed class AdminIucnController : ControllerBase
{
    private readonly IIucnBackfill _backfill;

    public AdminIucnController(IIucnBackfill backfill)
    {
        _backfill = backfill;
    }

    [HttpGet]
    public async Task<ActionResult<IucnBackfillStatus>> Get(CancellationToken cancellationToken)
    {
        return Ok(await _backfill.GetStatusAsync(cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<IucnBackfillStatus>> Start([FromQuery] bool force,
        CancellationToken cancellationToken)
    {
        if (!_backfill.TokenConfigured)
        {
            return Conflict(await _backfill.GetStatusAsync(cancellationToken));
        }

        var started = _backfill.TryStart(force);
        var status = await _backfill.GetStatusAsync(cancellationToken);
        return StatusCode(started ? StatusCodes.Status202Accepted : StatusCodes.Status200OK, status);
    }
}