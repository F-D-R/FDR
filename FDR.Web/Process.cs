using FDR.Tools.Library;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FDR.Web
{
    public class DummyProcess
    {
        private readonly int run = new Random().Next(100, 999);

        public async Task Start(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            await Task.Run(() =>
            {
                int i = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    i++;
                    Console.WriteLine($"Process: {run}/{i}");
                    Thread.Sleep(1000);
                    if (i >= 100) break;
                }
            }, token);
        }
    }

    public class ProcessInfo
    {
        private static int lastId = 0;
        private readonly StringBuilder output = new();
        private int lineStart = 0;              // where the last line starts in the output
        private bool carriageReturn = false;    // the last character was a \r

        public ProcessInfo(Operation operation, CancellationTokenSource cancellationTokenSource)
        {
            Id = Interlocked.Increment(ref lastId);
            StartedAt = DateTime.Now;
            Operation = operation;
            CancellationTokenSource = cancellationTokenSource;
        }

        public int Id { get; }

        public Operation Operation { get; }

        public DateTime StartedAt { get; }

        public CancellationTokenSource? CancellationTokenSource { get; }

        public Task Task { get; set; } = Task.CompletedTask;

        public int PID { get; set; }

        // The output reader of the process writes the output while web requests read it, so both are locked.
        // As on the console, a \r without \n (e.g. after a progress percentage) lets the next text overwrite the line.
        public void AppendOutput(char[] buffer, int count)
        {
            lock (output)
            {
                for (int i = 0; i < count; i++)
                {
                    var c = buffer[i];

                    if (carriageReturn)
                    {
                        carriageReturn = false;
                        if (c != '\n') output.Length = lineStart;  // overwrite the line
                    }

                    if (c == '\r')
                        carriageReturn = true;
                    else if (c == '\n')
                    {
                        output.Append('\n');
                        lineStart = output.Length;
                    }
                    else
                        output.Append(c);
                }
            }
        }

        public string GetOutput()
        {
            lock (output) return output.ToString();
        }
    }

    public class Processes
    {
        private const string tmpKey = "tmp";

        // Several web requests can start, list and remove processes at the same time, so every access is locked
        private readonly List<ProcessInfo> list = new();

        public Processes() { }

        public int Count
        {
            get { lock (list) return list.Count; }
        }

        public List<ProcessInfo> GetAll()
        {
            lock (list) return new List<ProcessInfo>(list);
        }

        public ProcessInfo? Get(int id)
        {
            lock (list) return list.Find(p => p.Id == id);
        }

        public bool Remove(ProcessInfo process)
        {
            lock (list) return list.Remove(process);
        }

        public ProcessInfo Start(Operation operation, string? folder = null, string? reffolder = null, bool verbose = false, bool force = false, bool auto = false, bool noactions = false, ConfigPartBase? tmpConfig = null)
        {
            CancellationTokenSource tokenSource = new();
            tokenSource.Token.ThrowIfCancellationRequested();

            Process process = new();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                process.StartInfo.FileName = "FDR.exe";
            else
            {
                process.StartInfo.FileName = "dotnet";
                process.StartInfo.Arguments = "FDR.dll";
            }

            string param = string.Empty;
            switch (operation)
            {
                case Operation.Cleanup:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_cleanup} \"{folder}\"";
                    break;
                case Operation.Diff:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    ArgumentException.ThrowIfNullOrWhiteSpace(reffolder);
                    param += $" {Common.param_diff} \"{folder}\"";
                    param += $" {Common.param_reference} \"{reffolder}\"";
                    break;
                case Operation.Hash:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_hash} \"{folder}\"";
                    break;
                case Operation.Help:
                    param += $" {Common.param_help}";
                    break;
                case Operation.Import:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_import} \"{folder}\"";
                    break;
                case Operation.Rename:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_rename} \"{folder}\"";
                    break;
                case Operation.Resize:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_resize} \"{folder}\"";
                    break;
                case Operation.Verify:
                    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
                    param += $" {Common.param_verify} \"{folder}\"";
                    break;
                case Operation.Web:
                    param += $" {Common.param_web}";
                    break;
                default:
                    throw new NotImplementedException();
            }

            if (verbose) param += $" {Common.param_verbose}";
            if (force) param += $" {Common.param_force}";
            if (auto) param += $" {Common.param_auto}";
            if (noactions) param += $" {Common.param_noactions}";

            string? tmpFile = null;
            if (tmpConfig != null)
            {
                tmpFile = CreateTmpConfigFile(tmpConfig);
                Console.WriteLine($"Temporary config file: {tmpFile}");
                param += $" {Common.param_config} {tmpKey} {Common.param_configfile} \"{tmpFile}\"";
            }

            Console.WriteLine($"Arguments: {param}");
            process.StartInfo.Arguments += param;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardOutput = true;

            ProcessInfo info = new(operation, tokenSource);

            process.Exited += new EventHandler((sender, e) =>
            {
                if (!string.IsNullOrEmpty(tmpFile) && File.Exists(tmpFile))
                    File.Delete(tmpFile);
            });

            process.Start();

            // Read the raw output instead of lines, so a \r can overwrite the line like on the console
            var reading = Task.Run(async () =>
            {
                var buffer = new char[4096];
                int count;
                while ((count = await process.StandardOutput.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    Console.Write(buffer, 0, count);
                    info.AppendOutput(buffer, count);
                }
            });

            tokenSource.Token.Register(() => { process.Kill(); });

            // The process is running until it has exited and its output is read to the end
            info.Task = Task.WhenAll(process.WaitForExitAsync(), reading);
            info.PID = process.Id;
            lock (list) list.Add(info);

            return info;
        }

        public string? CreateTmpConfigFile(ConfigPartBase config)
        {
            AppConfig appConfig = new();
            var file = Path.GetTempFileName();

            if (config is ImportConfig importConfig)
                appConfig.ImportConfigs.Add(tmpKey, importConfig);
            else if (config is ResizeConfig resizeConfig)
                appConfig.ResizeConfigs.Add(tmpKey, resizeConfig);
            else if (config is MoveConfig moveConfig)
                appConfig.MoveConfigs.Add(tmpKey, moveConfig);
            else if (config is RenameConfig renameConfig)
                appConfig.RenameConfigs.Add(tmpKey, renameConfig);

            AppConfig.SaveToFile(appConfig, file);
            return file;
        }
    }
}
