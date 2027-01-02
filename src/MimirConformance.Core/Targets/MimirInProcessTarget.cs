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

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// Mimir's server from the submodule, started in this process on a free
    /// port of the loopback, on directories of its own below the temp
    /// directory - the same wiring MimirCLI does, without its console. Its SSH
    /// server, for SFTP, runs where a test asks for it.
    /// </summary>
    public sealed class MimirInProcessTarget : IMimirSshTarget,
                                               IMimirAdministration
    {

        #region Data

        private readonly Boolean           tls;
        private readonly String?           listenAddress;
        private          String            root         = null!;
        private          Accounts          accounts     = null!;
        private          MountTable        mounts       = null!;
        private          TotpSecrets       totp         = null!;
        private          MimirServer       server       = null!;
        private          MimirSshServer?   ssh;
        private          TargetSshKeys?    keys;
        private          X509Certificate2? certificate;
        private          Boolean           ownsCertificate;

        #endregion

        #region Properties

        public String          Name      { get; }
        public Scenario        Scenario  { get; }

        public TargetFeatures  Features
            => TargetFeatures.HttpApi
             | TargetFeatures.Administration
             | TargetFeatures.WebDav1
             | TargetFeatures.WebDav2
             | (tls             ? TargetFeatures.Tls  : TargetFeatures.None)
             | (ssh is not null ? TargetFeatures.Sftp : TargetFeatures.None);

        public Uri             HttpBase
            => new ($"{(tls ? "https" : "http")}://{listenAddress ?? "localhost"}:{server.Port}/");

        public String?         CertificatePem
            => certificate?.ExportCertificatePem();

        public IMimirAdministration? Administration
            => this;

        public String          SshHost             => listenAddress ?? "127.0.0.1";
        public Int32           SshPort             => Ssh.Port;
        public String          HostKeyFingerprint  => Ssh.HostKey;
        public String          KnownHostsFile      => Keys.KnownHostsFile;
        public String          UnknownKeyFile      => Keys.UnknownKeyFile;

        public String? KeyFileOf      (String Login) => Keys.KeyFileOf(Login);
        public String? SecondKeyFileOf(String Login) => Keys.SecondKeyFileOf(Login);

        private MimirSshServer Ssh
            => ssh  ?? throw new InvalidOperationException($"'{Name}' was started without SSH.");

        private TargetSshKeys  Keys
            => keys ?? throw new InvalidOperationException($"'{Name}' was started without SSH.");

        /// <summary>
        /// The directory the scenario lives in on disk.
        /// </summary>
        public String          Root
            => root;

        #endregion

        #region Constructor(s)

        private MimirInProcessTarget(String    Name,
                                     Boolean   TLS,
                                     Scenario  Scenario,
                                     String?   ListenAddress)
        {
            this.Name           = Name;
            this.tls            = TLS;
            this.Scenario       = Scenario;
            this.listenAddress  = ListenAddress;
        }

        #endregion


        #region (static) Start(Name, TLS, Scenario, ListenAddress = null, Certificate = null, WithSsh = false)

        /// <summary>
        /// Seed the scenario on disk and start the server on it - on the
        /// loopback, or on the one IPv4 address given, for clients elsewhere
        /// (LinuxPeer.AddressForLinuxAsync). With SSH on the same address where
        /// asked: it takes some calls of ssh-keygen most tests have no use for.
        /// </summary>
        public static async Task<MimirInProcessTarget> Start(String             Name,
                                                             Boolean            TLS,
                                                             Scenario           Scenario,
                                                             String?            ListenAddress  = null,
                                                             X509Certificate2?  Certificate    = null,
                                                             Boolean            WithSsh        = false)
        {

            var target = new MimirInProcessTarget(Name, TLS, Scenario, ListenAddress) { certificate = Certificate };

            try
            {

                await target.StartServer();

                if (WithSsh)
                    await target.StartSsh();

            }
            catch
            {
                await target.DisposeAsync();
                throw;
            }

            return target;

        }

        private async Task StartServer()
        {

            root      = Path.Combine(Path.GetTempPath(), "mimir-conformance", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            accounts  = new Accounts(null);
            foreach (var login in Scenario.Logins)
                accounts.Add(login.Login, login.Password, login.Groups);

            mounts    = new MountTable(null);
            foreach (var mount in Scenario.Mounts)
            {

                var directory = MountDirectory(mount);

                if (!mount.Missing)
                    Directory.CreateDirectory(directory);

                mounts.Add(VirtualPath.Parse(mount.Path),
                           directory,
                           mount.Missing ? null : directory,
                           mount.Grants.Where (grant => grant.Access != ScenarioAccess.None).
                                        Select(grant => new MountGrant(grant.Principal, ToAccess(grant.Access))));

            }

            foreach (var file in Scenario.Files)
            {
                var path = DiskPath(file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, file.Content);
            }

            if (tls && certificate is null)
            {
                certificate      = TestCertificates.CreateSelfSigned(listenAddress);
                ownsCertificate  = true;
            }

            totp   = new TotpSecrets(Path.Combine(root, "totp"));

            server = await MimirServer.Start(new MimirServerOptions {
                                                 FileSystem     = new VirtualFileSystem(accounts,
                                                                                        mounts,
                                                                                        login => new LocalStorage(HomeDirectory(login), CreateRoot: true),
                                                                                        mount => new LocalStorage(mount.Directory)),
                                                 ListenAddress  = listenAddress is not null
                                                                      ? IPv4Address.Parse(listenAddress)
                                                                      : IPvXAddress.Localhost,
                                                 Port           = 0,
                                                 Totp           = totp,
                                                 Certificate    = certificate
                                             });

        }

        /// <summary>
        /// SSH beside it, wired as MimirCLI does it: the same files, a key for
        /// every login, one-time passwords, one brake on guessing. No shell handler - the command
        /// line is MimirCLI's.
        /// </summary>
        private async Task StartSsh()
        {

            var authorized = Path.Combine(root, "authorized");

            keys  = await TargetSshKeys.CreateAsync(Path.Combine(root, "keys"), authorized, Scenario.Logins);

            ssh   = await MimirSshServer.Start(new MimirSshServerOptions {
                                                   FileSystem     = server.FileSystem,
                                                   Keys           = new SshKeys(authorized),
                                                   Totp           = totp,
                                                   Throttle       = server.Throttle,
                                                   HostKey        = SshHostKey.GenerateEd25519(),
                                                   ListenAddress  = IPv4Address.Parse(SshHost),
                                                   Port           = 0
                                               });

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

            if (certificate is not null)
            {
                var pinned = certificate.GetCertHash(HashAlgorithmName.SHA256);
                handler.ServerCertificateCustomValidationCallback = (_, presented, _, _) =>
                    presented is not null && presented.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(pinned);
            }

            return new HttpClient(handler) {
                       BaseAddress  = HttpBase,
                       Timeout      = TimeSpan.FromSeconds(30)
                   };

        }

        #endregion


        #region ConnectAsync(CancellationToken = default, From = null)

        public async Task<Stream> ConnectAsync(CancellationToken CancellationToken = default, System.Net.IPAddress? From = null)
        {

            var tcp = new TcpClient(new IPEndPoint(From ?? System.Net.IPAddress.Any, 0)) { NoDelay = true };
            await tcp.ConnectAsync(listenAddress is not null ? System.Net.IPAddress.Parse(listenAddress) : System.Net.IPAddress.Loopback, server.Port, CancellationToken);

            Stream stream = tcp.GetStream();

            if (certificate is not null)
            {

                var pinned = certificate.GetCertHash(HashAlgorithmName.SHA256);
                var ssl    = new SslStream(stream, leaveInnerStreamOpen: false,
                                           (_, presented, _, _) => presented is not null && presented.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(pinned));

                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, CancellationToken);

                stream = ssl;

            }

            return stream;

        }

        #endregion


        #region Administration

        public Task Grant(String MountPath, String Principal, ScenarioAccess Access)
        {
            mounts.Grant(VirtualPath.Parse(MountPath), Principal, ToAccess(Access));
            return Task.CompletedTask;
        }

        public Task SetPassword(String Login, String Password)
        {
            accounts.SetPassword(Login, Password);
            return Task.CompletedTask;
        }

        public Task RemoveLogin(String Login)
        {
            accounts.Remove(Login);
            return Task.CompletedTask;
        }

        public Task<String> NewTotpSecret(String Login)
            => Task.FromResult(totp.Generate(Login).SharedSecret);

        public Task RemoveTotpSecret(String Login)
        {
            totp.Remove(Login);
            return Task.CompletedTask;
        }

        #endregion


        #region Paths on disk

        /// <summary>
        /// Where a file of the scenario lies on disk - for tests that check
        /// what the server did to the disk, not what it says it did.
        /// </summary>
        public String DiskPath(ScenarioFile File)
        {

            if (File.HomeOf is not null)
                return Path.Combine(HomeDirectory(File.HomeOf), File.Path.Replace('/', Path.DirectorySeparatorChar));

            return DiskPath(File.Path);

        }

        /// <summary>
        /// Where a virtual path below a mount lies on disk.
        /// </summary>
        public String DiskPath(String VirtualPathBelowMount)
        {

            var mount = Scenario.Mounts.Where  (m => VirtualPathBelowMount.StartsWith(m.Path + "/", StringComparison.Ordinal)).
                                        MaxBy  (m => m.Path.Length)
                        ?? throw new ArgumentException($"'{VirtualPathBelowMount}' lies below no mount of the scenario.");

            return Path.Combine(MountDirectory(mount),
                                VirtualPathBelowMount[(mount.Path.Length + 1)..].Replace('/', Path.DirectorySeparatorChar));

        }

        private String MountDirectory(ScenarioMount Mount)
            => Path.Combine(root, "mounts", Mount.Path.Trim('/').Replace('/', '_'));

        private String HomeDirectory(String Login)
            => Path.Combine(root, "homes", Login);

        #endregion


        #region (private static) ToAccess(Access)

        private static Access ToAccess(ScenarioAccess Access)

            => Access switch {
                   ScenarioAccess.Write  => Mimir.Access.Write,
                   ScenarioAccess.Read   => Mimir.Access.Read,
                   _                     => Mimir.Access.None
               };

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            if (ssh is not null)
                await ssh.DisposeAsync();

            if (server is not null)
                await server.DisposeAsync();

            if (ownsCertificate)
                certificate?.Dispose();

            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            { }

        }

        #endregion

        public override String ToString()
            => Name;

    }

}
