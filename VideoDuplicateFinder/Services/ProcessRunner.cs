using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace VideoDuplicateFinder.Services;

internal static class ProcessRunner
{
    /// <summary>
    /// Executa um processo até o fim, encerrando-o em caso de cancelamento ou falha.
    /// </summary>
    public static async Task RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        Func<Stream, Task> readOutput,
        CancellationToken cancellationToken,
        Func<Stream, Task>? writeInput = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = writeInput is not null,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        await Task.Run(process.Start, CancellationToken.None).ConfigureAwait(false);
        ChildProcessJob.Add(process);
        try
        {
            // O computador continua responsivo durante conversões longas.
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // O processo já terminou.
        }

        using (cancellationToken.Register(() => Kill(process)))
        {
            var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var outputTask = KillOnFailureAsync(process, () => readOutput(process.StandardOutput.BaseStream));
            var inputTask = writeInput is null
                ? Task.CompletedTask
                : KillOnFailureAsync(process, () => WriteInputAsync(process, writeInput));

            Exception? failure = null;
            try
            {
                await Task.WhenAll(inputTask, outputTask).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            string error = (await errorTask.ConfigureAwait(false)).Trim();
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // Um pipe rompido é só consequência; a causa está na mensagem do processo.
            if (failure is not null && (failure is not IOException || error.Length == 0))
                throw new InvalidOperationException(failure.Message, failure);
            if (failure is not null || process.ExitCode != 0)
            {
                throw new InvalidOperationException(error.Length == 0
                    ? $"{Path.GetFileName(fileName)} encerrou com código {process.ExitCode}."
                    : error);
            }
        }
    }

    private static async Task WriteInputAsync(Process process, Func<Stream, Task> writeInput)
    {
        var input = process.StandardInput.BaseStream;
        await writeInput(input).ConfigureAwait(false);
        await input.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        input.Close();
    }

    private static async Task KillOnFailureAsync(Process process, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch
        {
            Kill(process);
            throw;
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            // O processo já terminou.
        }
    }
}
