using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class AnimalImageIdentityTests
{
    [Fact]
    public void Wikimedia_thumbnail_sizes_and_tracking_parameters_do_not_change_identity()
    {
        var storedUrl = "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a0/Animal.jpg/1280px-Animal.jpg";
        var submittedUrl = "https://upload.wikimedia.org/wikipedia/commons/thumb/a/a0/Animal.jpg/320px-Animal.jpg?utm_source=form";

        Assert.True(AnimalImageIdentity.Matches(submittedUrl, storedUrl));
        Assert.False(AnimalImageIdentity.IsNew(submittedUrl, [storedUrl]));
    }

    [Fact]
    public void Non_tracking_query_parameters_remain_part_of_image_identity()
    {
        Assert.True(AnimalImageIdentity.Matches(
            "https://images.example.com/photo.jpg?size=large&utm_campaign=form",
            "https://images.example.com/photo.jpg?size=large"));
        Assert.False(AnimalImageIdentity.Matches(
            "https://images.example.com/photo.jpg?size=small&utm_campaign=form",
            "https://images.example.com/photo.jpg?size=large"));
    }
}