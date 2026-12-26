using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SnipTen.Services;

internal sealed record RecorderWorkerStartPayload(VideoRecordingOptions Options, string OutputPath);

/// <summary>
/// Headless out-of-process host for NativeDxgiVideoRecorder invoked via `SnipTen.exe --record-worker &lt;parentPid&gt;`.
/// Runs without loading WPF or creating any UI windows; when recording finishes, process exit guarantees
/// Windows immediately reclaims 100% of D3D11, DXGI, NVENC, Media Foundation, and NVIDIA driver memory/handles.
/// </summary>
internal static class NativeRecorderWorkerHost
{
    public static int RunWorkerProcess(int parentPid)
    {
        // WinExe has no attached Win32 console handle (Console.InputEncoding throws IOException),
        // so read/write redirected stdin/stdout pipes directly with explicit UTF-8 streams.
        using var stdinReader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        using var stdoutWriter = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 1024, leaveOpen: true)
        {
            AutoFlush = true
        };

        void WriteLine(string line)
        {
            try { stdoutWriter.WriteLine(line); } catch { }
        }

        string? startLine;
        try
        {
            startLine = stdinReader.ReadLine();
        }
        catch
        {
            return 2;
        }

        if (string.IsNullOrWhiteSpace(startLine))
            return 2;

        RecorderWorkerStartPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RecorderWorkerStartPayload>(startLine);
        }
        catch (Exception ex)
        {
            WriteLine($"ERR|{SanitizeField(ex.Message)}");
            return 3;
        }

        if (payload == null || string.IsNullOrWhiteSpace(payload.OutputPath))
        {
            WriteLine("ERR|INVALID_PAYLOAD");
            return 3;
        }

        using var recorder = new NativeDxgiVideoRecorder(payload.Options, payload.OutputPath);
        if (!recorder.Start(out string? startErr))
        {
            WriteLine($"ERR|{SanitizeField(startErr ?? "START_FAILED")}");
            return 4;
        }

        WriteLine($"READY|{(recorder.IsUsingDirectNvEnc ? "1" : "0")}");

        // Parent watchdog: if parent tray app is killed unexpectedly, finalize cleanly so no orphan process lingers
        using var watchdogCts = new CancellationTokenSource();
        if (parentPid > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var parent = Process.GetProcessById(parentPid);
                    await parent.WaitForExitAsync(watchdogCts.Token);
                    if (!watchdogCts.IsCancellationRequested)
                    {
                        try { await recorder.StopAndFinalizeAsync(); } catch { }
                        Environment.Exit(0);
                    }
                }
                catch { }
            });
        }

        try
        {
            while (true)
            {
                string? cmd = stdinReader.ReadLine();
                if (cmd == null)
                {
                    // Stdin closed by parent
                    recorder.Cancel();
                    return 0;
                }

                if (cmd == "PAUSE")
                {
                    recorder.Pause();
                }
                else if (cmd == "RESUME")
                {
                    recorder.Resume();
                }
                else if (cmd.StartsWith("KEY|", StringComparison.Ordinal))
                {
                    recorder.RecordKeystroke(cmd[4..]);
                }
                else if (cmd == "CANCEL")
                {
                    recorder.Cancel();
                    WriteLine("DONE|0|0|0|CANCELLED");
                    return 0;
                }
                else if (cmd == "STOP")
                {
                    var res = recorder.StopAndFinalizeAsync().GetAwaiter().GetResult();
                    long durMs = (long)Math.Round(res.Duration.TotalMilliseconds);
                    WriteLine($"DONE|{(res.Success ? "1" : "0")}|{recorder.TotalVideoFramesWritten}|{durMs}|{SanitizeField(res.ErrorMessage ?? "")}");
                    return res.Success ? 0 : 1;
                }
            }
        }
        finally
        {
            watchdogCts.Cancel();
        }
    }

    private static string SanitizeField(string s) =>
        s.Replace('\r', ' ').Replace('\n', ' ').Replace('|', '/').Trim();
}

/// <summary>
/// Lightweight parent-side controller for the isolated `SnipTen.exe --record-worker` process.
/// </summary>
internal sealed class IsolatedNativeRecorderClient : IDisposable
{
    private readonly VideoRecordingOptions _options;
    private readonly string _outputPath;
    private readonly Stopwatch _activeTimer = new();
    private readonly object _ioLock = new();

    private Process? _worker;
    private StreamWriter? _stdin;
    private StreamReader? _stdout;
    private bool _isPaused;
    private bool _finalized;
    private bool _disposed;

    public bool IsUsingDirectNvEnc { get; private set; }
    public bool IsPaused => _isPaused;
    public TimeSpan Elapsed => _activeTimer.Elapsed;
    public string OutputPath => _outputPath;

    public IsolatedNativeRecorderClient(VideoRecordingOptions options, string outputPath)
    {
        _options = options;
        _outputPath = outputPath;
    }

