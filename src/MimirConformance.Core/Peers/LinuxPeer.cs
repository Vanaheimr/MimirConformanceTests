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
using System.Runtime.InteropServices;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// Runs shell commands where the Linux peers live: inside WSL when this
    /// process runs on Windows (the distribution MIMIR_WSL_DISTRO names, else
    /// the default one), directly when it runs on Linux - the Debian CI leg.
    /// A smaller sibling of the SSH suite's WslInterop, with its address
    /// probing for a Linux peer that has to reach a server in this process.
    /// </summary>
    public static class LinuxPeer
    {

        public static Boolean OnWindows
            => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        private static String? Distribution
            => Environment.GetEnvironmentVariable("MIMIR_WSL_DISTRO") is { Length: > 0 } name ? name : null;


        #region RunAsync(Script, Timeout)

        /// <summary>
        /// Run one script with /bin/sh in Linux and collect what it wrote.
        /// </summary>
        public static async Task<(Int32 ExitCode, String StdOut, String StdErr)> RunAsync(String    Script,
                                                                                          TimeSpan  Timeout)
        {

            var start = new ProcessStartInfo {
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true,
                            UseShellExecute         = false,
                            StandardOutputEncoding  = Encoding.UTF8,
                            StandardErrorEncoding   = Encoding.UTF8
                        };

            if (OnWindows)
            {
                start.FileName = "wsl.exe";
                if (Distribution is not null)
                {
                    start.ArgumentList.Add("-d");
                    start.ArgumentList.Add(Distribution);
                }
                // --exec, not "--": with "--" wsl.exe joins the words and hands
                // them to the login shell, which splits the script apart again.
                start.ArgumentList.Add("--exec");
                start.ArgumentList.Add("sh");
            }
            else
                start.FileName = "/bin/sh";

            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(Script);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + start.FileName);

            using var timeout = new CancellationTokenSource(Timeout);

            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError. ReadToEndAsync(timeout.Token);

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException($"'{Script}' did not finish within {Timeout}.");
            }

            // CR LF becomes LF; a lone CR stays, because progress output redraws
            // its line with it and only the text after the last one is final.
            return (process.ExitCode, (await stdout).Replace("\r\n", "\n"), (await stderr).Replace("\r\n", "\n"));

        }

        #endregion

        #region WhyUnavailable()

        /// <summary>
        /// Null when Linux commands can be run; otherwise why not, for Assert.Ignore.
        /// </summary>
        public static async Task<String?> WhyUnavailable()
        {

            try
            {

                var (exitCode, stdout, stderr) = await RunAsync("echo linux-peer-ok", TimeSpan.FromSeconds(60));

                return exitCode == 0 && stdout.Contains("linux-peer-ok")
                           ? null
                           : $"Linux is not reachable ({(OnWindows ? "WSL" : "/bin/sh")} answered {exitCode}: {stderr.Trim()})";

            }
            catch (Exception e)
            {
                return $"Linux is not reachable: {e.Message}" + (OnWindows ? " - is WSL installed?" : "");
            }

        }

        #endregion

        #region AddressForLinuxAsync()

        private static readonly SemaphoreSlim  addressLock = new (1, 1);
        private static          String?        address;
        private static          Boolean        addressProbed;

        /// <summary>
        /// The IPv4 address of this machine that Linux reaches, for a server
        /// in this process to listen on when a Linux peer is its client; null
        /// when there is none. On Linux that is the loopback. In WSL's
        /// mirrored network mode it is the loopback too; in its NAT mode it is
        /// Windows' side of the WSL switch - the default gateway in Linux -,
        /// which, unlike "any", leaves the server unreachable from the LAN.
        /// Every candidate is proven by a listener of its own that Linux has
        /// to reach, not by a test's server, which the probe connection would
        /// otherwise sit in the accept backlog of.
        /// </summary>
        public static async Task<String?> AddressForLinuxAsync()
        {

            if (!OnWindows)
                return "127.0.0.1";

            await addressLock.WaitAsync();

            try
            {

                if (addressProbed)
                    return address;

                addressProbed = true;

                var (_, gateway, _) = await RunAsync("ip route show default 2>/dev/null | awk '{print $3; exit}'", TimeSpan.FromSeconds(30));

                foreach (var candidate in new[] { "127.0.0.1", gateway.Trim() }.Where(text => System.Net.IPAddress.TryParse(text, out _)))
                {

                    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Parse(candidate), 0);

                    try
                    {
                        listener.Start();
                    }
                    catch (System.Net.Sockets.SocketException)
                    {
                        continue;
                    }

                    var port      = ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
                    var accepted  = listener.AcceptTcpClientAsync();

                    await RunAsync($"timeout 3 bash -c 'exec 3<>/dev/tcp/{candidate}/{port}' 2>/dev/null", TimeSpan.FromSeconds(30));

                    // A listener in Linux on the same port would answer the
                    // probe as well; only what arrived here counts.
                    if (await Task.WhenAny(accepted, Task.Delay(TimeSpan.FromSeconds(2))) == accepted)
                    {
                        (await accepted).Dispose();
                        address = candidate;
                        break;
                    }

                    listener.Stop();
                    try { await accepted; } catch { }

                }

                return address;

            }
            finally
            {
                addressLock.Release();
            }

        }

        #endregion

        #region ToLinuxPath(LocalPath)

        /// <summary>
        /// A path of this machine as Linux sees it: D:\x\y is /mnt/d/x/y in WSL.
        /// </summary>
        public static String ToLinuxPath(String LocalPath)
        {

            if (!OnWindows)
                return LocalPath;

            var full = Path.GetFullPath(LocalPath);

            return "/mnt/" + Char.ToLowerInvariant(full[0]) + full[2..].Replace('\\', '/');

        }

        #endregion

        #region Quote(Text)

        /// <summary>
        /// One word for /bin/sh, in single quotes.
        /// </summary>
        public static String Quote(String Text)
            => "'" + Text.Replace("'", "'\\''") + "'";

        #endregion

    }

}
