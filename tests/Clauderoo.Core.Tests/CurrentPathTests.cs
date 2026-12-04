namespace Clauderoo.Core.Tests;

public class CurrentPathTests
{
    private static string Expand(string s) => s.Replace("%USERPROFILE%", @"C:\Users\me", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Merge_MachineThenUser_LikeANewProcess()
    {
        var path = CurrentPath.Merge(@"C:\Windows;C:\Windows\System32", @"%USERPROFILE%\.local\bin", "", Expand);
        Assert.Equal(@"C:\Windows;C:\Windows\System32;C:\Users\me\.local\bin", path);
    }

    [Fact]
    public void Merge_KeepsEntriesOnlyThisProcessHas_AtTheEnd()
    {
        var path = CurrentPath.Merge(@"C:\Windows", @"C:\Users\me\.local\bin", @"C:\Windows;C:\extra\from\parent", Expand);
        Assert.Equal(@"C:\Windows;C:\Users\me\.local\bin;C:\extra\from\parent", path);
    }

    [Fact]
    public void Merge_DropsDuplicates_IgnoringCaseQuotesAndTrailingSlashes()
    {
        var path = CurrentPath.Merge(@"C:\Windows\;""C:\Tools""", @"c:\windows;C:\tools\", @"C:\WINDOWS", Expand);
        Assert.Equal(@"C:\Windows\;""C:\Tools""", path);
    }

    [Fact]
    public void Merge_MissingValues_AndEmptyEntries()
    {
        Assert.Equal(@"C:\a;C:\b", CurrentPath.Merge(null, @";C:\a;;", @"C:\b;", Expand));
        Assert.Equal("", CurrentPath.Merge(null, null, null, Expand));
    }
}
