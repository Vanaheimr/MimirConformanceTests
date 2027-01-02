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
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The MimirCLI program from the submodule, started as a child process the
    /// way an administrator starts it: a configuration folder prepared
    /// beforehand (users.json, mounts.json, SSH keys - MimirCLI/config/README.md),
    /// the switches of -h, ports the system picks, ready once the banner has
    /// said where it listens.
    /// </summary>
    public sealed partial class MimirCliTarget : IMimirSshTarget,
                                                 IMimirAdministration
    {

        #region Data

        /// <summary>The password of the PKCS#12 file the target hands MimirCLI.</summary>
        private const String CertificatePassword = "conformance";

        private readonly List<String>      output       = [];
        private readonly Object            padlock      = new();
        private          String?           root;
        private          Process?          process;
        private          TargetSshKeys     keys         = null!;
        private          X509Certificate2? certificate;
        private          Boolean           ownsCertificate;
        private          Int32             webPort;
        private readonly String?           listenAddress;
        private readonly Boolean           inputEnds;

        #endregion

        #region Properties

        public String          Name      { get; }
        public Scenario        Scenario  { get; }

        public TargetFeatures  Features
            => TargetFeatures.HttpApi
             | TargetFeatures.Tls
             | TargetFeatures.Administration
             | TargetFeatures.SshCommandLine
             | TargetFeatures.Program
             | TargetFeatures.WebDav1
             | TargetFeatures.WebDav2
             | TargetFeatures.Sftp;

        public Uri             HttpBase
            => new ($"https://{listenAddress ?? "localhost"}:{webPort}/");

        public String?         CertificatePem
            => certificate?.ExportCertificatePem();

        /// <summary>
        /// MimirCLI is changed at its command line - here the one over SSH, as
        /// the administrator with a key (<see cref="CommandLineAsync"/>).
        /// </summary>
        public IMimirAdministration? Administration
            => this;

        public String          SshHost             => listenAddress ?? "127.0.0.1";
        public Int32           SshPort             { get; private set; }
        public String          HostKeyFingerprint  { get; private set; } = "";

        /// <summary>The folder everything of this target lives in.</summary>
        public String          Root                => root ?? throw new InvalidOperationException("Not prepared.");

        public String          UnknownKeyFile      => keys.UnknownKeyFile;

        /// <summary>The configuration folder (--config).</summary>
        public String          ConfigDirectory     => Path.Combine(Root, "config");

        /// <summary>The data folder (--data).</summary>
        public String          DataDirectory       => Path.Combine(Root, "data");

        public String          KnownHostsFile      => keys.KnownHostsFile;

        /// <summary>Everything the program wrote, stdout and stderr, line by line.</summary>
        public IReadOnlyList<String> Output
        {
            get { lock (padlock) return output.ToArray(); }
        }

        /// <summary>The exit code, once the program has ended.</summary>
        public Int32?          ExitCode
            => process is { HasExited: true } ? process.ExitCode : null;

        #endregion

        #region Constructor(s)

        private MimirCliTarget(String Name, Scenario Scenario, String? ListenAddress, Boolean InputEnds)
        {
            this.Name           = Name;
            this.Scenario       = Scenario;
            this.listenAddress  = ListenAddress;
            this.inputEnds      = InputEnds;
        }

        #endregion


        #region (static) Start(Name, Scenario, ListenAddress = null, Certificate = null, InputEnds = false)

        /// <summary>
        /// Prepare the configuration folder and start MimirCLI on it - its web
        /// and SSH ports on the loopback, or on the one IPv4 address given
        /// (--web-listen, --ssh-listen), for clients elsewhere
        /// (LinuxPeer.AddressForLinuxAsync). Its input is
        /// a pipe that stays open and silent, or one that is at its end from the
        /// start, as systemd's /dev/null is (InputEnds).
        /// </summary>
        public static async Task<MimirCliTarget> Start(String Name, Scenario Scenario, String? ListenAddress = null, X509Certificate2? Certificate = null, Boolean InputEnds = false)
        {

            var target = new MimirCliTarget(Name, Scenario, ListenAddress, InputEnds) { certificate = Certificate };

            try
            {
                await target.Prepare();
                await target.Run();
            }
            catch
            {
                await target.DisposeAsync();
                throw;
            }

            return target;

        }

        #endregion

        #region (private) Prepare()

        /// <summary>
        /// The configuration and data folders, as an administrator would leave them.
        /// </summary>
        private async Task Prepare()
        {

            root = Path.Combine(Path.GetTempPath(), "mimir-conformance", "cli-" + Guid.NewGuid().ToString("N")[..12]);

            Directory.CreateDirectory(ConfigDirectory);
            Directory.CreateDirectory(DataDirectory);

            // users.json the way MimirCLI/config/README.md suggests: with the library.
            var accounts = new Accounts(Path.Combine(ConfigDirectory, "users.json"));
            foreach (var login in Scenario.Logins)
                accounts.Add(login.Login, login.Password, login.Groups);

            // mounts.json by hand, in the README's format.
            var mounts = Scenario.Mounts.Select(mount => {

                             var directory = MountDirectory(mount);

                             if (!mount.Missing)
                                 Directory.CreateDirectory(directory);

                             return new {
                                        path       = mount.Path,
                                        directory,
                                        access     = mount.Grants.Where(grant => grant.Access != ScenarioAccess.None).
                                                                  ToDictionary(grant => grant.Principal,
                                                                               grant => grant.Access == ScenarioAccess.Write ? "rw" : "r")
                                    };

                         }).ToArray();

            await File.WriteAllTextAsync(Path.Combine(ConfigDirectory, "mounts.json"),
                                         JsonSerializer.Serialize(new { mounts }, new JsonSerializerOptions { WriteIndented = true }));

            foreach (var file in Scenario.Files)
            {
                var path = DiskPath(file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, file.Content);
            }

            // The certificate, given with --certificate as a real one would be.
            if (certificate is null)
            {
                certificate      = TestCertificates.CreateSelfSigned(listenAddress);
                ownsCertificate  = true;
            }
            await File.WriteAllBytesAsync(Path.Combine(Root, "server.pfx"), certificate.Export(X509ContentType.Pkcs12, CertificatePassword));

            // The SSH keys: authorized in config/ssh/authorized/<login>.
            keys = await TargetSshKeys.CreateAsync(Path.Combine(Root, "keys"),
                                                   Path.Combine(ConfigDirectory, "ssh", "authorized"),
                                                   Scenario.Logins);

        }

        #endregion

        #region (private) Run()

        // "listening on 172.23.32.1, port 8443" - or, on the loopback only,
        // "listening on localhost only," with "port 8443 - ..." on the next line.
        [GeneratedRegex(@"^  web\s+(?<url>\S+) - listening on ")]
        private static partial Regex WebLine();

        [GeneratedRegex(@"\bport (?<port>\d+)\b")]
        private static partial Regex WebPort();

        [GeneratedRegex(@"^  SSH\s+ssh -p (?<port>\d+) \S+@\S+ - the command line\s*$")]
        private static partial Regex SshLine();

        [GeneratedRegex(@"^\s+(?<key>ssh-ed25519 SHA256:\S+)\s*$")]
        private static partial Regex HostKeyLine();

        private async Task Run()
        {

            var (program, prefix) = Locate();

            var start = new ProcessStartInfo(program) {
                            RedirectStandardInput   = true,
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true,
                            UseShellExecute         = false,
                            StandardOutputEncoding  = Encoding.UTF8,
                            StandardErrorEncoding   = Encoding.UTF8,
                            WorkingDirectory        = Root
                        };

            foreach (var argument in prefix.Concat([
                                         "--hostname",              "localhost",
                                         "--name",                  "Mimir Conformance",
                                         "--web-port",              "0",
                                         "--web-listen",            listenAddress ?? "localhost",
                                         "--ssh-port",              "0",
                                         "--ssh-listen",            listenAddress ?? "localhost",
                                         "--certificate",           Path.Combine(Root, "server.pfx"),
                                         "--certificate-password",  CertificatePassword,
                                         "--config",                ConfigDirectory,
                                         "--data",                  DataDirectory
                                     ]))
                start.ArgumentList.Add(argument);

            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            process = new Process { StartInfo = start, EnableRaisingEvents = true };

            void Take(String? line)
            {

                if (line is null)
                    return;

                lock (padlock)
                    output.Add(line);

                // The line after the banner: everything is bound and said.
                if (line.StartsWith("Press Ctrl+C to stop", StringComparison.Ordinal))
                    ready.TrySetResult();

            }

            process.OutputDataReceived += (_, e) => Take(e.Data);
            process.ErrorDataReceived  += (_, e) => Take(e.Data);
            process.Exited             += (_, _) => ready.TrySetException(new InvalidOperationException("MimirCLI ended before it was ready."));

            process.Start();

            if (inputEnds)
                process.StandardInput.Close();

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(90));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"MimirCLI did not get ready ({e.Message}). It said:\n" + String.Join("\n", Output));
            }

            var lines = Output;

            for (var i = 0; i < lines.Count; i++)
            {

                if (WebLine().IsMatch(lines[i]))
                    for (var j = i; j < Math.Min(i + 2, lines.Count); j++)
                        if (WebPort().Match(lines[j]) is { Success: true } port)
                        {
                            webPort = Int32.Parse(port.Groups["port"].Value);
                            break;
                        }

                if (SshLine().Match(lines[i]) is { Success: true } ssh)
                {

                    SshPort = Int32.Parse(ssh.Groups["port"].Value);

                    // "listening on ..., host key" and then the key itself.
                    for (var j = i + 1; j < Math.Min(i + 4, lines.Count); j++)
                        if (HostKeyLine().Match(lines[j]) is { Success: true } key)
                        {
                            HostKeyFingerprint = key.Groups["key"].Value;
                            break;
                        }

                }

            }

            if (webPort == 0 || SshPort == 0 || HostKeyFingerprint.Length == 0)
                throw new InvalidOperationException("The banner did not say the web port, the SSH port and the host key:\n" + String.Join("\n", lines));

        }

        /// <summary>
        /// MimirCLI as the build put it beside this assembly, run through the
        /// dotnet that runs this process.
        /// </summary>
        private static (String Program, String[] Prefix) Locate()
        {

            var directory = AppContext.BaseDirectory;
            var dll       = Path.Combine(directory, "MimirCLI.dll");

            if (!File.Exists(dll))
                throw new InvalidOperationException($"MimirCLI.dll is not in {directory} - MimirConformance.Core references MimirCLI.csproj, so the build should have put it there.");

            var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)
                             ? host
                             : Environment.ProcessPath is String self && Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                                   ? self
                                   : "dotnet";

            return (dotnet, [ dll ]);

        }

        #endregion


        #region CreateClient(Cookies = null)

        public HttpClient CreateClient(CookieContainer? Cookies = null)
        {

            var handler = new HttpClientHandler {
                              AllowAutoRedirect       = false,
                              UseCookies              = Cookies is not null,
                              CookieContainer         = Cookies ?? new CookieContainer(),
                              AutomaticDecompression  = DecompressionMethods.None
                          };

            var pinned = TestCertificates.Pinned(certificate!);
            handler.ServerCertificateCustomValidationCallback = (request, presented, chain, errors) => pinned(request, presented, chain, errors);

            return new HttpClient(handler) {
                       BaseAddress  = HttpBase,
                       Timeout      = TimeSpan.FromSeconds(30)
                   };

        }

        #endregion

        #region ConnectAsync(CancellationToken = default, From = null)

        public async Task<Stream> ConnectAsync(CancellationToken CancellationToken = default, IPAddress? From = null)
        {

            var tcp = new TcpClient(new IPEndPoint(From ?? IPAddress.Any, 0)) { NoDelay = true };
            await tcp.ConnectAsync(listenAddress is not null ? IPAddress.Parse(listenAddress) : IPAddress.Loopback, webPort, CancellationToken);

            var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, TestCertificates.Pinned(certificate!));
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, CancellationToken);

            return ssl;

        }

        #endregion

        #region KeyFileOf(Login)

        public String? KeyFileOf(String Login)
            => keys.KeyFileOf(Login);

        public String? SecondKeyFileOf(String Login)
            => keys.SecondKeyFileOf(Login);

        #endregion


        #region CommandLineAsync(params Commands)

        /// <summary>
        /// How long the command line over SSH may take to greet, and to end after
        /// 'quit'. Waiting ends as soon as it has; the time is for a machine
        /// under load, where a run once took several times as long as alone.
        /// </summary>
        public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Sign in to the command line over SSH as the administrator, type the
        /// commands and 'quit' once it has greeted, and return what the
        /// terminal showed. What it showed is in every failure, too.
        /// </summary>
        public async Task<String> CommandLineAsync(params String[] Commands)
        {

            await using var session = SshTerminalSession.Open([ .. OpenSsh.Arguments(SshPort, Scenario.Admin.Login, KeyFileOf(Scenario.Admin.Login), KnownHostsFile),
                                                                SshHost ]);

            if (!await session.WaitForAsync($"signed in as '{Scenario.Admin.Login}'", Patience))
                throw new InvalidOperationException($"The command line over SSH did not let the administrator in (ssh: {session.ExitCode?.ToString() ?? $"still running after {Patience}"}):\n{session.Screen}");

            await session.SendAsync(String.Concat(Commands.Select(command => command + "\r")) + "quit\r");

            if (!await session.WaitForExitAsync(Patience))
                throw new TimeoutException($"The command line over SSH did not end within {Patience} of {String.Join(", ", Commands.Select(command => $"'{command}'"))} and 'quit':\n{session.Screen}");

            return session.Screen;

        }

        /// <summary>
        /// Run one command and make sure its answer says what was expected.
        /// </summary>
        private async Task Expect(String Command, String Answer)
        {

            var screen = await CommandLineAsync(Command);

            if (!screen.Contains(Answer, StringComparison.Ordinal))
                throw new InvalidOperationException($"'{Command}' did not answer '{Answer}':\n{screen}");

        }

        #endregion

        #region Administration

        public Task Grant(String MountPath, String Principal, ScenarioAccess Access)

            => Expect($"mount grant {MountPath} {Principal} {Access switch { ScenarioAccess.Write => "rw", ScenarioAccess.Read => "r", _ => "none" }}",
                      $"{MountPath} -> ");

        public Task SetPassword(String Login, String Password)

            => Expect($"user passwd {Login} \"{Password.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
                      $"'{Login}' has the password you gave it now.");

        public Task RemoveLogin(String Login)

            => Expect($"user remove {Login}",
                      $"Removed '{Login}'");

        // The secret stands alone on its line, "shown this once".
        [GeneratedRegex(@"^\s+(?<secret>[0-9A-Za-z]{32})\s*$", RegexOptions.Multiline)]
        private static partial Regex TotpSecretLine();

        public async Task<String> NewTotpSecret(String Login)
        {

            var screen = await CommandLineAsync($"user totp {Login} new");

            return TotpSecretLine().Match(screen) is { Success: true } line
                       ? line.Groups["secret"].Value
                       : throw new InvalidOperationException($"'user totp {Login} new' showed no secret:\n{screen}");

        }

        public Task RemoveTotpSecret(String Login)

            => Expect($"user totp {Login} remove",
                      $"Took the one-time password secret from '{Login}'");

        #endregion


        #region Paths on disk

        public String DiskPath(ScenarioFile File)
        {

            if (File.HomeOf is not null)
                return Path.Combine(DataDirectory, "homes", File.HomeOf, File.Path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

            var mount = Scenario.Mounts.Where  (m => File.Path.StartsWith(m.Path + "/", StringComparison.Ordinal)).
                                        MaxBy  (m => m.Path.Length)
                        ?? throw new ArgumentException($"'{File.Path}' lies below no mount of the scenario.");

            return Path.Combine(MountDirectory(mount), File.Path[(mount.Path.Length + 1)..].Replace('/', Path.DirectorySeparatorChar));

        }

        private String MountDirectory(ScenarioMount Mount)
            => Path.Combine(Root, "mounts", Mount.Path.Trim('/').Replace('/', '_'));

        #endregion


        #region StopAsync(Timeout = null)

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern Int32 Kill(Int32 Pid, Int32 Signal);

        private const Int32 SIGTERM = 15;

        /// <summary>
        /// Stop the program the way its service manager would: SIGTERM where
        /// there is one, and wait for it to end on its own. Windows has no
        /// signal for a process without a console of its own, so there it is
        /// ended. Says whether it ended on its own.
        /// </summary>
        public async Task<Boolean> StopAsync(TimeSpan? Timeout = null)
        {

            if (process is null)
                return false;

            if (process.HasExited)
                return true;

            if (!OperatingSystem.IsWindows() && Kill(process.Id, SIGTERM) == 0)
            {
                try
                {
                    await process.WaitForExitAsync().WaitAsync(Timeout ?? TimeSpan.FromSeconds(15));
                    process.WaitForExit();   // and its output read to the end
                    return true;
                }
                catch (TimeoutException)
                { }
            }

            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync();

            return false;

        }

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            await StopAsync();

            process?.Dispose();
            if (ownsCertificate)
                certificate?.Dispose();

            if (root is not null)
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(root))
                            Directory.Delete(root, recursive: true);
                        break;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // A file the ended process held a moment ago.
                        await Task.Delay(200);
                    }
                }

        }

        #endregion

        public override String ToString()
            => Name;

    }

}
