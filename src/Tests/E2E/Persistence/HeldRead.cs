using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace E2E;

/// <summary>Holds back the next read the test names, so that something can change while the handler waits for it</summary>
internal sealed class HeldRead : DbCommandInterceptor
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Func<string, bool>? _which;

    public async Task ReachedAsync(CancellationToken cancellationToken) =>
#pragma warning disable VSTHRD003 // completed by the interceptor
        await _reached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
#pragma warning restore VSTHRD003

    public void Hold(Func<string, bool> which) => _which = which;

    public void Release() => _release.TrySetResult();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (_which is { } which && which(command.CommandText) && Interlocked.CompareExchange(ref _which, null, which) == which)
        {
            _reached.SetResult();
#pragma warning disable VSTHRD003 // the test completes it
            await _release.Task;
#pragma warning restore VSTHRD003
        }

        return result;
    }
}
