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

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using org.GraphDefined.Vanaheimr.Hermod;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// Mimir's server from the submodule, started in this process on a free
    /// port of the loopback, on directories of its own below the temp
    /// directory - the same wiring MimirCLI does, without its console.
    /// </summary>
    public sealed class MimirInProcessTarget : IMimirTarget,
                                               IMimirAdministration
    {

        #region Data

        private readonly Boolean           tls;
        private          String            root         = null!;
        private          Accounts          accounts     = null!;
        private          MountTable        mounts       = null!;
        private          MimirServer       server       = null!;
        private          X509Certificate2? certificate;

        #endregion

        #region Properties

        public String          Name      { get; }
        public Scenario        Scenario  { get; }

        public TargetFeatures  Features
            => TargetFeatures.HttpApi
             | TargetFeatures.Administration
             | (tls ? TargetFeatures.Tls : TargetFeatures.None);

        public Uri             HttpBase
            => new ($"{(tls ? "https" : "http")}://localhost:{server.Port}/");

        public IMimirAdministration? Administration
            => this;

        /// <summary>
        /// The directory the scenario lives in on disk.
        /// </summary>
        public String          Root
            => root;

        #endregion

        #region Constructor(s)

        private MimirInProcessTarget(String    Name,
                                     Boolean   TLS,
                                     Scenario  Scenario)
        {
            this.Name      = Name;
            this.tls       = TLS;
            this.Scenario  = Scenario;
        }

        #endregion


        #region (static) Start(Name, TLS, Scenario)

        /// <summary>
        /// Seed the scenario on disk and start the server on it.
        /// </summary>
        public static async Task<MimirInProcessTarget> Start(String    Name,
                                                             Boolean   TLS,
                                                             Scenario  Scenario)
        {

            var target = new MimirInProcessTarget(Name, TLS, Scenario);
            await target.StartServer();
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

            if (tls)
                certificate = CreateSelfSigned();

            server = await MimirServer.Start(new MimirServerOptions {
                                                 FileSystem     = new VirtualFileSystem(accounts,
                                                                                        mounts,
                                                                                        login => new LocalStorage(HomeDirectory(login), CreateRoot: true),
                                                                                        mount => new LocalStorage(mount.Directory)),
                                                 ListenAddress  = IPvXAddress.Localhost,
                                                 Port           = 0,
                                                 Certificate    = certificate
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


        #region ConnectAsync(CancellationToken = default)

        public async Task<Stream> ConnectAsync(CancellationToken CancellationToken = default)
        {

            var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await tcp.ConnectAsync(System.Net.IPAddress.Loopback, server.Port, CancellationToken);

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

        #region (private static) CreateSelfSigned()

        /// <summary>
        /// A certificate for "localhost" and the loopback addresses, made for
        /// this one run - the client pins it, so nothing else is trusted.
        /// </summary>
        private static X509Certificate2 CreateSelfSigned()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=localhost, O=Mimir Conformance Tests", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));

            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(System.Net.IPAddress.Loopback);
            names.AddIpAddress(System.Net.IPAddress.IPv6Loopback);
            request.CertificateExtensions.Add(names.Build());

            using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

            // Schannel wants a key it can reach through a persisted store or PFX;
            // a round trip through PKCS#12 gives it one on every platform.
            return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null);

        }

        #endregion


        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            if (server is not null)
                await server.DisposeAsync();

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