    public static bool CanUseIsolatedWorker()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;
        string name = Path.GetFileName(exe);
        return name.StartsWith("SnipTen", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    public bool Start(out string? errorMessage)
    {
        errorMessage = null;
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            errorMessage = "WORKER_EXE_MISSING";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("--record-worker");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());

            _worker = Process.Start(psi);
            if (_worker == null)
            {
                errorMessage = "WORKER_START_FAILED";
                return false;
            }

            _stdin = _worker.StandardInput;
            _stdout = _worker.StandardOutput;

            string json = JsonSerializer.Serialize(new RecorderWorkerStartPayload(_options, _outputPath));
            _stdin.WriteLine(json);
            _stdin.Flush();

            var readTask = _stdout.ReadLineAsync();
            if (!readTask.Wait(4500))
            {
                KillWorkerQuietly();
                errorMessage = "WORKER_INIT_TIMEOUT";
                return false;
            }

            string? reply = readTask.Result;
            if (reply != null && reply.StartsWith("READY|", StringComparison.Ordinal))
            {
                IsUsingDirectNvEnc = reply.Length > 6 && reply[6] == '1';
                _activeTimer.Start();
                return true;
            }

            errorMessage = reply != null && reply.StartsWith("ERR|", StringComparison.Ordinal)
                ? reply[4..]
                : "WORKER_INIT_FAILED";
            KillWorkerQuietly();
            return false;
        }
        catch (Exception ex)
        {
            KillWorkerQuietly();
            errorMessage = ex.Message;
            return false;
        }
    }

    public void Pause()
    {
        if (_isPaused || _finalized || _disposed) return;
        _isPaused = true;
        _activeTimer.Stop();
        SendCommand("PAUSE");
    }

    public void Resume()
    {
        if (!_isPaused || _finalized || _disposed) return;
        _isPaused = false;
        SendCommand("RESUME");
        _activeTimer.Start();
    }

    public void RecordKeystroke(string label)
    {
        if (_isPaused || _finalized || _disposed || string.IsNullOrWhiteSpace(label)) return;
        string clean = label.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (clean.Length > 40) clean = clean[..40];
        SendCommand("KEY|" + clean);
    }

    public Task<VideoRecordingResult> StopAndFinalizeAsync()
    {
        return Task.Run(() =>
        {
            var duration = _activeTimer.Elapsed;
            _activeTimer.Stop();
            _finalized = true;

            try
            {
                SendCommand("STOP");
                string? doneLine = null;
                if (_stdout != null)
                {
                    var readTask = _stdout.ReadLineAsync();
                    if (readTask.Wait(8000))
                        doneLine = readTask.Result;
                }

                try { _worker?.WaitForExit(3000); } catch { }
                KillWorkerQuietly();

                if (doneLine != null && doneLine.StartsWith("DONE|", StringComparison.Ordinal))
                {
                    string[] parts = doneLine.Split('|');
                    bool ok = parts.Length > 1 && parts[1] == "1";
                    if (parts.Length > 3 && long.TryParse(parts[3], out long workerMs) && workerMs > 0)
                        duration = TimeSpan.FromMilliseconds(workerMs);
                    string? err = parts.Length > 4 && !string.IsNullOrWhiteSpace(parts[4]) ? parts[4] : null;
                    if (ok && File.Exists(_outputPath) && new FileInfo(_outputPath).Length >= 256)
                        return new VideoRecordingResult(true, _outputPath, duration);
                    return new VideoRecordingResult(false, null, duration, err ?? "WORKER_FINALIZE_FAILED");
                }

                if (File.Exists(_outputPath) && new FileInfo(_outputPath).Length >= 256)
                    return new VideoRecordingResult(true, _outputPath, duration);

                return new VideoRecordingResult(false, null, duration, "WORKER_NO_RESPONSE");
            }
            catch (Exception ex)
            {
                KillWorkerQuietly();
                return new VideoRecordingResult(false, null, duration, ex.Message);
            }
        });
    }

    public void Cancel()
    {
        if (_finalized) return;
        _finalized = true;
        _activeTimer.Stop();
        SendCommand("CANCEL");
        try { _worker?.WaitForExit(1500); } catch { }
        KillWorkerQuietly();
        try { if (File.Exists(_outputPath)) File.Delete(_outputPath); } catch { }
    }

    private void SendCommand(string line)
    {
        lock (_ioLock)
        {
            try
            {
                if (_stdin != null && _worker is { HasExited: false })
                {
                    _stdin.WriteLine(line);
                    _stdin.Flush();
                }
            }
            catch { }
        }
    }

    private void KillWorkerQuietly()
    {
        lock (_ioLock)
        {
            try { _stdin?.Dispose(); } catch { }
            try { _stdout?.Dispose(); } catch { }
            _stdin = null;
            _stdout = null;
            if (_worker != null)
            {
                try { if (!_worker.HasExited) _worker.Kill(); } catch { }
                try { _worker.Dispose(); } catch { }
                _worker = null;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_finalized) Cancel();
        else KillWorkerQuietly();
    }
}
