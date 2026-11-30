// ===========================================================================================================
// libphext-cs: The Fourth Root - Checksum conformance tests
// The pinned vectors are libphext-rs's own (src/test_lib.rs): the reference
// implementation's xxh3-128 outputs, asserted literally so the C# checksum can never
// drift from the Rust one - 0.6.2's checked scrolls and commit markers verify across
// implementations only because this holds.
// ===========================================================================================================

using Xunit;
using Phext;

namespace Phext.Tests;

public class ChecksumTests
{
    [Theory]
    [InlineData("", "99aa06d3014798d86001c324468d497f")]
    [InlineData("00000000000000000000", "7e79edd92a62a048e1cd24ffab542e34")]
    [InlineData("first scroll", "ba9d944e4967e29d48bae69ac2999699")]
    [InlineData("second scroll", "2fe1b2040314ac66f132dd3b4926157c")]
    [InlineData("second section", "fddb6916753b6f4e0b5281469134778b")]
    [InlineData("second chapter", "16ab5b1a0a997db95ec215a3bf2c57b3")]
    [InlineData("book 2", "0f20f79bf36f63e8fba25cc6765e2d0d")]
    [InlineData("volume 2", "7ead0c6fef43adb446fe3bda6fb0adc7")]
    [InlineData("collection 2", "78c12298931c6edede92962137a9280a")]
    [InlineData("series 2", "0f35100c84df601a490b7b63d7e8c0a8")]
    [InlineData("shelf 2", "3bbf7e67cb33d613a906bc5a3cbefd95")]
    [InlineData("library 2", "2e7fdd387196a8a2706ccb9ad6792bc3")]
    public void ChecksumMatchesTheReferenceVectors(string scroll, string expected)
    {
        Assert.Equal(expected, PhextEngine.Checksum(scroll));
    }
}
