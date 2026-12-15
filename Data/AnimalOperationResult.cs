using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public enum AnimalCreateStatus
{
    Created,
    DuplicateScientificName
}

public sealed record ScientificNameDuplicate(int Id, string? CommonName, string ScientificName, string Status);

public sealed record AnimalCreateResult(
    AnimalCreateStatus Status,
    Animal? Animal,
    ScientificNameDuplicate? Duplicate = null);

public enum AnimalWriteStatus
{
    NotFound,
    Forbidden,
    PhotosChanged,
    DuplicateScientificName,
    Updated
}

public sealed record AnimalWriteResult(
    AnimalWriteStatus Status,
    Animal? Animal,
    ScientificNameDuplicate? Duplicate = null);

public enum AnimalDeleteStatus
{
    NotFound,
    Forbidden,
    Deleted
}

public sealed record AnimalDeleteResult(AnimalDeleteStatus Status);

public enum AnimalReviewStatus
{
    NotFound,
    NotPending,
    Done
}

public sealed record AnimalReviewResult(AnimalReviewStatus Status);