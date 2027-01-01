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
using System.Globalization;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// What the tests with an SFTP client that runs in Linux have in common - in
    /// WSL on Windows: a target whose SSH port listens where Linux reaches it,
    /// the logins' keys in Linux, files there, and what Mimir's HTTP API sees of
    /// what the client did.
    /// </summary>
    public abstract class LinuxSftpClientFixture(String TargetName) : LinuxPeerFixture(TargetName)
    {

        protected override Boolean WithSsh => true;

        protected new IMimirSshTarget Target
            => (IMimirSshTarget) base.Target;

        protected static ScenarioLogin Alice  => Scenario.Alice;
        protected static ScenarioLogin Bob    => Scenario.Bob;
        protected static ScenarioLogin Carol  => Scenario.Carol;

        /// <summary>A time of change long gone, for files that have to keep it.</summary>
        protected static readonly DateTimeOffset Then = new (2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

        protected static String Unique(String Stem)
            => $"{Stem}-{Guid.NewGuid().ToString("N")[..10]}";

        /// <summary>
        /// What the server said, where a test failed - the program's log says why
        /// it let nobody in, say.
        /// </summary>
        [TearDown]
        public void WhatTheServerSaid()
        {
            if (TestContext.CurrentContext.Result.Outcome.Status == NUnit.Framework.Interfaces.TestStatus.Failed && Target.Output.Count > 0)
                TestContext.Out.WriteLine($"--- the server's last lines ---\n{String.Join('\n', Target.Output.TakeLast(12))}");
        }


        #region In Linux: keys, known hosts, files

        /// <summary>
        /// A private key file of this machine in Linux, readable for its owner alone.
        /// </summary>
        protected async Task<String> LinuxKey(ScenarioLogin Login)
        {
            var path = $"{Work}/key-{Login.Login}";
            await Linux($"umask 077; printf %s {Convert.ToBase64String(await File.ReadAllBytesAsync(Target.KeyFileOf(Login.Login)!))} | base64 -d > {path}");
            return path;
        }

        /// <summary>
        /// The known_hosts line of the target, asked of it and compared with
        /// the fingerprint it announces.
        /// </summary>
        protected async Task<String> KnownHostsLine()
        {

            var line        = (await Linux($"ssh-keyscan -t ed25519 -p {Target.SshPort} {Target.SshHost} 2>/dev/null | grep -v '^#'")).Trim();
            var fingerprint = await Linux($"echo {LinuxPeer.Quote(line)} | ssh-keygen -lf -");

            Assert.That(fingerprint, Does.Contain(Target.HostKeyFingerprint.Split(' ')[1]), "the host key is the one the server announces");

            return line;

        }

        /// <summary>
        /// A file in Linux with these bytes, this mode and <see cref="Then"/> as
        /// its time of change. The bytes travel on the command line, which holds
        /// some 20,000 of them; <see cref="RandomLinuxFile"/> is for more.
        /// </summary>
        protected static Task LinuxFile(String LinuxPath, Byte[] Content, String Mode = "644")
        {
            var path = LinuxPeer.Quote(LinuxPath);
            return Linux($"mkdir -p \"$(dirname {path})\" && printf %s {LinuxPeer.Quote(Convert.ToBase64String(Content))} | base64 -d > {path} && chmod {Mode} {path} && touch -d @{Then.ToUnixTimeSeconds()} {path}");
        }

        /// <summary>
        /// A file of random bytes made in Linux, with the mode 0644 and
        /// <see cref="Then"/> as its time of change, and what is in it.
        /// </summary>
        protected static async Task<Byte[]> RandomLinuxFile(String LinuxPath, Int32 Size)
        {
            var path = LinuxPeer.Quote(LinuxPath);
            await Linux($"head -c {Size} /dev/urandom > {path} && chmod 644 {path} && touch -d @{Then.ToUnixTimeSeconds()} {path}");
            return (await LinuxContent(LinuxPath))!;
        }

        /// <summary>A file's bytes in Linux, or null where there is none.</summary>
        protected static async Task<Byte[]?> LinuxContent(String LinuxPath)
        {
            var path = LinuxPeer.Quote(LinuxPath);
            var text = await Linux($"if [ -f {path} ]; then echo there; base64 -w0 {path}; fi");
            return text.StartsWith("there\n", StringComparison.Ordinal) ? Convert.FromBase64String(text[6..].Trim()) : null;
        }

        protected static async Task<DateTimeOffset> LinuxModified(String LinuxPath)
            => DateTimeOffset.FromUnixTimeSeconds(Int64.Parse(await Linux($"stat -c %Y {LinuxPeer.Quote(LinuxPath)}"), CultureInfo.InvariantCulture));

        #endregion

        #region On the server's disk

        /// <summary>
        /// The directory on this machine's disk behind a folder made in /shared.
        /// </summary>
        protected String SharedOnDisk(String Folder)
            => Path.Combine(Path.GetDirectoryName(Target.DiskPath(new ScenarioFile("/shared/small.txt", [])))!, Folder);

        #endregion

        #region What the API sees

        protected async Task<Byte[]?> ApiContent(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Target.Basic(Login);
            using var response = await api.Get(VirtualPath);
            return response.StatusCode == HttpStatusCode.NotFound ? null : await response.Content.ReadAsByteArrayAsync();
        }

        protected async Task<String?> ApiText(ScenarioLogin Login, String VirtualPath)
            => await ApiContent(Login, VirtualPath) is Byte[] content ? Encoding.UTF8.GetString(content) : null;

        protected async Task<IReadOnlyList<String>> ApiNames(ScenarioLogin Login, String VirtualPath)
        {
            using var api = Target.Basic(Login);
            return await api.Names(VirtualPath);
        }

        protected async Task ApiPut(ScenarioLogin Login, String VirtualPath, Byte[] Content)
        {
            using var api      = Target.Basic(Login);
            using var response = await api.Put(VirtualPath, Content);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {MimirApi.Files(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        protected async Task ApiFolder(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Target.Basic(Login);
            using var response = await api.Send(HttpMethod.Post, MimirApi.Folders(VirtualPath));
            Assert.That(response.IsSuccessStatusCode, Is.True, $"POST {MimirApi.Folders(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        protected async Task<DateTimeOffset> ApiModified(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Target.Basic(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            using var json     = await MimirApi.Json(response);
            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, CultureInfo.InvariantCulture);
        }

        #endregion

    }

}
