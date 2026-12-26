using System.IO;
using System.Net.Sockets;
using System.Text;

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

    extension(string text)
    {
        // [WARNINGS AND CONSEQUENCES]
        // Replace of .NET Framework is always ordinal, so any other comparison must not pass silently.
        public string Replace(string oldValue, string? newValue, StringComparison comparison) =>
            comparison == StringComparison.Ordinal
                ? text.Replace(oldValue, newValue)
                : throw new NotSupportedException(comparison.ToString());
    }

    extension(StringBuilder builder)
    {
        public StringBuilder AppendLine(IFormatProvider? provider, FormattableString text) =>
            builder.AppendLine(text.ToString(provider));
    }

    extension(Path)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // Path of .NET Framework throws on characters that Windows does not allow in a path. They are left out here, so a
        // wrong path from the configuration ends with the "file not found" message of the caller.
        public static string GetFullPath(string path, string basePath)
        {
            var relative = string.Concat(path.Split(Path.GetInvalidPathChars()));
            var isRootOfDrive = relative.Length > 0 && relative[0] is '\\' or '/'
                && !(relative.Length > 1 && relative[1] is '\\' or '/');
            return Path.GetFullPath(isRootOfDrive
                ? Path.GetPathRoot(basePath) + relative.Substring(1)
                : Path.Combine(basePath, relative));
        }
    }

    extension(DateTimeOffset)
    {
        public static DateTimeOffset UnixEpoch => new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    extension(Array)
    {
        public static void Clear(Array array) => Array.Clear(array, 0, array.Length);
    }

    extension(Task task)
    {
        public bool IsCompletedSuccessfully => task.Status == TaskStatus.RanToCompletion;
    }

    extension(TimeSpan)
    {
        public static double operator /(TimeSpan left, TimeSpan right) => left.Ticks / (double)right.Ticks;

        public static TimeSpan operator *(TimeSpan value, double factor) =>
            TimeSpan.FromTicks(checked((long)Math.Round(value.Ticks * factor)));
    }

    public static bool SequenceEqual<T>(this ReadOnlySpan<T> span,ReadOnlySpan<T> other, IEqualityComparer<T>? comparer)
    {
        if (span.Length != other.Length)
        {
            return false;
        }

        comparer ??= EqualityComparer<T>.Default;
        for (var i = 0; i < span.Length; i++)
        {
            if (!comparer.Equals(span[i], other[i]))
            {
                return false;
            }
        }

        return true;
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
