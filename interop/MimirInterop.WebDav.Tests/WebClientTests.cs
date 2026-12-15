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
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with Windows' own WebDAV client, the WebClient service (the "mini
    /// redirector" behind a network drive of the Explorer): /dav/ as
    /// \\host@SSL@port\dav, signed in with net use, and the steps of PLAN §4.4
    /// done with the file functions every Windows program uses.
    /// <para>
    /// WebClient sends HTTP Basic over HTTPS only, and over HTTPS only to a
    /// certificate Windows trusts: the targets take the localhost certificate
    /// of tools\trust-webclient-certificate.ps1, and these tests are skipped
    /// where it was not run - and on mimir-inproc, which speaks plain HTTP.
    /// alice signs in as localhost, the other logins as 127.0.0.1: WebClient
    /// keeps one login per server.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class WebClientTests(String TargetName)
    {

        private IMimirTarget      Target       = null!;
        private X509Certificate2? certificate;
        private String            Work         = "";
        private Boolean           connected;

        private static ScenarioLogin Alice  => Scenario.Alice;
        private static ScenarioLogin Bob    => Scenario.Bob;
        private static ScenarioLogin Carol  => Scenario.Carol;

        private const String ForAlice   = "localhost";
        private const String ForOthers  = "127.0.0.1";


        #region Start and stop

        [OneTimeSetUp]
        public async Task StartTheTarget()
        {

            if (!OperatingSystem.IsWindows())
                Assert.Ignore("The WebClient is a Windows service.");

            var (service, _) = await Run("sc.exe", "query", "WebClient");
            if (service != 0)
                Assert.Ignore("The WebClient service is not installed - on Windows Server it is the feature WebDAV-Redirector.");

            if (TargetName == MimirTargets.InProcess)
                Assert.Ignore("WebClient sends HTTP Basic over HTTPS only (BasicAuthLevel 1), and mimir-inproc speaks plain HTTP.");

            (certificate, var whyNot) = TestCertificates.WebClientCertificate();
            if (certificate is null)
                Assert.Ignore(whyNot ?? "No WebClient certificate.");

            Target = await MimirTargets.Start(TargetName, Certificate: certificate);
            Work   = Directory.CreateTempSubdirectory("mimir-webclient-").FullName;

            var (code, output) = await Connect(ForAlice, Alice.Login, Alice.Password);
            Assert.That(code, Is.Zero, $"net use as alice\n{output}");
            connected = true;

        }

        [OneTimeTearDown]
        public async Task StopTheTarget()
        {

            if (connected)
                await Disconnect(ForAlice);

            if (Work.Length > 0)
                try { Directory.Delete(Work, recursive: true); } catch (IOException) { }

            if (Target is not null)
                await Target.DisposeAsync();

            certificate?.Dispose();

        }

        #endregion

        #region net use, and the paths it opens

        private static async Task<(Int32 ExitCode, String Output)> Run(String Program, params String[] Arguments)
        {

            var start = new ProcessStartInfo(Program) {
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true,
                            RedirectStandardInput   = true,
                            UseShellExecute         = false
                        };

            foreach (var argument in Arguments)
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            process.StandardInput.Close();

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return (-1, $"{Program} did not end within 2 minutes\n{await stdout}{await stderr}");
            }

            return (process.ExitCode, await stdout + await stderr);

        }

        private Int32 Port
            => Target.HttpBase.Port;

        /// <summary>
        /// /dav/ of the target, as a UNC path through this host name.
        /// </summary>
        private String Dav(String Host = ForAlice)
            => $@"\\{Host}@SSL@{Port}\dav";

        /// <summary>
        /// A path below /dav/ as alice sees it.
        /// </summary>
        private String Unc(String VirtualPath)
            => Dav() + VirtualPath.Replace('/', '\\');

        private async Task<(Int32 ExitCode, String Output)> Connect(String Host, String Login, String Password)
        {
            var result = await Run("net.exe", "use", Dav(Host), Password, $"/user:{Login}", "/persistent:no");
            TestContext.Out.WriteLine($"net use {Dav(Host)} /user:{Login}: exit {result.ExitCode}\n{result.Output}");
            return result;
        }

        private Task Disconnect(String Host)
            => Run("net.exe", "use", Dav(Host), "/delete", "/y");

        /// <summary>
        /// The names in a folder of the share, as a program sees them.
        /// <para>
        /// The WebClient's redirector counts the terminating NUL into the
        /// length of every name it reports; .NET (Core) takes the length as
        /// it is, and so gets "home\0", and ".\0" and "..\0", which it then
        /// no longer knows to leave out. Against rclone's WebDAV server it is
        /// the same - not Mimir's doing. .NET Framework and cmd's dir read
        /// the names up to the NUL, and see them as they are.
        /// </para>
        /// </summary>
        private static Task<String[]> Names(String UncPath, Boolean OnlyDirectories = false, Boolean OnlyFiles = false)
            => Task.Run(() => (OnlyDirectories ? Directory.GetDirectories(UncPath) :
                               OnlyFiles       ? Directory.GetFiles      (UncPath) :
                                                 Directory.GetFileSystemEntries(UncPath)).
                                  Select(path => Path.GetFileName(path).TrimEnd('\0')).
                                  Where (name => name is not "." and not "..").
                                  ToArray());

        private String Local(String Name)
            => Path.Combine(Work, Name);

        private static String Unique(String Stem, String Extension = ".txt")
            => $"{Stem}-{Guid.NewGuid().ToString("N")[..10]}{Extension}";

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
            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, CultureInfo.InvariantCulture);
        }

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: net use signs alice in, and the share lists her home and exactly the mounts she may read - over TLS with a certificate Windows trusts.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var names    = await Names(Dav(), OnlyDirectories: true);

            var expected = Target.Scenario.Mounts.Where (mount => Scenario.MayRead(Alice, mount)).
                                                  Select(mount => mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]).
                                                  Append("home").
                                                  Distinct();

            Assert.That(names, Is.EquivalentTo(expected));

        }

        [Test(Description = "Over TLS the certificate is verified: a target with a certificate of its own, which Windows does not trust, is not signed in to.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            await using var other = await MimirTargets.Start(MimirTargets.InProcessTls);

            var path            = $@"\\{ForOthers}@SSL@{other.HttpBase.Port}\dav";
            var (code, output)  = await Run("net.exe", "use", path, Alice.Password, $"/user:{Alice.Login}", "/persistent:no");

            if (code == 0)
                await Run("net.exe", "use", path, "/delete", "/y");

            Assert.That(code, Is.Not.Zero, output);

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password - net use fails.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var (code, output) = await Connect(ForOthers, Alice.Login, "not-alices-password");

            if (code == 0)
                await Disconnect(ForOthers);

            Assert.That(code, Is.Not.Zero, output);

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var (code, output) = await Connect(ForOthers, Carol.Login, Carol.Password);
            Assert.That(code, Is.Zero, output);

            try
            {
                var names = await Names(Dav(ForOthers), OnlyDirectories: true);
                Assert.That(names, Does.Contain("shared"));
                Assert.That(names, Does.Not.Contain("teams"));
            }
            finally
            {
                await Disconnect(ForOthers);
            }

        }

        #endregion

        #region 3. Upload and download

        [Test(Description = "PLAN §4.4 L2 step 3: a small and a 20 MiB file copied onto the share and back - the same SHA-256 here and over the API.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name = Unique("webclient-copy", "");
            var big  = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);

            await File.WriteAllBytesAsync(Local("big.bin"),   big);
            await File.WriteAllBytesAsync(Local("small.txt"), Scenario.SmallText);

            await Task.Run(() => {
                Directory.CreateDirectory(Unc($"/shared/{name}"));
                File.Copy(Local("big.bin"),   Unc($"/shared/{name}/big.bin"));
                File.Copy(Local("small.txt"), Unc($"/shared/{name}/small.txt"));
            });

            Assert.That(await ApiContent(Alice, $"/shared/{name}/big.bin"),   Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"), Is.EqualTo(Scenario.SmallText));

            await Task.Run(() => File.Copy(Unc($"/shared/{name}/big.bin"), Local(name + "-back.bin")));

            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Local(name + "-back.bin"))), Is.EqualTo(SHA256.HashData(big)), "back here");

        }

        #endregion

        #region 4. rename and move, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: File.Move within a mount, to a new name and into a folder - server-side MOVEs; the API finds the file at its new place only.")]
        public async Task Rename_AndMove_WithinAMount()
        {

            var from = Unique("webclient-from");
            var to   = Unique("webclient-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            await Task.Run(() => {
                File.Move(Unc("/shared/" + from), Unc("/shared/" + to));
                File.Move(Unc("/shared/" + to),   Unc("/shared/folder/" + to));
            });

            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "FINDINGS W-1: File.Move into another mount. Mimir answers the MOVE 502, as RFC 4918 §9.9.4 has it, and the move should end as a copy and a delete - the redirector reports ERROR_GEN_FAILURE (\"A device attached to the system is not functioning\"), not ERROR_NOT_SAME_DEVICE, so MoveFileEx does not copy.")]
        [Category(TestCategories.KnownIssue)]
        public async Task Move_AcrossMounts_EndsAsCopyAndDelete()
        {

            var name = Unique("webclient-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await Task.Run(() => File.Move(Unc("/shared/" + name), Unc("/home/" + name)));

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText), "the file is in /home");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.Null,                        "and gone from /shared");

        }

        [Test(Description = "PLAN §4.4 L2 step 4: File.Move into another mount fails with Mimir's 502 - and nothing is lost: the file stays where it was, nothing is copied.")]
        public async Task Move_AcrossMounts_LosesNothing()
        {

            var name = Unique("webclient-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            Assert.That(() => File.Move(Unc("/shared/" + name), Unc("/home/" + name)), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 4: File.Copy into another mount.")]
        public async Task Copy_AcrossMounts()
        {

            var name = Unique("webclient-copy-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await Task.Run(() => File.Copy(Unc("/shared/" + name), Unc("/home/" + name)));

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: a file and a folder written into /readonly are refused, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("webclient-readonly");

            Assert.That(() => File.WriteAllBytes(Unc("/readonly/" + name), Scenario.SmallText),   Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            Assert.That(() => Directory.CreateDirectory(Unc($"/readonly/{name}-folder")),          Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: File.Delete, and Directory.Delete of an empty folder and of a full one - all gone for the API.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("webclient-rm");
            var empty = Unique("webclient-empty", "");
            var full  = Unique("webclient-full", "");

            await ApiPut   (Alice, "/shared/" + file, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + empty);
            await ApiFolder(Alice, "/shared/" + full);
            await ApiFolder(Alice, $"/shared/{full}/a");
            await ApiPut   (Alice, $"/shared/{full}/a/inner.txt", Scenario.SmallText);

            await Task.Run(() => {
                File.Delete     (Unc("/shared/" + file));
                Directory.Delete(Unc("/shared/" + empty));
                Directory.Delete(Unc("/shared/" + full), recursive: true);
            });

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 7. time of change

        [Test(Description = "PLAN §4.4 L2 step 7: WebClient sets a time of change with Windows' Win32LastModifiedTime - File.SetLastWriteTimeUtc, and File.Copy, which keeps the local file's time, reach the API.")]
        public async Task TheTimeOfChange_IsKept()
        {

            var set    = Unique("webclient-touch");
            var copied = Unique("webclient-copied");
            var then   = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            var other  = new DateTime(2011, 12, 13, 14, 15, 16, DateTimeKind.Utc);

            await ApiPut(Alice, "/shared/" + set, Scenario.SmallText);
            await File.WriteAllBytesAsync(Local(copied), Scenario.SmallText);
            File.SetLastWriteTimeUtc(Local(copied), other);

            await Task.Run(() => {
                File.SetLastWriteTimeUtc(Unc("/shared/" + set), then);
                File.Copy(Local(copied), Unc("/shared/" + copied));
            });

            Assert.That(await ApiModified(Alice, "/shared/" + set),    Is.EqualTo(new DateTimeOffset(then)),  "set");
            Assert.That(await ApiModified(Alice, "/shared/" + copied), Is.EqualTo(new DateTimeOffset(other)), "copied");

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII, with spaces, '+', '&' and '%' go up as they are and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("webclient-names", "");
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt" };

            Directory.CreateDirectory(Local(name));
            foreach (var file in names)
                await File.WriteAllBytesAsync(Path.Combine(Local(name), file), Encoding.UTF8.GetBytes(file));

            await Task.Run(() => {
                Directory.CreateDirectory(Unc("/shared/" + name));
                foreach (var file in names)
                    File.Copy(Path.Combine(Local(name), file), Unc($"/shared/{name}/{file}"));
            });

            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names.Select(file => file.Normalize(NormalizationForm.FormC))));

            var back = await Names(Unc("/shared/" + name), OnlyFiles: true);
            Assert.That(back, Is.EquivalentTo(names));

            foreach (var file in names)
                Assert.That(await Task.Run(() => File.ReadAllBytes(Unc($"/shared/{name}/{file}"))), Is.EqualTo(Encoding.UTF8.GetBytes(file)), file);

        }

        #endregion

        #region 9. locks

        [Test(Description = "PLAN §4.4 L2 step 9: a file opened for writing without sharing is locked on the server - while it is open, the API finds it locked (423); closed, it has what was written, and is free again.")]
        public async Task AnOpenFile_IsLocked()
        {

            var name = Unique("webclient-open");
            await ApiPut(Alice, "/shared/" + name, Encoding.UTF8.GetBytes("first\n"));

            await using (var open = new FileStream(Unc("/shared/" + name), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {

                open.Seek(0, SeekOrigin.End);
                await open.WriteAsync(Encoding.UTF8.GetBytes("second\n"));
                await open.FlushAsync();

                using var api = Api(Alice);
                using var put = await api.Put("/shared/" + name, Encoding.UTF8.GetBytes("the API's version\n"));
                Assert.That((Int32) put.StatusCode, Is.EqualTo(423), "the API meets the lock");

            }

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Encoding.UTF8.GetBytes("first\nsecond\n")));
            await ApiPut(Alice, "/shared/" + name, Encoding.UTF8.GetBytes("free again\n"));

        }

        [Test(Description = "PLAN §4.4 L2 step 9: a file bob locked over WebDAV is not overwritten by alice through the share - the write fails, the file stays as it was.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            var name = Unique("webclient-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            Assert.That(() => File.WriteAllText(Unc("/shared/" + name), "alice's version, longer\n"), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - writing, making a folder and reading in it fail, and do not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch = Stopwatch.StartNew();

            await Task.Run(() => {
                Assert.That(() => File.WriteAllBytes(Unc("/unavailable/" + Unique("webclient-unavailable")), Scenario.SmallText), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>(), "write");
                Assert.That(() => Directory.CreateDirectory(Unc("/unavailable/" + Unique("webclient-unavailable", ""))),       Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>(), "mkdir");
                Assert.That(() => File.ReadAllBytes(Unc("/unavailable/readme.txt")),                                           Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>(), "read");
            });

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(90)));

        }

        [Test(Description = "FINDINGS W-4: listed right after /dav/ - where Mimir names /unavailable as a folder like any other - /unavailable should still fail to list. The WebClient shows it as an empty folder instead, for the minute it keeps what it learnt of /dav/.")]
        [Category(TestCategories.KnownIssue)]
        public async Task Unavailable_ListedAfterItsParent_IsNotEmpty()
        {

            Assert.That(await Names(Dav()), Does.Contain("unavailable"));

            Assert.That(async () => await Names(Unc("/unavailable")), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

        }

        #endregion

    }

}
