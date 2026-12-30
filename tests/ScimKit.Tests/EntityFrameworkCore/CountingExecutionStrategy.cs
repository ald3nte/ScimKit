using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ScimKit.Tests.EntityFrameworkCore;

internal sealed class CountingExecutionStrategy : IExecutionStrategy
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public bool RetriesOnFailure => false;

    public void Reset() => Interlocked.Exchange(ref _calls, 0);

    public TResult Execute<TState, TResult>(
        TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        Interlocked.Increment(ref _calls);
        return operation(null!, state);
    }

    public Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return operation(null!, state, cancellationToken);
    }
}

internal sealed class CountingExecutionStrategyFactory : IExecutionStrategyFactory
{
    public static CountingExecutionStrategy Current { get; private set; } = new();

    public IExecutionStrategy Create()
    {
        Current = new CountingExecutionStrategy();
        return Current;
    }
}
