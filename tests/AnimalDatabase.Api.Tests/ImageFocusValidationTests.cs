using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class ImageFocusValidationTests
{
    [Theory]
    [InlineData(null, null, true)]
    [InlineData(0, 0, true)]
    [InlineData(100, 100, true)]
    [InlineData(50, null, false)]
    [InlineData(null, 50, false)]
    [InlineData(-1, 50, false)]
    [InlineData(101, 50, false)]
    [InlineData(50, 101, false)]
    public void Focus_coordinates_require_a_pair_in_the_zero_to_one_hundred_range(
        int? focusX,
        int? focusY,
        bool valid)
    {
        var image = new CreateAnimalImageRequest
        {
            Kind = "unspecified",
            Url = "https://upload.wikimedia.org/image.jpg",
            FocusX = focusX,
            FocusY = focusY
        };
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(image, new ValidationContext(image), results, true);

        if (valid)
        {
            Assert.Empty(results);
        }
        else
        {
            var result = Assert.Single(results);
            Assert.Equal("Photo focus point: set both values between 0 and 100, or neither.", result.ErrorMessage);
            Assert.Contains(nameof(CreateAnimalImageRequest.FocusX), result.MemberNames);
            Assert.Contains(nameof(CreateAnimalImageRequest.FocusY), result.MemberNames);
        }
    }
}