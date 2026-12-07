using System.Net;
using System.Net.Sockets;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaUrlPolicyTests
{
    [Theory]
    [InlineData("https://upload.wikimedia.org/image.jpg")]
    [InlineData("https://THUMB.WIKIMEDIA.ORG/image.jpg")]
    public void Allows_exact_https_allowlisted_hosts_case_insensitively(string value)
    {
        var policy = new MediaUrlPolicy(new MediaSettings());

        policy.ValidateUri(new Uri(value));
    }

    [Theory]
    [InlineData("http://upload.wikimedia.org/image.jpg")]
    [InlineData("https://upload.wikimedia.org:444/image.jpg")]
    [InlineData("https://upload.wikimedia.org@evil.example/image.jpg")]
    [InlineData("https://upload.wikimedia.org.evil.example/image.jpg")]
    [InlineData("https://evilupload.wikimedia.org/image.jpg")]
    [InlineData("https://127.0.0.1/image.jpg")]
    [InlineData("https://[::1]/image.jpg")]
    public void Rejects_unsafe_urls_before_a_request_is_sent(string value)
    {
        var policy = new MediaUrlPolicy(new MediaSettings());

        Assert.Throws<MediaProcessingException>(() => policy.ValidateUri(new Uri(value)));
    }

    [Theory]
    [InlineData("0.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.168.1.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("100::1")]
    [InlineData("fc00::1")]
    [InlineData("fd00::1")]
    [InlineData("fe80::1")]
    [InlineData("fec0::1")]
    [InlineData("ff02::1")]
    [InlineData("2001:db8::1")]
    [InlineData("2001::1")]
    public void Rejects_restricted_ip_ranges(string value)
    {
        Assert.False(MediaUrlPolicy.IsPublicAddress(IPAddress.Parse(value)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("2001:4860:4860::8888")]
    public void Allows_public_ipv4_and_ipv6_addresses(string value)
    {
        Assert.True(MediaUrlPolicy.IsPublicAddress(IPAddress.Parse(value)));
    }

    [Fact]
    public async Task Rejects_dns_answers_if_any_address_is_restricted()
    {
        var policy = new MediaUrlPolicy(new MediaSettings(), (_, _) => Task.FromResult(new[]
        {
            IPAddress.Parse("8.8.8.8"),
            IPAddress.Parse("10.0.0.1")
        }));

        await Assert.ThrowsAsync<MediaProcessingException>(() =>
            policy.ResolvePublicAddressesAsync("upload.wikimedia.org", CancellationToken.None));
    }

    [Fact]
    public async Task Marks_dns_resolution_failures_as_transient()
    {
        var policy = new MediaUrlPolicy(new MediaSettings(), (_, _) =>
            throw new SocketException((int)SocketError.HostNotFound));

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() =>
            policy.ResolvePublicAddressesAsync("upload.wikimedia.org", CancellationToken.None));

        Assert.True(exception.Transient);
    }

    [Fact]
    public async Task Connect_rechecks_dns_and_rejects_a_rebinding_to_a_private_address()
    {
        var resolverCalls = 0;
        var connectCalls = 0;
        var settings = new MediaSettings();
        var policy = new MediaUrlPolicy(settings, (_, _) =>
        {
            resolverCalls++;
            return Task.FromResult(new[]
            {
                IPAddress.Parse(resolverCalls == 1 ? "8.8.8.8" : "10.0.0.1")
            });
        });
        var connector = new MediaSocketConnector(settings, policy, (_, _, _) =>
        {
            connectCalls++;
            return ValueTask.FromResult<Stream>(new MemoryStream());
        });
        var uri = new Uri("https://upload.wikimedia.org/image.jpg");
        policy.ValidateUri(uri);
        await policy.ResolvePublicAddressesAsync(uri.Host, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<MediaProcessingException>(() =>
            connector.ConnectAsync(uri.Host, 443, CancellationToken.None).AsTask());

        Assert.False(exception.Transient);
        Assert.Equal(2, resolverCalls);
        Assert.Equal(0, connectCalls);
    }

    [Fact]
    public async Task Connects_only_to_a_public_address_returned_by_dns()
    {
        var settings = new MediaSettings();
        var policy = new MediaUrlPolicy(settings, (_, _) =>
            Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        IPAddress? connectedAddress = null;
        var connector = new MediaSocketConnector(settings, policy, (address, _, _) =>
        {
            connectedAddress = address;
            return ValueTask.FromResult<Stream>(new MemoryStream());
        });

        await using var stream = await connector.ConnectAsync("upload.wikimedia.org", 443, CancellationToken.None);

        Assert.Equal(IPAddress.Parse("8.8.8.8"), connectedAddress);
    }
}