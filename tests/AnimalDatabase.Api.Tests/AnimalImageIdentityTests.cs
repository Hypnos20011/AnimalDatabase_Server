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

    [Fact]
    public void Openverse_references_are_always_new_photos()
    {
        const string url = "https://openverse.org/image/550e8400-e29b-41d4-a716-446655440000";

        Assert.True(AnimalImageIdentity.IsNew(url, [url]));
    }

    [Fact]
    public void iNaturalist_photo_sizes_and_allowed_hosts_share_the_same_identity()
    {
        const string storedUrl = "https://inaturalist-open-data.s3.amazonaws.com/photos/456/square.jpg";
        const string submittedUrl = "https://static.inaturalist.org/photos/456/large.jpg";

        Assert.Equal(new HashSet<string> { "inaturalist:456" }, AnimalImageIdentity.Keys(storedUrl));
        Assert.True(AnimalImageIdentity.Matches(submittedUrl, storedUrl));
        Assert.False(AnimalImageIdentity.IsNew(submittedUrl, [storedUrl]));
    }
}