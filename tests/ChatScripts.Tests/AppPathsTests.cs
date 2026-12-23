using ChatScripts.App.Infrastructure;

namespace ChatScripts.Tests;

public class AppPathsTests
{
    private const string Temp = @"C:\Users\op\AppData\Local\Temp\";

    [Theory]
    [InlineData(@"C:\Users\op\AppData\Local\Temp\Temp1_ChatScriptsApp-win-Portable.zip\current\", true)]   // Проводник
    [InlineData(@"C:\Users\op\AppData\Local\Temp\Temp3_ChatScripts.zip\", true)]
    [InlineData(@"C:\Users\op\AppData\Local\Temp\Rar$EXa1234.5678\current\", true)]                        // WinRAR
    [InlineData(@"C:\Users\op\AppData\Local\Temp\7zO8A2B1C3D\current\", true)]                               // 7-Zip
    [InlineData(@"C:\Users\op\Documents\ChatScripts\current\", false)]
    [InlineData(@"C:\Users\op\AppData\Local\ChatScriptsApp\current\", false)]
    [InlineData(@"C:\Users\op\AppData\Local\Temp\work\ChatScripts\", false)]                                 // обычная папка во временной
    public void Detects_start_from_unextracted_archive(string appDirectory, bool expected) =>
        Assert.Equal(expected, AppPaths.IsRunningFromArchive(appDirectory, Temp));
}
