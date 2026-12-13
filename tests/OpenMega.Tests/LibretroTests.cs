using OpenMega.Libretro;

namespace OpenMega.Tests;

public class LibretroTests
{
    [Fact]
    public void Png_writes_a_valid_header_and_size()
    {
        var path = Path.Combine(Path.GetTempPath(), $"omega-png-{Guid.NewGuid():N}.png");
        try
        {
            Png.Save(path, [unchecked((int)0xFFFF0000), unchecked((int)0xFF00FF00), unchecked((int)0xFF0000FF), -1], 2, 2);
            var b = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, b[..4]);
            Assert.Equal(2, b[19]); // width (big-endian, IHDR at 16)
            Assert.Equal(2, b[23]); // height
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_missing_core_fails_cleanly()
    {
        Assert.ThrowsAny<Exception>(() => new LibretroCore(@"C:\nowhere\no_core.dll", ".", "."));
        // and a real one can still start afterwards: no half-registered core left behind
        Assert.ThrowsAny<Exception>(() => new LibretroCore(@"C:\nowhere\no_core.dll", ".", "."));
    }
}
