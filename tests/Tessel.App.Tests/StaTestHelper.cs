using System.Collections.Concurrent;
using System.IO.Packaging;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace Tessel.App.Tests;

/// <summary>
/// Executes WPF and ViewModel tests deterministically on a dedicated single-threaded apartment (STA)
/// thread with an initialized WPF <see cref="Application"/> and Obsidian theme resources, without
/// calling blocking <see cref="Window.ShowDialog"/> or <see cref="Dispatcher.Run"/>.
/// </summary>
internal static class StaTestHelper
{
    private static readonly BlockingCollection<Action> Queue = new();
    private static readonly Thread StaThread = StartStaThread();

    private static Thread StartStaThread()
    {
        var thread = new Thread(RunWorkerLoop)
        {
            Name = "Tessel.App.Tests.STA",
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    private static void RunWorkerLoop()
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        EnsureApplicationAndTheme();

        foreach (Action workItem in Queue.GetConsumingEnumerable())
        {
            workItem();
        }
    }

    private static void EnsureApplicationAndTheme()
    {
        // Ensure pack:// URI scheme is registered before loading XAML dictionaries
        if (!UriParser.IsKnownScheme("pack"))
        {
            _ = PackUriHelper.UriSchemePack;
        }

        if (Application.Current is null)
        {
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            });
        }
    }

    /// <summary>
    /// Runs a synchronous delegate on the shared STA thread and rethrows any exception cleanly.
    /// </summary>
    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Thread.CurrentThread == StaThread)
        {
            action();
            return;
        }

        ExceptionDispatchInfo? captured = null;
        using var done = new ManualResetEventSlim(false);

        Queue.Add(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                done.Set();
            }
        });

        done.Wait();
        captured?.Throw();
    }

    /// <summary>
    /// Runs an asynchronous delegate on the shared STA thread, pumping a bounded <see cref="DispatcherFrame"/>
    /// until the returned <see cref="Task"/> completes.
    /// </summary>
    public static Task RunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Thread.CurrentThread == StaThread)
        {
            return RunWithDispatcherFrameAsync(action);
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Queue.Add(() =>
        {
            try
            {
                RunWithDispatcherFrameAsync(action).GetAwaiter().GetResult();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }

    /// <summary>
    /// Flushes queued dispatcher work up to <see cref="DispatcherPriority.Background"/> on the STA thread.
    /// </summary>
    public static void FlushDispatcher()
    {
        Run(() =>
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        });
    }

    private static Task RunWithDispatcherFrameAsync(Func<Task> action)
    {
        Task task = action();
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            if (!task.IsCompleted)
            {
                Dispatcher.PushFrame(frame);
            }
        }

        task.GetAwaiter().GetResult();
        return Task.CompletedTask;
    }
}
