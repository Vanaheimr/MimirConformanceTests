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
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// What the tests with an SFTP client have in common: a target that serves
    /// SSH, a directory for the files on the client's side, and what Mimir's
    /// HTTP API sees - the witness of what the client did, and L3 between SFTP
    /// and the API along the way.
    /// </summary>
    public abstract class SftpClientFixture(String TargetName) : TargetTestBase(TargetName)
    {

        protected override Boolean WithSsh => true;

        protected new IMimirSshTarget Target
            => (IMimirSshTarget) base.Target;

        /// <summary>A directory of this fixture, on the client's side.</summary>
        protected String Work { get; private set; } = "";

        [OneTimeSetUp]
        public void MakeTheWorkDirectory()
            => Work = Directory.CreateTempSubdirectory("mimir-sftp-").FullName;

        [OneTimeTearDown]
        public void RemoveTheWorkDirectory()
        {
            if (Work.Length > 0)
                try { Directory.Delete(Work, recursive: true); } catch (IOException) { }
        }

        protected String Local(String Name)
            => Path.Combine(Work, Name);

        /// <summary>
        /// A local file with exactly these bytes, and, on Linux, this mode - 0644
        /// unless given, which is the one Mimir shows.
        /// </summary>
        protected async Task<String> LocalFile(String Name, Byte[] Content, String? Mode = null)
        {

            var path = Local(Name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, Content);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, (UnixFileMode) Convert.ToInt32(Mode ?? "644", 8));

            return path;

        }


        #region Running an OpenSSH program

        protected sealed record Run(String Program, Int32 ExitCode, String StdOut, String StdErr)
        {

            public Boolean Succeeded
                => ExitCode == 0;

            public override String ToString()
                => $"--- {Program} exit {ExitCode} ---\n{StdOut}\n--- stderr ---\n{StdErr}";

        }

        protected List<String> TransferArguments(ScenarioLogin Login, String? KeyFile = null)
            => OpenSsh.TransferArguments(Target.SshPort, Login.Login, KeyFile ?? Target.KeyFileOf(Login.Login), Target.KnownHostsFile);

        #endregion

        #region What the API sees

        protected HttpClient Api(ScenarioLogin Login)
            => Target.Basic(Login);

        /// <summary>A file's bytes, or null where there is none.</summary>
        protected async Task<Byte[]?> ApiContent(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.Get(VirtualPath);
            return response.StatusCode == HttpStatusCode.NotFound ? null : await response.Content.ReadAsByteArrayAsync();
        }

        protected async Task<IReadOnlyList<String>> ApiNames(ScenarioLogin Login, String VirtualPath)
        {
            using var api = Api(Login);
            return await api.Names(VirtualPath);
        }

        protected async Task ApiPut(ScenarioLogin Login, String VirtualPath, Byte[] Content)
        {
            using var api      = Api(Login);
            using var response = await api.Put(VirtualPath, Content);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {MimirApi.Files(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        protected async Task ApiFolder(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.Send(HttpMethod.Post, MimirApi.Folders(VirtualPath));
            Assert.That(response.IsSuccessStatusCode, Is.True, $"POST {MimirApi.Folders(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        protected async Task<DateTimeOffset> ApiModified(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            using var json     = await MimirApi.Json(response);
            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        }

        #endregion

        /// <summary>A time of change long gone, for files that have to keep it.</summary>
        protected static readonly DateTimeOffset Then = new (2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

        /// <summary>
        /// Modes a local file may have that are not the 0644 Mimir shows; on
        /// Windows whatever OpenSSH makes of its access control list.
        /// </summary>
        public static IEnumerable<TestCaseData> OtherModes

            => OperatingSystem.IsWindows()
                   ? [ new TestCaseData((String?) null).SetArgDisplayNames("Windows") ]
                   : [ new TestCaseData("755").         SetArgDisplayNames("0755, a script"),
                       new TestCaseData("664").         SetArgDisplayNames("0664, umask 002"),
                       new TestCaseData("600").         SetArgDisplayNames("0600, umask 077") ];

        /// <summary>
        /// Names beyond ASCII and with characters a shell, a URL or a client's
        /// globbing would take for something else - but every file system holds.
        /// </summary>
        protected static readonly String[] SpecialNames = [ "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt", "copy%20of.txt",
                                                            "brackets[1].txt", "it's.txt", "#hash.txt", ".hidden", new String('ä', 125) + ".txt" ];

        /// <summary>
        /// The directory on this machine's disk behind a folder made in /shared.
        /// </summary>
        protected String SharedOnDisk(String Folder)
            => Path.Combine(Path.GetDirectoryName(Target.DiskPath(new ScenarioFile("/shared/small.txt", [])))!, Folder);

        protected static async Task<Boolean> Eventually(Func<Boolean> Condition, TimeSpan Within)
        {
            var until = DateTime.UtcNow + Within;
            while (DateTime.UtcNow < until)
            {
                if (Condition())
                    return true;
                await Task.Delay(100);
            }
            return Condition();
        }

    }

}
