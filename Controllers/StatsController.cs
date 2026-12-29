using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/stats")]
public class StatsController : ControllerBase
{
    private readonly IStatsRepository _repository;

    public StatsController(IStatsRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    [RequireRole(Role.Tester)]
    public async Task<ActionResult<AnimalStats>> Get()
    {
        var cancellationToken = ControllerContext.HttpContext?.RequestAborted ?? CancellationToken.None;
        return Ok(await _repository.GetStatsAsync(cancellationToken));
    }
}