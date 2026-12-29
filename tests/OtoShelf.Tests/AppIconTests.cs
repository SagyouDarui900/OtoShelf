using OtoShelf;

namespace OtoShelf.Tests;

/// <summary>埋め込みアプリアイコン（課題2）のテスト。</summary>
public sealed class AppIconTests
{
    [Fact]
    public void EmbeddedAppIconResourceExistsAndLoads()
    {
        using var stream = typeof(UiControlHelpers).Assembly.GetManifestResourceStream("OtoShelf.Assets.OtoShelf.ico");
        Assert.NotNull(stream);
        using var icon = new Icon(stream!);
        Assert.True(icon.Width > 0);
        Assert.True(icon.Height > 0);
    }
}
