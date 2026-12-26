using FluentAssertions;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void DataFolder_IsLocalAppData_WhenNotPackaged()
    {
        // テストはパッケージなしで動く
        PackageIdentity.GetCurrentFamilyName().Should().BeNull();
        AppPaths.IsPackaged.Should().BeFalse();
        AppPaths.DataFolder.Should().Be(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NoteBridge"));
    }
}
