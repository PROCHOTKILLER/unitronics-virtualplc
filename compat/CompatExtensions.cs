using System.Net.Sockets;

namespace Polyfills;

/// <summary>Members of .NET 10 that neither .NET Framework 4.8 nor the Polyfill package has.</summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// The members have the names and parameters of the originals, so the sources stay the same as on the test branch.
/// </remarks>
[Microsoft.CodeAnalysis.Embedded]
internal static class CompatExtensions
{
    extension(float)
    {
        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    extension(double)
    {
        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    extension(uint)
    {
        public static uint RotateLeft(uint value, int count) => (value << (count & 31)) | (value >> (-count & 31));
    }

    extension(string)
    {
        public static string Create(IFormatProvider? provider, FormattableString text) => text.ToString(provider);
    }

    extension(TcpListener listener)
    {
        /// <summary>Accepts a client; cancelling also stops the listener, because the pending accept cannot be ended otherwise.</summary>
        public async Task<TcpClient> AcceptTcpClientAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (cancellationToken.Register(static state => ((TcpListener)state!).Stop(), listener))
            {
                try
                {
                    return await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (cancellationToken.IsCancellationRequested
                    && ex is (ObjectDisposedException or SocketException or InvalidOperationException))
                {
                    throw new OperationCanceledException(ex.Message, ex, cancellationToken);
                }
            }
        }
    }
}
