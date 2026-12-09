using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/iucn")]
public sealed class IucnController : ControllerBase
{
    private readonly IIucnBackfillStore _store;

    public IucnController(IIucnBackfillStore store)
    {
        _store = store;
    }

    [HttpGet("citation")]
    public async Task<ActionResult<IucnCitation>> GetCitation(CancellationToken cancellationToken)
    {
        var version = await _store.GetLatestRedListVersionAsync(cancellationToken);
        var citation = version is null
            ? null
            : $"IUCN {version.Split('-', 2)[0]}. IUCN Red List of Threatened Species. Version {version} <www.iucnredlist.org>";
        Response.Headers.CacheControl = "public, max-age=3600";
        return Ok(new IucnCitation(version, citation));
    }
}