/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr Mimir Conformance Tests <https://www.github.com/Vanaheimr/MimirConformanceTests>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Diagnostics;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// One ssh -tt session that stays open: keys are sent when the test says,
    /// and what the terminal shows is collected - for tests that keep a session
    /// open while something is changed elsewhere.
    /// </summary>
    public sealed class SshTerminalSession : IAsyncDisposable
    {

        #region Data

        private readonly Process        process;
        private readonly StringBuilder  screen   = new();
        private readonly Object         padlock  = new();
        private readonly Task           reading;

        #endregion

        #region Properties

        /// <summary>What the terminal showed so far, without control sequences.</summary>
        public String  Screen
        {
            get { lock (padlock) return OpenSsh.WithoutEscapes(screen.ToString()); }
        }

        /// <summary>The exit code, once ssh has ended.</summary>
        public Int32?  ExitCode
            => process.HasExited ? process.ExitCode : null;

        #endregion

        #region Constructor(s)

        private SshTerminalSession(Process Process)
        {

            process = Process;

            reading = Task.Run(async () => {

                var buffer = new Char[4096];
                var stdout = process.StandardOutput;
                Int32 read;

                while ((read = await stdout.ReadAsync(buffer)) > 0)
                    lock (padlock)
                        screen.Append(buffer, 0, read);

            });

            // stderr is not the terminal; it is read so that ssh never blocks on it.
            _ = process.StandardError.ReadToEndAsync().ContinueWith(stderr => {
                    if (stderr.IsCompletedSuccessfully && stderr.Result.Length > 0)
                        lock (padlock)
                            screen.Append("\n[stderr] ").Append(stderr.Result);
                });

        }

        #endregion


        #region (static) Open(Arguments)

        /// <summary>
        /// Start ssh -tt with these arguments (from <see cref="OpenSsh.Arguments"/>,
        /// plus the host).
        /// </summary>
        public static SshTerminalSession Open(IEnumerable<String> Arguments)
        {

            var start = new ProcessStartInfo(OpenSsh.Ssh) {
                            RedirectStandardInput   = true,
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true,
                            UseShellExecute         = false,
                            StandardOutputEncoding  = Encoding.UTF8,
                            StandardErrorEncoding   = Encoding.UTF8
                        };

            start.ArgumentList.Add("-tt");

            foreach (var argument in Arguments)
                start.ArgumentList.Add(argument);

            return new SshTerminalSession(Process.Start(start) ?? throw new InvalidOperationException("Could not start ssh."));

        }

        #endregion

        #region SendAsync(Keys)

        public async Task SendAsync(String Keys)
        {
            await process.StandardInput.WriteAsync(Keys);
            await process.StandardInput.FlushAsync();
        }

        #endregion

        #region WaitForAsync(Text, Timeout)

        /// <summary>
        /// Wait until the terminal has shown the text; false when it has not
        /// within the time, or ssh ended without it.
        /// </summary>
        public async Task<Boolean> WaitForAsync(String Text, TimeSpan Timeout)
        {

            var until = DateTime.UtcNow + Timeout;

            while (DateTime.UtcNow < until)
            {

                if (Screen.Contains(Text, StringComparison.Ordinal))
                    return true;

                if (process.HasExited && reading.IsCompleted)
                    return Screen.Contains(Text, StringComparison.Ordinal);

                await Task.Delay(50);

            }

            return false;

        }

        #endregion

        #region WaitForExitAsync(Timeout)

        /// <summary>
        /// Wait until ssh has ended; false when it is still running after the time.
        /// </summary>
        public async Task<Boolean> WaitForExitAsync(TimeSpan Timeout)
        {
            try
            {
                await process.WaitForExitAsync().WaitAsync(Timeout);
                await reading.WaitAsync(TimeSpan.FromSeconds(5));
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }

            process.Dispose();

        }

        #endregion

    }

}
