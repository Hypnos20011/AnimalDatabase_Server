using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public enum ExtinctAnimalCreateStatus
{
    Created,
    DuplicateScientificName
}

public sealed record ExtinctAnimalCreateResult(
    ExtinctAnimalCreateStatus Status,
    ExtinctAnimal? ExtinctAnimal,
    ScientificNameDuplicate? Duplicate = null);

public enum ExtinctAnimalWriteStatus
{
    NotFound,
    Forbidden,
    PhotosChanged,
    DuplicateScientificName,
    Updated
}

public sealed record ExtinctAnimalWriteResult(
    ExtinctAnimalWriteStatus Status,
    ExtinctAnimal? ExtinctAnimal,
    ScientificNameDuplicate? Duplicate = null);

public enum ExtinctAnimalDeleteStatus
{
    NotFound,
    Forbidden,
    Deleted
}

public sealed record ExtinctAnimalDeleteResult(ExtinctAnimalDeleteStatus Status);

public enum ExtinctAnimalReviewStatus
{
    NotFound,
    NotPending,
    Done
}

public sealed record ExtinctAnimalReviewResult(ExtinctAnimalReviewStatus Status);
