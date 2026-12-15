using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public enum DinosaurCreateStatus
{
    Created,
    DuplicateScientificName
}

public sealed record DinosaurCreateResult(
    DinosaurCreateStatus Status,
    Dinosaur? Dinosaur,
    ScientificNameDuplicate? Duplicate = null);

public enum DinosaurWriteStatus
{
    NotFound,
    Forbidden,
    PhotosChanged,
    DuplicateScientificName,
    Updated
}

public sealed record DinosaurWriteResult(
    DinosaurWriteStatus Status,
    Dinosaur? Dinosaur,
    ScientificNameDuplicate? Duplicate = null);

public enum DinosaurDeleteStatus
{
    NotFound,
    Forbidden,
    Deleted
}

public sealed record DinosaurDeleteResult(DinosaurDeleteStatus Status);

public enum DinosaurReviewStatus
{
    NotFound,
    NotPending,
    Done
}

public sealed record DinosaurReviewResult(DinosaurReviewStatus Status);
