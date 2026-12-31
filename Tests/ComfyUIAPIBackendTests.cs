using NUnit.Framework;
using SwarmUI.Builtin_ComfyUIBackend;

namespace Studio.Tests;

/// <summary>Tests configuration boundaries for externally managed ComfyUI instances.</summary>
[TestFixture]
public class ComfyUIAPIBackendTests
{
    [TestCase("http://localhost:8188", "http://localhost:8188")]
    [TestCase(" http://localhost:8188/ ", "http://localhost:8188")]
    [TestCase("https://comfy.example.test:8443", "https://comfy.example.test:8443")]
    [TestCase("https://studio.example.test/comfy/", "https://studio.example.test/comfy")]
    [TestCase("", "")]
    [TestCase(null, "")]
    public void NormalizeAddressAcceptsHttpEndpointsAndPreservesProxyPaths(string address, string expected)
    {
        Assert.That(ComfyUIAPIBackend.NormalizeAddress(address), Is.EqualTo(expected));
    }

    [TestCase("localhost:8188")]
    [TestCase("ftp://localhost:8188")]
    [TestCase("file:///tmp/comfy")]
    [TestCase("http://user:password@localhost:8188")]
    [TestCase("http://localhost:8188/?token=secret")]
    [TestCase("http://localhost:8188/#fragment")]
    [TestCase("http://")]
    public void NormalizeAddressRejectsInvalidOrAmbiguousEndpoints(string address)
    {
        Assert.Throws<ArgumentException>(() => ComfyUIAPIBackend.NormalizeAddress(address));
    }
}
