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
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Security.Cryptography.X509Certificates;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with WinSCP (winscp.net) in its scripting mode, WinSCP.com, on
    /// Windows: the steps of PLAN §4.4 with the file manager most Windows users
    /// take for SFTP and WebDAV. A session is a script: open, the commands,
    /// exit - with "option batch abort", so the first command that fails ends
    /// it, and the exit code says whether all succeeded. /ini=nul keeps the
    /// user's own WinSCP settings out. Over TLS WinSCP trusts the target's
    /// certificate by its SHA-256 fingerprint, and nothing else.
    /// <para>
    /// WinSCP.com is looked for in MIMIR_WINSCP, on the PATH and where its
    /// installer puts it; without it the tests are skipped.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class WinScpTests(String TargetName)
    {

        private IMimirTarget  Target  = null!;
        private String        WinScp  = "";
        private String        Work    = "";

        private static ScenarioLogin Alice  => Scenario.Alice;
        private static ScenarioLogin Bob    => Scenario.Bob;
        private static ScenarioLogin Carol  => Scenario.Carol;


        #region Start and stop

        private static String? FindWinScp()
        {

            var candidates = new List<String?> {
                                 Environment.GetEnvironmentVariable("MIMIR_WINSCP"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinSCP", "WinSCP.com"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),    "WinSCP", "WinSCP.com"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "WinSCP", "WinSCP.com")
                             };

            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(directory, "WinSCP.com"));

            return candidates.FirstOrDefault(candidate => !String.IsNullOrEmpty(candidate) && File.Exists(candidate));

        }

        [OneTimeSetUp]
        public async Task StartTheTarget()
        {

            if (!OperatingSystem.IsWindows())
                Assert.Ignore("WinSCP is a Windows program.");

            WinScp = FindWinScp() ?? "";
            if (WinScp.Length == 0)
                Assert.Ignore("WinSCP.com is not installed - winget install WinSCP.WinSCP, or name it in MIMIR_WINSCP.");

            Target = await MimirTargets.Start(TargetName);
            Work   = Directory.CreateTempSubdirectory("mimir-winscp-").FullName;

        }

        [OneTimeTearDown]
        public async Task StopTheTarget()
        {

            if (Work.Length > 0)
                try { Directory.Delete(Work, recursive: true); } catch (IOException) { }

            if (Target is not null)
                await Target.DisposeAsync();

        }

        #endregion

        #region Running WinSCP

        private sealed record Session(Int32 ExitCode, String Output)
        {

            public Boolean Succeeded
                => ExitCode == 0;

            /// <summary>
            /// The names an "ls" listed, without "..".
            /// </summary>
            public IEnumerable<String> Names
                => Regex.Matches(Output, @"^[D-]\S{9}\s+\d+\s+\d+\s+\w{3}\s+\d+\s+[\d:]+\s+\d{4} (?<name>.+?)\r?$", RegexOptions.Multiline).
                         Select(match => match.Groups["name"].Value).
                         Where (name  => name != "..");

            public override String ToString()
                => $"--- WinSCP exit {ExitCode} ---\n{Output}";

        }

        /// <summary>
        /// The SHA-256 fingerprint of the target's certificate, as WinSCP writes it.
        /// </summary>
        private String Fingerprint
            => String.Join(":", X509Certificate2.CreateFromPem(Target.CertificatePem!).GetCertHash(HashAlgorithmName.SHA256).Select(b => b.ToString("x2")));

        private static String Quote(String Text)
            => "\"" + Text.Replace("\"", "\"\"") + "\"";

        /// <summary>
        /// A WinSCP session as the login: open, the commands, exit.
        /// </summary>
        private async Task<Session> Run(ScenarioLogin        Login,
                                        IEnumerable<String>  Commands,
                                        String?              Password            = null,
                                        Boolean              TrustTheCertificate = true)
        {

            var url    = new Uri(Target.HttpBase, "dav/");
            var tls    = url.Scheme == "https";
            var open   = $"open {(tls ? "davs" : "dav")}://{Login.Login}@{url.Authority}/dav/ -password={Quote(Password ?? Login.Password)}" +
                         (tls && TrustTheCertificate ? $" -certificate={Quote(Fingerprint)}" : "");

            var script = Path.Combine(Work, $"script-{Guid.NewGuid():N}.txt");
            await File.WriteAllLinesAsync(script, [ "option batch abort", "option confirm off", open, .. Commands, "exit" ], new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var start  = new ProcessStartInfo(WinScp) {
                             RedirectStandardOutput  = true,
                             RedirectStandardError   = true,
                             RedirectStandardInput   = true,
                             StandardOutputEncoding  = Encoding.UTF8,
                             UseShellExecute         = false
                         };

            start.ArgumentList.Add("/ini=nul");
            start.ArgumentList.Add($"/log={Path.ChangeExtension(script, ".log")}");
            start.ArgumentList.Add($"/script={script}");

            using var process = Process.Start(start)!;
            process.StandardInput.Close();

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"WinSCP did not end within 5 minutes:\n{await stdout}");
            }

            var session = new Session(process.ExitCode, await stdout + await stderr);

            TestContext.Out.WriteLine($"--- script ---\n{String.Join("\n", Commands)}\n{session}");

            return session;

        }

        private async Task<Session> RunOk(ScenarioLogin Login, params String[] Commands)
        {
            var session = await Run(Login, Commands);
            Assert.That(session.Succeeded, Is.True, session.ToString());
            return session;
        }

        private String Local(String Name)
            => Path.Combine(Work, Name);

        #endregion

        #region What the API sees

        private HttpClient Api(ScenarioLogin Login)
            => Target.Basic(Login);

        private async Task<Byte[]?> ApiContent(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.Get(VirtualPath);
            return response.StatusCode == HttpStatusCode.NotFound ? null : await response.Content.ReadAsByteArrayAsync();
        }

        private async Task<IReadOnlyList<String>> ApiNames(ScenarioLogin Login, String VirtualPath)
        {
            using var api = Api(Login);
            return await api.Names(VirtualPath);
        }

        private async Task ApiPut(ScenarioLogin Login, String VirtualPath, Byte[] Content)
        {
            using var api      = Api(Login);
            using var response = await api.Put(VirtualPath, Content);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {MimirApi.Files(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        private async Task ApiFolder(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.Send(HttpMethod.Post, MimirApi.Folders(VirtualPath));
            Assert.That(response.IsSuccessStatusCode, Is.True, $"POST {MimirApi.Folders(VirtualPath)}: {(Int32) response.StatusCode}");
        }

        private async Task<DateTimeOffset> ApiModified(ScenarioLogin Login, String VirtualPath)
        {
            using var api      = Api(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            using var json     = await MimirApi.Json(response);
            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static String Unique(String Stem, String Extension = ".txt")
            => $"{Stem}-{Guid.NewGuid().ToString("N")[..10]}{Extension}";

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: WinSCP opens /dav/ for alice and lists her home and exactly the mounts she may read; over TLS with the target's certificate pinned.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var session  = await RunOk(Alice, "ls");

            var expected = Target.Scenario.Mounts.Where (mount => Scenario.MayRead(Alice, mount)).
                                                  Select(mount => mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]).
                                                  Append("home").
                                                  Distinct();

            Assert.That(session.Names, Is.EquivalentTo(expected), session.ToString());

        }

        [Test(Description = "Over TLS the certificate is verified: without its fingerprint WinSCP's script refuses the target's self-signed one.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            if (Target.CertificatePem is null)
                Assert.Ignore($"Target '{Target.Name}' speaks plain HTTP.");

            var session = await Run(Alice, [ "ls" ], TrustTheCertificate: false);

            Assert.That(session.Succeeded, Is.False,                           session.ToString());
            Assert.That(session.Output,    Does.Contain("issuer is not trusted"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password - WinSCP is not let in.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var session = await Run(Alice, [ "ls" ], Password: "not-alices-password");

            Assert.That(session.Succeeded, Is.False,                              session.ToString());
            Assert.That(session.Output,    Does.Contain("rejected Basic challenge"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var session = await RunOk(Carol, "ls");

            Assert.That(session.Names, Does.Contain("shared"));
            Assert.That(session.Names, Does.Not.Contain("teams"), session.ToString());

        }

        #endregion

        #region 3. Upload and download, synchronize

        [Test(Description = "PLAN §4.4 L2 step 3: put of a small and a 20 MiB file and get back - the same SHA-256 here and over the API.")]
        public async Task Put_Get_SameBytes()
        {

            var name   = Unique("winscp-copy", "");
            var local  = Local(name);
            Directory.CreateDirectory(local);

            var big    = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);
            await File.WriteAllBytesAsync(Path.Combine(local, "big.bin"),   big);
            await File.WriteAllBytesAsync(Path.Combine(local, "small.txt"), Scenario.SmallText);

            await RunOk(Alice,
                        $"mkdir shared/{name}",
                        $"put {Quote(Path.Combine(local, "*"))} shared/{name}/",
                        $"get shared/{name}/big.bin {Quote(Path.Combine(local, "big-back.bin"))}");

            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(local, "big-back.bin"))), Is.EqualTo(SHA256.HashData(big)), "back here");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/big.bin"),   Is.EqualTo(big),               "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2: synchronize remote of a tree, then a file changed, one removed and one added here and synchronized again with -delete - the API sees exactly the local tree.")]
        public async Task Synchronize_ATree_AndItsChanges()
        {

            var name  = Unique("winscp-sync", "");
            var local = Local(name);

            Directory.CreateDirectory(Path.Combine(local, "a", "b", "c"));
            Directory.CreateDirectory(Path.Combine(local, "d"));
            for (var i = 1; i <= 6; i++)
            {
                await File.WriteAllTextAsync (Path.Combine(local, $"f{i}.txt"),           $"file {i}\n");
                await File.WriteAllBytesAsync(Path.Combine(local, "a", $"a{i}.bin"),      RandomNumberGenerator.GetBytes(i * 1000));
                await File.WriteAllTextAsync (Path.Combine(local, "a", "b", "c", $"c{i}.txt"), $"deep {i}\n");
            }

            await RunOk(Alice, $"mkdir shared/{name}", $"synchronize remote {Quote(local)} shared/{name}");

            await File.WriteAllTextAsync(Path.Combine(local, "f1.txt"), "changed, and longer than before\n");
            File.SetLastWriteTimeUtc    (Path.Combine(local, "f1.txt"), DateTime.UtcNow.AddMinutes(5));
            File.Delete                 (Path.Combine(local, "f2.txt"));
            await File.WriteAllTextAsync(Path.Combine(local, "d", "new.txt"), "new\n");

            await RunOk(Alice, $"synchronize remote -delete {Quote(local)} shared/{name}");

            Assert.That(await ApiNames(Alice, $"/shared/{name}"), Is.EquivalentTo(new[] { "a", "d", "f1.txt", "f3.txt", "f4.txt", "f5.txt", "f6.txt" }));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/f1.txt"),    Is.EqualTo(Encoding.UTF8.GetBytes("changed, and longer than before\n")));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/d/new.txt"), Is.EqualTo(Encoding.UTF8.GetBytes("new\n")));
            Assert.That(await ApiNames(Alice, $"/shared/{name}/a/b/c"),       Has.Count.EqualTo(6));

        }

        #endregion

        #region 4. rename and move, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: mv within a mount, to a new name and into a folder - server-side MOVEs; the API finds the file at its new place only.")]
        public async Task Rename_AndMove_WithinAMount()
        {

            var from = Unique("winscp-from");
            var to   = Unique("winscp-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            await RunOk(Alice, $"mv shared/{from} shared/{to}", $"mv shared/{to} shared/folder/");

            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "FINDINGS W-1: mv into another mount - what WinSCP's file panels do when a file is dragged from one remote folder to another. Mimir answers the MOVE 502, as RFC 4918 §9.9.4 has it; WinSCP reports it and does not copy and delete.")]
        [Category(TestCategories.KnownIssue)]
        public async Task Move_AcrossMounts_EndsAsCopyAndDelete()
        {

            var name = Unique("winscp-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await RunOk(Alice, $"mv shared/{name} home/{name}");

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText), "the file is in /home");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.Null,                        "and gone from /shared");

        }

        [Test(Description = "PLAN §4.4 L2 step 4: mv into another mount fails with Mimir's 502 - and nothing is lost: the file stays where it was, nothing is copied.")]
        public async Task Move_AcrossMounts_LosesNothing()
        {

            var name    = Unique("winscp-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Run(Alice, [ $"mv shared/{name} home/{name}" ]);

            Assert.That(session.Succeeded, Is.False,                   session.ToString());
            Assert.That(session.Output,    Does.Contain("502 Bad Gateway"), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 4: cp into another mount - a server-side COPY, which goes anywhere.")]
        public async Task Copy_AcrossMounts()
        {

            var name = Unique("winscp-copy-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await RunOk(Alice, $"cp shared/{name} home/{name}");

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: put and mkdir into /readonly fail with 403, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("winscp-readonly");
            await File.WriteAllBytesAsync(Local(name), Scenario.SmallText);

            var put   = await Run(Alice, [ $"put {Quote(Local(name))} readonly/{name}" ]);
            var mkdir = await Run(Alice, [ $"mkdir readonly/{name}-folder" ]);

            Assert.That(put.Succeeded,   Is.False,                  put.ToString());
            Assert.That(put.Output,      Does.Contain("403 Forbidden"), put.ToString());
            Assert.That(mkdir.Succeeded, Is.False,                  mkdir.ToString());
            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: rm of a file, of an empty folder and of a full one - all gone for the API. (rm, not rmdir: WinSCP 6.5.7's rmdir fails over WebDAV with an access violation of its own, before it sends anything.)")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("winscp-rm");
            var empty = Unique("winscp-empty", "");
            var full  = Unique("winscp-full", "");

            await ApiPut   (Alice, "/shared/" + file, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + empty);
            await ApiFolder(Alice, "/shared/" + full);
            await ApiFolder(Alice, $"/shared/{full}/a");
            await ApiPut   (Alice, $"/shared/{full}/a/inner.txt", Scenario.SmallText);

            await RunOk(Alice, $"rm shared/{file}", $"rm shared/{empty}", $"rm shared/{full}");

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 7. time of change

        [Test(Description = "FINDINGS W-3: put -preservetime keeps the local file's time of change. WinSCP sets it with a PROPPATCH of DAV:getlastmodified, which Mimir refuses (403) - RFC 4918 §15.7: it SHOULD be protected - and WinSCP lets the time go without a word.")]
        [Category(TestCategories.KnownIssue)]
        public async Task PreserveTime_KeepsTheTimeOfChange()
        {

            var name = Unique("winscp-mtime");
            var then = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

            await File.WriteAllBytesAsync(Local(name), Scenario.SmallText);
            File.SetLastWriteTimeUtc(Local(name), then.UtcDateTime);

            await RunOk(Alice, $"put -preservetime {Quote(Local(name))} shared/{name}");

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(then));

        }

        [Test(Description = "PLAN §4.4 L2 step 7: put -preservetime succeeds all the same - the upload is there, with the time it was uploaded.")]
        public async Task PreserveTime_TheUploadSucceedsAllTheSame()
        {

            var name  = Unique("winscp-mtime");
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);

            await File.WriteAllBytesAsync(Local(name), Scenario.SmallText);
            File.SetLastWriteTimeUtc(Local(name), new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc));

            await RunOk(Alice, $"put -preservetime {Quote(Local(name))} shared/{name}");

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.GreaterThan(start));

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII, with spaces, '+', '&' and '%' go up as they are and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("winscp-names", "");
            var local = Local(name);
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt" };

            Directory.CreateDirectory(local);
            foreach (var file in names)
                await File.WriteAllBytesAsync(Path.Combine(local, file), Encoding.UTF8.GetBytes(file));

            await RunOk(Alice, $"put {Quote(local)} shared/", $"get shared/{name} {Quote(local + "-back")}");

            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names.Select(file => file.Normalize(NormalizationForm.FormC))));
            Assert.That(Directory.GetFiles(local + "-back").Select(Path.GetFileName), Is.EquivalentTo(names));

            foreach (var file in names)
                Assert.That(await ApiContent(Alice, $"/shared/{name}/{file}"), Is.EqualTo(Encoding.UTF8.GetBytes(file)), file);

        }

        #endregion

        #region 9. locks

        [Test(Description = "PLAN §4.4 L2 step 9: WinSCP takes no locks, but meets them - a file bob locked over WebDAV is not overwritten by alice's put (423), and stays as it was.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            if (!Target.Features.HasFlag(TargetFeatures.WebDav2))
                Assert.Ignore($"Target '{Target.Name}' does not offer locks.");

            var name = Unique("winscp-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            await File.WriteAllTextAsync(Local(name), "alice's version, longer\n");

            var session = await Run(Alice, [ $"put {Quote(Local(name))} shared/{name}" ]);

            Assert.That(session.Succeeded, Is.False,               session.ToString());
            Assert.That(session.Output,    Does.Contain("423 Locked"), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - WinSCP says so, and does not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch   = Stopwatch.StartNew();
            var session = await Run(Alice, [ "ls unavailable" ]);

            Assert.That(session.Succeeded, Is.False,                            session.ToString());
            Assert.That(session.Output,    Does.Contain("503 Service Unavailable"), session.ToString());
            Assert.That(watch.Elapsed,     Is.LessThan(TimeSpan.FromSeconds(90)));

        }

        #endregion

    }

}
