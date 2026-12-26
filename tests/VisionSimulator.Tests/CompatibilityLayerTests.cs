using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Net;

namespace VisionSimulator.Tests;

/// <summary>Members added in the compat directory: they must behave like the originals of .NET 10.</summary>
public sealed class CompatibilityLayerTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [Fact]
    public void Process_Is32Bit()
    {
        // [WARNINGS AND CONSEQUENCES]
        // The Jet 4.0 provider exists only for 32-bit processes, and the x87 unit of the x86 compiler can round
        // differently, so the tests must run in the same kind of process as the program.
        Assert.False(Environment.Is64BitProcess);
    }

    [Fact]
    public async Task NetworkRead_WithoutData_EndsWhenCancelled()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var server = await listener.AcceptTcpClientAsync();
            using var stream = client.GetCancellableStream();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            var read = stream.ReadAsync(new byte[16], 0, 16, cancellation.Token);

            Assert.Same(read, await Task.WhenAny(read, Task.Delay(Limit)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Accept_WithoutClient_EndsWhenCancelled()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var accept = listener.AcceptTcpClientAsync(cancellation.Token);

        Assert.Same(accept, await Task.WhenAny(accept, Task.Delay(Limit)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => accept);
    }

    [Fact]
    public async Task PeriodicTimer_MergesTicksOfBusyConsumer()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        await Task.Delay(700);

        var clock = Stopwatch.StartNew();
        Assert.True(await timer.WaitForNextTickAsync());
        Assert.True(await timer.WaitForNextTickAsync());
        Assert.True(await timer.WaitForNextTickAsync());

        // Three stored ticks would return at once; only one is stored, so the third one is at least a period away.
        Assert.True(clock.ElapsedMilliseconds >= 150, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task PeriodicTimer_WaitEndsWhenDisposedOrCancelled()
    {
        var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await timer.WaitForNextTickAsync(cancellation.Token));

        var wait = timer.WaitForNextTickAsync().AsTask();
        timer.Dispose();

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(Limit)));
        Assert.False(await wait);
        Assert.False(await timer.WaitForNextTickAsync());
    }

    [Theory]
    [InlineData(@"profiles\a.json", @"C:\app\profiles\a.json")]
    [InlineData(@"..\a.json", @"C:\a.json")]
    [InlineData(@"D:\data\a.json", @"D:\data\a.json")]
    [InlineData(@"\data\a.json", @"C:\data\a.json")]
    [InlineData(@"\\server\share\a.json", @"\\server\share\a.json")]
    [InlineData("", @"C:\app")]
    public void FullPath_IsResolvedFromBaseDirectory(string path, string expected)
    {
        Assert.Equal(expected, Path.GetFullPath(path, @"C:\app"));
    }

    [Fact]
    public void FullPath_WithForbiddenCharacters_DoesNotThrow()
    {
        Assert.Equal(@"C:\app\a.json", Path.GetFullPath("a\"|.json", @"C:\app"));
    }

    [Fact]
    public void ArrayRange_CopiesSelectedElements()
    {
        int[] values = [1, 2, 3, 4, 5];

        Assert.Equal([2, 3], values[1..3]);
        Assert.Equal([4, 5], values[^2..]);
        Assert.Empty(values[5..]);
        Assert.Throws<ArgumentOutOfRangeException>(() => values[4..6]);
    }
}
