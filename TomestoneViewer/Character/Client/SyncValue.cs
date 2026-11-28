using System;
using System.Threading.Tasks;

namespace TomestoneViewer.Character.Client;

/// <summary>
/// Lazily computed value, shared between all callers.
/// Failed computations are not remembered, next call to Get will retry.
/// </summary>
internal class SyncValue<T>(Func<Task<T>> query)
{
    private readonly Func<Task<T>> query = query;
    private readonly object syncLock = new();

    private Task<T>? task;

    internal async Task<T> Get()
    {
        Task<T> taskLocalCopy;
        lock (this.syncLock)
        {
            taskLocalCopy = this.task ??= this.query();
        }

        try
        {
            return await taskLocalCopy;
        }
        catch
        {
            lock (this.syncLock)
            {
                if (this.task == taskLocalCopy)
                {
                    this.task = null;
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Returns true if value is already computed (without triggering computation).
    /// </summary>
    internal bool TryPeek(out T? value)
    {
        var taskLocalCopy = this.task;
        if (taskLocalCopy != null && taskLocalCopy.IsCompletedSuccessfully)
        {
            value = taskLocalCopy.Result;
            return true;
        }

        value = default;
        return false;
    }

    internal void Clear()
    {
        lock (this.syncLock)
        {
            this.task = null;
        }
    }
}
