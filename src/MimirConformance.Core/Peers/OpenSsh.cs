/*
 * Copyright (c) 2010-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The OpenSSH client of this machine - Windows' own in System32\OpenSSH,
    /// or ssh from the PATH elsewhere - run with no user configuration, no
    /// agent and a known_hosts file of the test's own.
    /// </summary>
    public static partial class OpenSsh
    {

        private static String Tool(String Name)
        {

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", Name + ".exe");
                if (File.Exists(windows))
                    return windows;
            }

            return Name;

        }

        public static String Ssh        => Tool("ssh");
        public static String SshKeygen  => Tool("ssh-keygen");
        public static String Sftp       => Tool("sftp");
        public static String Scp        => Tool("scp");


        #region RunAsync(Program, Arguments, Input, Timeout, WhenStuck, Environment)

        /// <summary>
        /// Run one OpenSSH program and collect what it wrote. Input, when given,
        /// is written and the input then left open until the program ends.
        /// WhenStuck is asked for more to say when the time is up, while the
        /// program still runs. Environment is what the program is to find there
        /// besides what is there already (<see cref="SshAskPass"/>).
        /// </summary>
        public static async Task<(Int32 ExitCode, String StdOut, String StdErr)> RunAsync(String               Program,
                                                                                          IEnumerable<String>  Arguments,
                                                                                          String?              Input      = null,
                                                                                          TimeSpan?            Timeout    = null,
                                                                                          Func<String>?        WhenStuck  = null,
                                                                                          IReadOnlyDictionary<String, String>?  Environment  = null)
        {

            var start = new ProcessStartInfo(Program) {
                            RedirectStandardInput   = true,
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true,
                            UseShellExecute         = false,
                            StandardOutputEncoding  = Encoding.UTF8,
                            StandardErrorEncoding   = Encoding.UTF8
                        };

            foreach (var argument in Arguments)
                start.ArgumentList.Add(argument);

            foreach (var (name, value) in Environment ?? new Dictionary<String, String>())
                start.Environment[name] = value;

            Process process;

            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + Program);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                throw new InconclusiveException($"'{Program}' could not be started ({e.Message}) - is the OpenSSH client installed?");
            }

            using (process)
            {

                var limit = Timeout ?? TimeSpan.FromSeconds(30);

                using var timeout = new CancellationTokenSource(limit);

                // Collected piece by piece rather than with ReadToEndAsync, so that
                // a timeout can still say what had arrived until then.
                var stdoutText = new StringBuilder();
                var stderrText = new StringBuilder();
                var stdout     = Collect(process.StandardOutput, stdoutText);
                var stderr     = Collect(process.StandardError,  stderrText);

                if (Input is not null)
                {
                    await process.StandardInput.WriteAsync(Input);
                    await process.StandardInput.FlushAsync();
                }

                // Not closed where there is input: a command line over SSH reads
                // it key by key, and an early end of input would end the session
                // before the last key arrived. The input ends with 'quit'.
                else
                    process.StandardInput.Close();

                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    var more = WhenStuck?.Invoke();
                    try { process.Kill(entireProcessTree: true); } catch { }
                    String Seen(StringBuilder text) { lock (text) return WithoutEscapes(text.ToString()); }
                    throw new TimeoutException($"{Program} {String.Join(' ', Arguments)} did not finish within {limit}. " +
                                               $"Until then it wrote:\n{Seen(stdoutText)}\n[stderr] {Seen(stderrText)}" +
                                               (more is null ? "" : "\n" + more));
                }

                await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(10));

                lock (stdoutText) lock (stderrText)
                    return (process.ExitCode, stdoutText.ToString(), stderrText.ToString());

            }

            static async Task Collect(StreamReader Reader, StringBuilder Text)
            {
                var buffer = new Char[4096];
                Int32 read;
                while ((read = await Reader.ReadAsync(buffer)) > 0)
                    lock (Text)
                        Text.Append(buffer, 0, read);
            }

        }

        #endregion

        #region SshAsync(Target, Login, KeyFile, More, Input, Timeout)

        [GeneratedRegex(@"^debug[1-3]: ")]
        private static partial Regex DebugLine();

        /// <summary>
        /// Run ssh against a target. When it does not end in time, the exception
        /// says what each side was at: the end of ssh's own log at its most
        /// talkative, the TCP connections of the SSH port, and the last lines of
        /// the server. Without that nobody can tell from a CI log which of the
        /// two was stuck (FINDINGS, "Not yet explained").
        /// </summary>
        public static async Task<(Int32 ExitCode, String StdOut, String StdErr)> SshAsync(IMimirSshTarget      Target,
                                                                                          String               Login,
                                                                                          String?              KeyFile,
                                                                                          IEnumerable<String>  More,
                                                                                          String?              Input    = null,
                                                                                          TimeSpan?            Timeout  = null)
        {

            var log        = Path.GetTempFileName();
            var arguments  = Arguments(Target.SshPort, Login, KeyFile, Target.KnownHostsFile);

            arguments[arguments.IndexOf("LogLevel=ERROR")] = "LogLevel=DEBUG3";
            arguments.AddRange([ "-E", log ]);

            try
            {

                var (exitCode, stdout, stderr) = await RunAsync(Ssh, [ .. arguments, .. More ], Input, Timeout,
                                                                () => $"[TCP, port {Target.SshPort}] {Connections(Target.SshPort)}\n" +
                                                                      $"[server, its last lines]\n{String.Join('\n', Target.Output.TakeLast(15))}");

                // With -E ssh writes there what it would have said on stderr, too.
                var said = File.ReadAllLines(log).Where(line => line.Length > 0 && !DebugLine().IsMatch(line));

                return (exitCode, stdout, String.Join('\n', said.Prepend(stderr).Where(text => text.Length > 0)));

            }
            catch (TimeoutException e)
            {
                throw new TimeoutException($"{e.Message}\n[ssh, the last lines of its log]\n{String.Join('\n', File.ReadAllLines(log).TakeLast(40))}");
            }
            finally
            {
                try { File.Delete(log); } catch (IOException) { }
            }

        }

        private static String Connections(Int32 Port)
        {
            try
            {
                return String.Join(", ", IPGlobalProperties.GetIPGlobalProperties().
                                                            GetActiveTcpConnections().
                                                            Where (tcp => tcp.LocalEndPoint.Port == Port || tcp.RemoteEndPoint.Port == Port).
                                                            Select(tcp => $"{tcp.LocalEndPoint} -> {tcp.RemoteEndPoint} {tcp.State}").
                                                            DefaultIfEmpty("no connection"));
            }
            catch (Exception e)
            {
                return "not known: " + e.Message;
            }
        }

        #endregion

        #region GenerateKeyAsync(File, Comment)

        /// <summary>
        /// A new Ed25519 key pair without a passphrase: File and File.pub.
        /// Returns the public key line.
        /// </summary>
        public static async Task<String> GenerateKeyAsync(String File, String Comment)
        {

            var (exitCode, _, stderr) = await RunAsync(SshKeygen, [ "-q", "-t", "ed25519", "-N", "", "-C", Comment, "-f", File ]);

            if (exitCode != 0)
                throw new InvalidOperationException($"ssh-keygen could not make {File}: {stderr}");

            return System.IO.File.ReadAllText(File + ".pub").Trim();

        }

        #endregion

        #region Arguments(Port, Login, KeyFile, KnownHosts, Questions, From)

        /// <summary>
        /// The switches every connection of the suite uses: this key only (or
        /// none), no configuration file, no agent, never a question - or up to
        /// this many of them, at keyboard-interactive and nowhere else, for
        /// <see cref="SshAskPass"/> to answer. From the loopback address given,
        /// where the server is to see another client.
        /// </summary>
        public static List<String> Arguments(Int32    Port,
                                             String   Login,
                                             String?  KeyFile,
                                             String   KnownHosts,
                                             Int32    Questions  = 0,
                                             String?  From       = null)
        {

            var arguments = new List<String> {
                                "-F",  "none",
                                "-p",  Port.ToString(),
                                "-o",  "BatchMode=" + (Questions > 0 ? "no" : "yes"),
                                "-o",  "IdentitiesOnly=yes",
                                "-o",  "IdentityAgent=none",
                                "-o",  "StrictHostKeyChecking=accept-new",
                                "-o",  "UserKnownHostsFile=" + KnownHosts,
                                "-o",  "GlobalKnownHostsFile=none",
                                "-o",  "ConnectTimeout=15",
                                "-o",  "LogLevel=ERROR",
                                "-l",  Login
                            };

            if (KeyFile is not null)
            {
                arguments.Add("-i");
                arguments.Add(KeyFile);
            }
            else
            {
                arguments.Add("-o");
                arguments.Add("PubkeyAuthentication=no");
            }

            if (Questions > 0)
                arguments.AddRange([ "-o", "PreferredAuthentications=keyboard-interactive", "-o", "NumberOfPasswordPrompts=" + Questions ]);

            if (From is not null)
                arguments.AddRange([ "-o", "BindAddress=" + From ]);

            return arguments;

        }

        #endregion

        #region TransferArguments(Port, Login, KeyFile, KnownHosts, Questions, From)

        /// <summary>
        /// The same for sftp and scp, which know -p and -l as something else.
        /// </summary>
        public static List<String> TransferArguments(Int32    Port,
                                                     String   Login,
                                                     String?  KeyFile,
                                                     String   KnownHosts,
                                                     Int32    Questions  = 0,
                                                     String?  From       = null)
        {

            // "-p <port>" and "-l <login>" are the only two they read otherwise.
            var arguments = Arguments(Port, Login, KeyFile, KnownHosts, Questions, From);

            arguments[arguments.IndexOf("-p")] = "-P";

            var login = arguments.IndexOf("-l");
            arguments[login]     = "-o";
            arguments[login + 1] = "User=" + Login;

            return arguments;

        }

        #endregion

        #region WithoutEscapes(Text)

        [GeneratedRegex(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07]*\x07|[()][0-9A-Za-z]|[=>78])")]
        private static partial Regex Escapes();

        /// <summary>
        /// What a terminal shows, without its control sequences and carriage returns.
        /// </summary>
        public static String WithoutEscapes(String Text)
            => Escapes().Replace(Text, "").Replace("\r", "");

        #endregion

    }

}
