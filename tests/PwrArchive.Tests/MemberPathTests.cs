namespace PwrArchive.Tests;

/// <summary>
/// The gate every stored entry name passes: the names that must never reach
/// the shell as paths (zip-slip, roots, drives) and the ones that pass with
/// their separators normalized.
/// </summary>
public sealed class MemberPathTests
{
    [Theory]
    [InlineData("readme.md", new[] { "readme.md" })]
    [InlineData("bin/tool.exe", new[] { "bin", "tool.exe" })]
    [InlineData("bin\\tool.exe", new[] { "bin", "tool.exe" })] // old Windows zip tools
    [InlineData("a/./b/c.txt", new[] { "a", "b", "c.txt" })]   // "." carries nothing
    [InlineData("dir/", new[] { "dir" })]
    public void Safe_names_split_into_segments(string entryName, string[] expected) =>
        Assert.Equal(expected, MemberPath.Split(entryName));

    [Theory]
    [InlineData("../escape.txt")]   // walks out: zip-slip
    [InlineData("a/../../out")]
    [InlineData("/etc/passwd")]     // rooted: the leading separator lies
    [InlineData("\\server\\share")] // and so does a rooted backslash path
    [InlineData("C:/windows/x")]    // a drive is a path on its own
    [InlineData("a/C:evil")]        // even one tucked mid-name (NTFS streams too)
    [InlineData("")]
    [InlineData("/")]
    [InlineData("./")]              // nothing usable left after cleaning
    public void Hostile_and_empty_names_are_rejected(string entryName) =>
        Assert.Null(MemberPath.Split(entryName));

    [Fact]
    public void Join_uses_the_containers_separator()
    {
        string[] segments = MemberPath.Split("deep/nested/file.bin")!;
        Assert.Equal("deep/nested/file.bin", MemberPath.Join(segments));
    }

    [Theory]
    [InlineData("/x", true)]
    [InlineData("\\x", true)]
    [InlineData("x", false)]
    [InlineData("", false)]
    public void The_rooted_tell_reads_the_first_byte(string entryName, bool expected) =>
        Assert.Equal(expected, MemberPath.IsRooted(entryName));
}
