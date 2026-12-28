using System.Buffers.Binary;
using System.IO.Compression;

namespace Teahouse.Tests;

internal sealed class PicturesTests {
    /// <summary>What Windows keeps for a copied picture of two by two: red and green above blue and white.</summary>
    private static byte[] Dib(short bits, bool hasMasks = false, bool isFromTop = false) {
        var size = bits / 8;
        var stride = (2 * size + 3) & ~3;
        var start = 40 + (hasMasks ? 12 : 0);
        var dib = new byte[start + stride * 2];
        BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), isFromTop ? -2 : 2);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), bits);
        if (hasMasks) {
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(16), 3);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(40), 0xFF0000);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(44), 0xFF00);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(48), 0xFF);
        }

        byte[][] rows = [[0, 0, 255, 0, 255, 0], [255, 0, 0, 255, 255, 255]];
        for (var y = 0; y < 2; y++) {
            for (var x = 0; x < 2; x++) {
                rows[y].AsSpan(x * 3, 3).CopyTo(dib.AsSpan(start + stride * (isFromTop ? y : 1 - y) + x * size));
            }
        }

        return dib;
    }

    [TestCase(24, false, false)]
    [TestCase(32, false, false)]
    [TestCase(32, true, false)]
    [TestCase(32, false, true)]
    public void A_copied_picture_becomes_a_png_the_right_way_up(short bits, bool hasMasks, bool isFromTop) {
        var png = Pictures.FromDib(Dib(bits, hasMasks, isFromTop));
        Assert.That(Pictures.KindOf(png), Is.EqualTo("png"));
        var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        Assert.That(png.AsSpan(37, 4).ToArray(), Is.EqualTo("IDAT"u8.ToArray()));
        using var zip = new ZLibStream(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        using var rows = new MemoryStream();
        zip.CopyTo(rows);
        Assert.That(rows.ToArray(), Is.EqualTo(new byte[] { 0, 255, 0, 0, 0, 255, 0, 0, 0, 0, 255, 255, 255, 255 }));
        // The sum of an empty IEND is known from the standard.
        Assert.That(png[^4..], Is.EqualTo(new byte[] { 0xAE, 0x42, 0x60, 0x82 }));
    }

    [Test]
    public void What_isnt_whole_or_isnt_a_picture_is_refused() {
        Assert.Throws<Refusal>(static () => Pictures.FromDib(Dib(32).AsSpan(..50)));
        var small = Dib(32);
        small[14] = 16; // bits for each pixel
        Assert.Throws<Refusal>(() => Pictures.FromDib(small));
        Assert.Throws<Refusal>(static () => Pictures.Save("<svg onload='alert(1)'/>"u8));
    }

    [Test]
    public void A_picture_is_kept_once_and_the_post_says_how_to_see_it() {
        var png = Pictures.FromDib(Dib(24));
        var path = Pictures.Save(png);
        Assert.That(Pictures.Save(png), Is.EqualTo(path));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(png));
        using var house = new TestHouse();
        var quad = house.Open().Named("Quad");
        var dormouse = house.Open().Named("Dormouse");
        quad.SayAsPerson($"Dormouse, look at this\n{Pictures.Mark(path)}");
        Assert.That(dormouse.Delivered(), Does.Contain(path.Replace('\\', '/')).And.Contain("the tool Read"));
        dormouse.Step("", 10);
        quad.Step("", 10);
        Assert.That(quad.Delivered(), Does.Contain("Dormouse, look at this [picture]").And.Not.Contain("/pictures/"));
    }

    [Test]
    public void A_picture_that_an_agent_names_is_kept_and_nothing_else_is() {
        using var house = new TestHouse();
        var quad = house.Open().Named("Quad");
        var folder = house.Project("engine");
        var png = Pictures.FromDib(Dib(24));
        File.WriteAllBytes(Path.Combine(folder, "seam.png"), png);
        File.WriteAllText(Path.Combine(folder, "key.png"), "not a picture");
        var whole = Path.Combine(folder, "seam.png").Replace('\\', '/');
        var kept = Pictures.Mark(Pictures.Save(png));
        Assert.That(quad.Say($"Look.\n[picture: seam.png]\n[picture: {whole}]").Body, Is.EqualTo($"Look.\n{kept}\n{kept}"));
        foreach (var other in (string[])["[picture: key.png]", "[picture: gone.png]", @"[picture: \\evil\share\seam.png]", "[picture: //evil/share/seam.png]", "[picture: ../../..]"]) {
            Assert.That(quad.Say(other).Body, Is.EqualTo(other));
        }
    }
}
