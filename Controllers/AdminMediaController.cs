using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services.Media;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin/media")]
[RequireRole(Role.Admin)]
public sealed class AdminMediaController : ControllerBase
{
    private readonly IImageMediaStore _store;
    private readonly IMediaQueue _queue;

    public AdminMediaController(IImageMediaStore store, IMediaQueue queue)
    {
        _store = store;
        _queue = queue;
    }

    [HttpGet]
    public async Task<ActionResult<ImageMediaSummary>> Get(CancellationToken cancellationToken)
    {
        return Ok(await _store.GetSummaryAsync(cancellationToken));
    }

    [HttpPost("retry-failed")]
    public async Task<IActionResult> RetryFailed(CancellationToken cancellationToken)
    {
        var count = await _store.RetryFailedAsync(cancellationToken);
        _queue.Notify();
        return Ok(new { requeued = count });
    }
}