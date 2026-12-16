using Scp4Windows.Core;

namespace Scp4Windows.Tests;

public class LogTests
{
    [Fact]
    public void LogStartsANewFileWhenItGetsTooBig()
    {
        string dir = Path.Combine(Path.GetTempPath(), "scp4windows-log-test-" + Guid.NewGuid().ToString("N"));
        long limit = Log.MaxFileBytes;
        try
        {
            Log.MaxFileBytes = 2000;
            Log.Initialize(dir);
            for (int i = 0; i < 100; i++) Log.Info($"line {i}, with some text to fill the file up");

            var current = new FileInfo(Path.Combine(dir, "scp4windows.log"));
            Assert.True(current.Length <= 2000 + 500, $"log is {current.Length} bytes"); // at most one line over
            Assert.True(File.Exists(Path.Combine(dir, "scp4windows.log.old")));
        }
        finally
        {
            Log.MaxFileBytes = limit;
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // Another test may be logging into it at this moment; the temp folder gets cleaned up anyway.
            }
        }
    }
}
