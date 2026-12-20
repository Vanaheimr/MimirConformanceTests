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
using System.Globalization;
using System.Security.Cryptography;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 of PLAN §4.4: a real WebDAV client, run in Linux, through the steps
    /// of a session against a target that listens where Linux reaches it. A
    /// TLS target's certificate is the only one the client trusts - it is
    /// verified, not waved through. What the client did is then looked at
    /// over the JSON API, from this process.
    /// </summary>
    public abstract class LinuxClientFixture(String TargetName) : LinuxPeerFixture(TargetName)
    {

        /// <summary>
        /// The base URL of WebDAV, ending in "/dav/".
        /// </summary>
        protected String DavUrl
            => new Uri(Target.HttpBase, "dav/").ToString();

        protected static ScenarioLogin Alice  => Scenario.Alice;
        protected static ScenarioLogin Bob    => Scenario.Bob;
        protected static ScenarioLogin Carol  => Scenario.Carol;


        #region Linux

        /// <summary>
        /// A file of random bytes made in Linux, and its SHA-256 there.
        /// </summary>
        protected static async Task<String> RandomLinuxFile(String LinuxPath, Int32 MiB)
            => (await Linux($"head -c {MiB}M /dev/urandom > {LinuxPeer.Quote(LinuxPath)} && sha256sum {LinuxPeer.Quote(LinuxPath)} | cut -d' ' -f1")).Trim();

        protected static async Task<String> LinuxSha256(String LinuxPath)
            => (await Linux($"sha256sum {LinuxPeer.Quote(LinuxPath)} | cut -d' ' -f1")).Trim();

        #endregion

        #region What the API sees

        protected HttpClient Api(ScenarioLogin Login)
            => Target.Basic(Login);

        /// <summary>
        /// The SHA-256 of a file as the API sends it, or null where there is none.
        /// </summary>
        protected async Task<String?> ApiSha256(ScenarioLogin Login, String VirtualPath)
        {

            using var api      = Api(Login);
            using var response = await api.Get(VirtualPath);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {MimirApi.Files(VirtualPath)}");

            return Convert.ToHexStringLower(SHA256.HashData(await response.Content.ReadAsByteArrayAsync()));

        }

        protected async Task<Byte[]?> ApiContent(ScenarioLogin Login, String VirtualPath)
        {

            using var api      = Api(Login);
            using var response = await api.Get(VirtualPath);

            return response.StatusCode == HttpStatusCode.NotFound
                       ? null
                       : await response.Content.ReadAsByteArrayAsync();

        }

        protected async Task<IReadOnlyList<String>> ApiNames(ScenarioLogin Login, String VirtualPath)
        {
            using var api = Api(Login);
            return await api.Names(VirtualPath);
        }

        protected async Task<HttpStatusCode> ApiStatus(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            return response.StatusCode;
        }

        /// <summary>
        /// The time of change of a file or directory, as the API lists it.
        /// </summary>
        protected async Task<DateTimeOffset> ApiModified(ScenarioLogin Login, String VirtualPath)
        {

            using var api      = Api(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            using var json     = await MimirApi.Json(response);

            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        }

        protected async Task ApiPut(ScenarioLogin Login, String VirtualPath, Byte[] Content)
        {
            using var api      = Api(Login);
            using var response = await api.Put(VirtualPath, Content);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {MimirApi.Files(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        #endregion

        protected static String Unique(String Stem, String Extension = ".txt")
            => $"{Stem}-{Guid.NewGuid().ToString("N")[..10]}{Extension}";

    }

}
