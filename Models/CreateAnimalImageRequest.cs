using System.ComponentModel.DataAnnotations;

namespace AnimalDatabase.Api.Models;

public class CreateAnimalImageRequest : IValidatableObject
{
    [Required]
    [RegularExpression("^(male|female|baby|unspecified)$")]
    public string Kind { get; set; } = string.Empty;

    [Required] [MaxLength(500)] public string Url { get; set; } = string.Empty;

    [MaxLength(200)] public string? Caption { get; set; }

    [MaxLength(500)] public string? Attribution { get; set; }

    [MaxLength(500)] public string? SourcePageUrl { get; set; }

    [MaxLength(80)] public string? LicenseName { get; set; }

    [MaxLength(500)] public string? LicenseUrl { get; set; }

    public int? FocusX { get; set; }

    public int? FocusY { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if ((FocusX is null) != (FocusY is null)
            || FocusX is < 0 or > 100
            || FocusY is < 0 or > 100)
        {
            yield return new ValidationResult(
                "Photo focus point: set both values between 0 and 100, or neither.",
                [nameof(FocusX), nameof(FocusY)]);
        }

        if (!string.IsNullOrEmpty(Url) && !ImageUrlValidation.IsImageReference(Url))
        {
            yield return new ValidationResult(
                "Image link: use an https:// image link or an Openverse image ID.",
                [nameof(Url)]);
        }

        if (!string.IsNullOrEmpty(SourcePageUrl) && !ImageUrlValidation.IsHttpOrHttpsUrl(SourcePageUrl))
        {
            yield return new ValidationResult(
                "Image source page: only http:// or https:// links are allowed.",
                [nameof(SourcePageUrl)]);
        }

        if (!string.IsNullOrEmpty(LicenseUrl) && !ImageUrlValidation.IsHttpOrHttpsUrl(LicenseUrl))
        {
            yield return new ValidationResult(
                "Image licence: only http:// or https:// links are allowed.",
                [nameof(LicenseUrl)]);
        }
    }
}