using System.Diagnostics;

namespace CodeSail.Worker;

internal static class BuildProcess
{
    internal static async Task RunAsync(string executable, string[] arguments, string directory, string home,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo startInfo = new(executable) { WorkingDirectory = directory, UseShellExecute = false };
        // Do not pass the upload URL or platform environment to commands from the repository.
        startInfo.Environment.Clear();
        startInfo.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH");
        startInfo.Environment["HOME"] = home;
        startInfo.Environment["CI"] = "true";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start build process.");
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidDataException($"{executable} exited with code {process.ExitCode}.");
        }
    }
}
