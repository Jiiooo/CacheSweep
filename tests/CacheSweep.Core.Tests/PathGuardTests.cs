using CacheSweep.Core.Cleaning;

namespace CacheSweep.Core.Tests;

// The guard only compares strings, so these paths never need to exist.
public sealed class PathGuardTests
{
    private static readonly PathGuard Guard = new(new ProtectedFolders
    {
        Windows = @"C:\Windows",
        UserProfile = @"C:\Users\me",
        Subtrees =
        [
            @"C:\Windows\System32", @"C:\Program Files", @"C:\Users\me\Documents",
            @"C:\Users\me\OneDrive", null
        ]
    });

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\a.tmp", @"C:\Users\me\AppData\Local\Temp")]
    [InlineData(@"C:\Windows\Temp\a.tmp", @"C:\Windows\Temp")]
    public void Allows_content_inside_the_target(string candidate, string target) =>
        Assert.True(Guard.IsDeletionAllowed(candidate, target));

    [Theory]
    [InlineData(@"C:\cache2\a", @"C:\cache")]
    [InlineData(@"C:\other\a", @"C:\cache")]
    [InlineData(@"C:\cache\..\other\a", @"C:\cache")]
    [InlineData(@"C:\cache", @"C:\cache")]
    [InlineData(@"relative\a", @"C:\cache")]
    public void Rejects_paths_outside_the_target(string candidate, string target) =>
        Assert.False(Guard.IsDeletionAllowed(candidate, target));

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\me")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32\drivers\a.sys")]
    [InlineData(@"c:\program files\App\a.dll")]
    [InlineData(@"C:\Users\me\Documents\report.docx")]
    [InlineData(@"C:\Users\me\Documents.\report.docx")]
    [InlineData(@"C:\Users\me\OneDrive\a")]
    [InlineData(@"C:\code\repo\.git\objects\ab")]
    [InlineData(@"\\?\C:\Users\me\Documents\a")]
    public void Protects_the_deny_list(string path) => Assert.True(Guard.IsProtected(path));

    [Fact]
    public void Deny_list_wins_over_a_rule_target() =>
        Assert.False(Guard.IsDeletionAllowed(@"C:\Users\me\Documents\a", @"C:\Users\me\Documents"));

    [Fact]
    public void A_file_target_may_be_deleted_only_when_allowed()
    {
        Assert.True(Guard.IsDeletionAllowed(@"C:\x\thumbcache_1.db", @"C:\x\thumbcache_1.db", allowTarget: true));
    }

    [Fact]
    public void System_folders_are_protected()
    {
        var guard = new PathGuard(ProtectedFolders.FromSystem());

        Assert.True(guard.IsProtected(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.True(guard.IsProtected(Environment.SystemDirectory));
    }
}
