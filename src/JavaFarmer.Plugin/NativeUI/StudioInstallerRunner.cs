// Background Studio Installer Runner with Live Progress Reporting for JavaFarmer.Plugin
// Only needed if the mod is loaded outside the all-in-one single-.exe bundle (which already
// embeds portable VS Code + 14 extensions, RStudio + R + tidyverse, and Beekeeper Studio).
// Runs setup-studios.ps1 headlessly (no blank console window) and parses @@PROGRESS|pct|step lines
// so NativeStudioHost renders a real live 0%..100% native uGUI progress bar.
using System;
using System.Diagnostics;
using System.IO;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class StudioInstallerRunner : IDisposable
    {
        private readonly object gate = new object();
        private Process proc;
        private bool isRunning;
        private bool completedOk;
        private bool hasCompletedEvent;
        private float progress01;
        private string statusStep = "";
        private string lastError = "";

        public bool IsRunning { get { lock (gate) return isRunning; } }
        public float Progress01 { get { lock (gate) return progress01; } }
        public string StatusStep { get { lock (gate) return statusStep; } }
        public string LastError { get { lock (gate) return lastError; } }

        public bool ConsumeCompletion(out bool succeeded, out string error)
        {
            lock (gate)
            {
                if (!hasCompletedEvent)
                {
                    succeeded = false;
                    error = "";
                    return false;
                }
                hasCompletedEvent = false;
                succeeded = completedOk;
                error = lastError;
                return true;
            }
        }

        public bool Start(string scriptPath, out string message)
        {
            lock (gate)
            {
                if (isRunning)
                {
                    message = "Studio setup is already running.";
                    return true;
                }
            }

            if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
            {
                message = "setup-studios.ps1 not found at " + (scriptPath ?? "(null)");
                return false;
            }

            if (!Win32StudioEmbedder.IsWindowsPlatform)
            {
                message = "Automatic installer runs on Windows. On Linux/macOS run scripts/fetch-portable-studios.py.";
                return false;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -ForcePortableRStudio",
                    WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? ".",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (_, e) => OnOutputLine(e.Data);
                p.ErrorDataReceived += (_, e) => OnErrorLine(e.Data);
                p.Exited += (_, __) => OnProcessExited(p);

                lock (gate)
                {
                    proc = p;
                    isRunning = true;
                    completedOk = false;
                    hasCompletedEvent = false;
                    progress01 = 0.02f;
                    statusStep = "Starting portable studio setup (VS Code + 14 ext, RStudio + tidyverse, Beekeeper)...";
                    lastError = "";
                }

                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                message = "Installing portable studios with live progress...";
                return true;
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    isRunning = false;
                    lastError = ex.Message;
                }
                message = "Could not start installer: " + ex.Message;
                return false;
            }
        }

        private void OnOutputLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string trimmed = line.Trim();
            if (trimmed.StartsWith("@@PROGRESS|", StringComparison.Ordinal))
            {
                string[] parts = trimmed.Split(new[] { '|' }, 3);
                if (parts.Length >= 3)
                {
                    float pct = 0f;
                    float.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out pct);
                    lock (gate)
                    {
                        progress01 = Math.Max(0.02f, Math.Min(1f, pct / 100f));
                        statusStep = parts[2].Trim();
                    }
                    return;
                }
            }

            lock (gate)
            {
                if (trimmed.Length > 3 && trimmed.Length < 140)
                    statusStep = trimmed;
            }
        }

        private void OnErrorLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string trimmed = line.Trim();
            lock (gate)
            {
                if (string.IsNullOrEmpty(lastError) && trimmed.Length > 4)
                    lastError = trimmed.Length > 180 ? trimmed.Substring(0, 180) : trimmed;
            }
        }

        private void OnProcessExited(Process p)
        {
            int code = -1;
            try { code = p.ExitCode; } catch { }
            lock (gate)
            {
                isRunning = false;
                completedOk = code == 0;
                hasCompletedEvent = true;
                if (completedOk)
                {
                    progress01 = 1f;
                    statusStep = "Portable studios installed! Launching...";
                }
                else
                {
                    if (string.IsNullOrEmpty(lastError))
                        lastError = "Installer exited with code " + code;
                    statusStep = "Setup failed: " + lastError;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                try
                {
                    if (proc != null && !proc.HasExited)
                        proc.Kill();
                }
                catch { }
                try { proc?.Dispose(); } catch { }
                proc = null;
                isRunning = false;
            }
        }
    }
}
