using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace AudioFlow.Core.Interop;

/// <summary>
/// A dedicated MTA thread that owns all non-realtime Core Audio COM work (enumeration, activation,
/// Bluetooth control, engine supervision). Keeps COM off the WPF STA thread and serialises state changes.
/// </summary>
public sealed class ComThread : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private volatile bool _disposed;

    public ComThread(string name)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public bool IsCurrent => Thread.CurrentThread == _thread;

    private void Run()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex) { Diagnostics.Log.Error("Unhandled exception on " + _thread.Name, ex); }
        }
    }

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        if (IsCurrent)
        {
            try { return Task.FromResult(func()); } catch (Exception ex) { return Task.FromException<T>(ex); }
        }
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryPost(() =>
        {
            try { tcs.SetResult(func()); } catch (Exception ex) { tcs.SetException(ex); }
        })) tcs.SetException(new ObjectDisposedException(nameof(ComThread)));
        return tcs.Task;
    }

    public Task InvokeAsync(Action action) => InvokeAsync(() => { action(); return true; });

    public T Invoke<T>(Func<T> func) => IsCurrent ? func() : InvokeAsync(func).GetAwaiter().GetResult();
    public void Invoke(Action action) => Invoke(() => { action(); return true; });

    public bool TryPost(Action action)
    {
        if (_disposed) return false;
        try { _queue.Add(action); return true; } catch (InvalidOperationException) { return false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        if (!IsCurrent) _thread.Join(3000);
    }
}

internal static class Com
{
    public static void Release(object? o)
    {
        if (o != null && Marshal.IsComObject(o))
        {
            try { Marshal.ReleaseComObject(o); } catch { }
        }
    }
}
