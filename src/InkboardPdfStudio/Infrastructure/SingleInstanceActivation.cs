using System.IO;
using System.IO.Pipes;
using System.Text;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 单实例激活：文件关联/二次启动时把命令行里的文档路径转发给已运行的主实例，
/// 由主实例直接打开并前置窗口，而不是再弹一个空窗口。
/// </summary>
public sealed class SingleInstanceActivation : IDisposable
{
    private const string MutexName = "Local\\InkboardPdfStudio.SingleInstance";
    private const string PipeName = "InkboardPdfStudio.Activation";
    private static readonly string[] SupportedExtensions = [".pdf", ".inkboard"];

    private readonly Mutex _mutex;
    private readonly bool _isPrimaryInstance;
    private CancellationTokenSource? _listenerCancellation;
    private Task? _listenerTask;

    public SingleInstanceActivation()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _isPrimaryInstance = createdNew;
    }

    public bool IsPrimaryInstance => _isPrimaryInstance;

    /// <summary>命令行参数中可打开的文档路径（按扩展名过滤，保持原顺序）。</summary>
    public static IReadOnlyList<string> GetSupportedDocumentPaths(IEnumerable<string>? arguments)
    {
        if (arguments is null)
        {
            return Array.Empty<string>();
        }

        var paths = new List<string>();
        foreach (var argument in arguments)
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                continue;
            }

            var extension = Path.GetExtension(argument);
            if (SupportedExtensions.Any(candidate => string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase)))
            {
                paths.Add(argument);
            }
        }

        return paths;
    }

    public void StartListener(Action<IReadOnlyList<string>> onFilesRequested)
    {
        if (!_isPrimaryInstance || _listenerTask is not null)
        {
            return;
        }

        _listenerCancellation = new CancellationTokenSource();
        var token = _listenerCancellation.Token;
        _listenerTask = Task.Run(() => ListenLoopAsync(onFilesRequested, token), token);
    }

    /// <summary>
    /// 把文档路径交给已在运行的主实例。成功返回 true；主实例不可达时返回 false，
    /// 调用方应退化为在本进程内直接打开。
    /// </summary>
    public static bool TryForward(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return true;
        }

        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeout: 2000);
            using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
            foreach (var path in paths)
            {
                writer.WriteLine(path);
            }

            client.WaitForPipeDrain();
            return true;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Forwarding activation files to the primary instance failed", exception);
            return false;
        }
    }

    private static async Task ListenLoopAsync(Action<IReadOnlyList<string>> onFilesRequested, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                var paths = new List<string>();
                using (var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true))
                {
                    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            paths.Add(line);
                        }
                    }
                }

                if (paths.Count > 0)
                {
                    onFilesRequested(paths);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                DebugLog.WriteException("Activation pipe listener failed", exception);
                try
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _listenerCancellation?.Cancel();
            _listenerTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // 退出阶段不阻塞。
        }
        finally
        {
            _listenerCancellation?.Dispose();
            if (_isPrimaryInstance)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                    // 已释放时忽略。
                }
            }

            _mutex.Dispose();
        }
    }
}
