using System.Diagnostics;
using System.Windows.Threading;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // A Background-priority DispatcherTimer alone cannot tell a slow timer
    // from a busy UI thread. Post no-op Input requests from a separate clock.
    private sealed class DispatcherProbe : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly Stopwatch _watch;
        private readonly Timer _timer;
        private readonly List<int> _input = [];
        private readonly List<int> _delay = [];
        private readonly Dictionary<DispatcherOperation, long> _operations = new();
        private long _last;
        private volatile bool _finished;
        private int _pending;

        public DispatcherProbe(Stopwatch watch)
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _watch = watch;
            _dispatcher.Hooks.OperationStarted += Started;
            _dispatcher.Hooks.OperationCompleted += Ended;
            _dispatcher.Hooks.OperationAborted += Ended;
            _last = _watch.ElapsedMilliseconds;
            _timer = new Timer(Request,null,20,25);
        }

        private void Request(object? state)
        {
            if (_finished || Interlocked.CompareExchange(ref _pending,1,0) != 0) return;
            long sent = _watch.ElapsedMilliseconds;
            long last = Interlocked.Exchange(ref _last,sent);
            _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (_finished) return;
                var received = _watch.ElapsedMilliseconds;
                _delay.Add((int)(sent-last));
                _input.Add((int)(received-sent));
                if (received-sent >= 120)
                    Console.WriteLine($"INPUT wait {sent}..{received}ms");
                Volatile.Write(ref _pending,0);
            }));
        }

        private void Started(object sender, DispatcherHookEventArgs e)
        {
            if (_dispatcher.CheckAccess()) _operations[e.Operation] = _watch.ElapsedMilliseconds;
        }

        private void Ended(object sender, DispatcherHookEventArgs e)
        {
            if (!_dispatcher.CheckAccess() || !_operations.Remove(e.Operation,out var start)) return;
            var end = _watch.ElapsedMilliseconds;
            if (end-start >= 110) Console.WriteLine($"DISPATCH {e.Operation.Priority} {start}..{end}ms");
        }

        public void Dispose()
        {
            _finished = true;
            _timer.Dispose();
            _dispatcher.Hooks.OperationStarted -= Started;
            _dispatcher.Hooks.OperationCompleted -= Ended;
            _dispatcher.Hooks.OperationAborted -= Ended;
            static int Percentile(List<int> data) =>
                data.Count == 0 ? -1 : data.Order().ElementAt((int)((data.Count - 1) * .95));
            Console.WriteLine($"INPUT samples={_input.Count} p95={Percentile(_input)}ms max={_input.DefaultIfEmpty(-1).Max()}ms request gap p95={Percentile(_delay)}ms max={_delay.DefaultIfEmpty(-1).Max()}ms");
        }
    }
}
