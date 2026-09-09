using System.Windows.Input;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// WPF command adapter for asynchronous workflows. It prevents duplicate execution
/// while a workflow is active and keeps exceptions inside the command boundary.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _executeAsync;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private int _isExecuting;

    public AsyncRelayCommand(
        Func<Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onError = null)
        : this(
            _ => executeAsync(),
            canExecute,
            onError)
    {
    }

    public AsyncRelayCommand(
        Func<object?, Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onError = null)
    {
        _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
        _canExecute = canExecute;
        _onError = onError;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting => Volatile.Read(ref _isExecuting) == 1;

    public bool CanExecute(object? parameter)
        => !IsExecuting && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (Interlocked.CompareExchange(ref _isExecuting, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (_canExecute is not null && !_canExecute())
            {
                return;
            }

            RaiseCanExecuteChanged();
            await _executeAsync(parameter).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            try
            {
                if (_onError is not null)
                {
                    _onError(exception);
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine(exception);
                }
            }
            catch (Exception handlerException)
            {
                System.Diagnostics.Debug.WriteLine(handlerException);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isExecuting, 0);
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged()
        => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
