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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// A server a test runs against: Mimir in this process, MimirCLI as a
    /// process of its own, or a reference server. Every target is seeded with
    /// the same <see cref="Scenario"/>, so that a result on one is comparable
    /// with a result on another.
    /// </summary>
    public interface IMimirTarget : IAsyncDisposable
    {

        /// <summary>
        /// The target's name, as MIMIR_TARGETS names it and test names show it:
        /// "mimir-inproc", "mimir-inproc-tls", later "mimir-cli", "apache-moddav" …
        /// </summary>
        String          Name          { get; }

        /// <summary>
        /// What it speaks.
        /// </summary>
        TargetFeatures  Features      { get; }

        /// <summary>
        /// The world it was seeded with.
        /// </summary>
        Scenario        Scenario      { get; }

        /// <summary>
        /// Where its HTTP API answers, ending in "/": https://localhost:8443/.
        /// </summary>
        Uri             HttpBase      { get; }

        /// <summary>
        /// The certificate the target presents, as PEM - for a peer program
        /// to trust it and nothing else (OpenSSL's SSL_CERT_FILE, rclone's
        /// --ca-cert); null over plain HTTP.
        /// </summary>
        String?         CertificatePem { get; }

        /// <summary>
        /// Administration while it runs, or null where the target offers none.
        /// </summary>
        IMimirAdministration? Administration { get; }

        /// <summary>
        /// An HTTP client for this target without any login. It trusts the
        /// target's own certificate and nothing else, sends no cookies unless
        /// one is given, and follows no redirects: a test sees what the server
        /// said.
        /// </summary>
        HttpClient CreateClient(System.Net.CookieContainer? Cookies = null);

        /// <summary>
        /// A connection to the HTTP port that carries bytes as the test writes
        /// them - through TLS where the target speaks it, with the same pinned
        /// certificate. For requests no HttpClient would send: dot segments it
        /// would remove, a body that ends before its Content-Length. From the
        /// loopback address given, where the server is to see another client.
        /// </summary>
        Task<Stream> ConnectAsync(CancellationToken CancellationToken = default, System.Net.IPAddress? From = null);

    }


    /// <summary>
    /// What an administrator does at the prompt of MimirCLI while the server
    /// runs - for the tests of "every request looks up the login and the mounts
    /// anew" (Mimir README, "The rules of the virtual file system").
    /// </summary>
    public interface IMimirAdministration
    {

        /// <summary>
        /// Sets what a principal (a login, "@group" or "*") may do with a mount;
        /// <see cref="ScenarioAccess.None"/> takes the grant away.
        /// </summary>
        Task Grant(String MountPath, String Principal, ScenarioAccess Access);

        /// <summary>
        /// Gives a login a new password.
        /// </summary>
        Task SetPassword(String Login, String Password);

        /// <summary>
        /// Removes a login.
        /// </summary>
        Task RemoveLogin(String Login);

        /// <summary>
        /// Gives a login a new secret for one-time passwords, in place of the
        /// one it had, and returns it - for <see cref="OneTimePassword"/>.
        /// </summary>
        Task<String> NewTotpSecret(String Login);

        /// <summary>
        /// Takes a login's one-time password secret away.
        /// </summary>
        Task RemoveTotpSecret(String Login);

    }

}
