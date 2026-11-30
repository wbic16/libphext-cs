// ===========================================================================================================
// libphext-cs: The Fourth Root - Binary field tests (0.6.2)
// Ported from libphext-rs src/test_v062.rs (the binary field tests).
// ===========================================================================================================

using Xunit;
using Phext;

namespace Phext.Tests;

public class BinaryFieldTests
{
    [Fact]
    public void BinaryFieldRoundtripsArbitraryBytesOnOneLine()
    {
        var payloads = new List<byte[]>
        {
            Array.Empty<byte>(),
            System.Text.Encoding.UTF8.GetBytes("plain"),
            System.Text.Encoding.UTF8.GetBytes("line one\nline two"),
            new byte[] { 0x17, 0x1C, 0x00, 0xFF, 0x01 },
            Enumerable.Range(0, 1024).Select(i => (byte)(i % 251)).ToArray(),
        };
        foreach (byte[] payload in payloads)
        {
            string field = BinaryScroll.EncodeField(payload);
            Assert.DoesNotContain('\n', field);
            Assert.DoesNotContain(field, c => c == '\x01' || (c >= '\x17' && c <= '\x1F'));
            Assert.Equal(payload, BinaryScroll.DecodeField(field));
        }
    }

    [Fact]
    public void BinaryFieldRejectsPlainTextAndBadBase64()
    {
        Assert.Null(BinaryScroll.DecodeField("just text"));
        Assert.Null(BinaryScroll.DecodeField("phext-field:base64:!!!"));
        // a binary scroll is not a field
        Assert.Null(BinaryScroll.DecodeField("phext-binary:1:base64\nAAAA"));
    }
}
