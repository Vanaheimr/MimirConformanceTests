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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.Cli.Tests
{

    /// <summary>
    /// The MimirCLI program itself: a start from a prepared configuration
    /// folder (MimirCLI/config/README.md), what its banner says, and how it
    /// stops.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Programs))]
    public sealed class ProgramTests(String TargetName)
    {

        private MimirCliTarget Target = null!;

        [OneTimeSetUp]
        public async Task StartTarget()
            => Target = (MimirCliTarget) await MimirTargets.Start(TargetName);

        [OneTimeTearDown]
        public async Task StopTarget()
        {
            if (Target is not null)
                await Target.DisposeAsync();
        }

        private String Said
            => String.Join("\n", Target.Output);


        [Test(Description = "MimirCLI/config/README.md: 'A server that is to start without anybody at its console ... finds its logins prepared, and makes up none.'")]
        public void PreparedLogins_NoneIsMadeUp()
        {
            Assert.That(Said, Does.Not.Contain("There was no login"));
            Assert.That(Said, Does.Not.Contain("the login 'admin' (group"), "the first start generated no login");
            Assert.That(Said, Does.Not.Contain("for every login to read and write, in"), "nor its default mount: mounts.json was there");
            Assert.That(Said, Does.Contain($"{Scenario.Standard.Logins.Count} in {Path.Combine(Target.ConfigDirectory, "users.json")}"));
        }

        [Test(Description = "MimirCLI -h: '--certificate <file.pfx>: the server's certificate and key as PKCS#12, instead of the self-signed one generated into the configuration folder on the first start' - none is generated, and the one given is served (every HTTPS test pins it).")]
        public async Task GivenCertificate_IsServed_NoneIsGenerated()
        {

            Assert.That(File.Exists(Path.Combine(Target.ConfigDirectory, "server.pfx")), Is.False, "no certificate of its own was made");
            Assert.That(Said, Does.Not.Contain("TLS certificate for"), "the first start lists no certificate among what it generated");

            using var client   = Target.CreateClient();
            using var response = await client.GetAsync(MimirApi.Status);

            Assert.That((Int32) response.StatusCode, Is.EqualTo(200), "the pinned certificate is the one served");

        }

        [Test(Description = "MimirCLI/config/README.md: 'a directory that is not there is no reason to refuse a start ... Logins still see the mount, and are told it is unavailable; the banner says so too.'")]
        public void MissingMountDirectory_IsSaid_NotRefused()
        {
            Assert.That(Target.Output.Any(line => line.Contains("/unavailable") && line.Contains("NOT THERE")), Is.True, Said);
            Assert.That(Said, Does.Contain("The mount /unavailable has no directory"));
        }

        [Test(Description = "MimirCLI: every mount of mounts.json is in the banner, with who may do what.")]
        public void EveryMount_IsInTheBanner()
        {
            foreach (var mount in Scenario.Standard.Mounts)
                Assert.That(Target.Output.Any(line => line.Contains(mount.Path + " -> ")), Is.True, mount.Path + "\n" + Said);
        }

        [Test(Description = "MimirCLI: the banner names the logins of @admins that have a key for the command line over SSH.")]
        public void Banner_NamesTheAdminsWithAKey()
        {
            Assert.That(Said, Does.Contain("with a key: " + Scenario.Admin.Login));
        }

        [Test(Description = "MimirCLI README: 'Without a terminal to type at, the commands come from the input, one per line' - started with its input a pipe, it says so, and runs.")]
        public void WithoutATerminal_ItRuns()
        {
            Assert.That(Said,             Does.Contain("No terminal here: the commands are read from the input, one per line"));
            Assert.That(Target.ExitCode,  Is.Null, "still running");
        }

        [Test(Description = "MimirCLI: SIGTERM - what systemd sends - stops it cleanly: it says so, and ends with 0. Its input is at its end from the start, as under systemd.")]
        public Task SigTerm_StopsItCleanly()

            // Not at once: FINDINGS.md C-1.
            => StopsCleanly(TimeSpan.FromSeconds(1), InputEnds: true);

        [Test(Description = "MimirCLI: SIGTERM stops it as cleanly while its input is a pipe that stays open and says nothing - started by a supervisor or a script that keeps the other end.")]
        [Category(TestCategories.KnownIssue)]   // FINDINGS.md C-2
        public Task SigTerm_WhileItsInputIsOpen_StopsItCleanly()
            => StopsCleanly(TimeSpan.FromSeconds(1), InputEnds: false);

        [Test(Description = "MimirCLI: a SIGTERM right after 'Press Ctrl+C to stop' - the line that says it is up and can be stopped - stops it as cleanly as a later one.")]
        [Category(TestCategories.KnownIssue)]   // FINDINGS.md C-1
        public Task SigTerm_AtTheReadyLine_StopsItCleanly()

            // The input at its end, so that C-2 has no part in it.
            => StopsCleanly(TimeSpan.Zero, InputEnds: true);

        private async Task StopsCleanly(TimeSpan After, Boolean InputEnds)
        {

            if (OperatingSystem.IsWindows())
                Assert.Ignore("Windows has no SIGTERM to send a process without a console of its own.");

            await using var own = await MimirCliTarget.Start(TargetName, Scenario.Standard, InputEnds: InputEnds);

            await Task.Delay(After);

            Assert.That(await own.StopAsync(TimeSpan.FromSeconds(30)), Is.True,  "it ended on its own");
            Assert.That(own.ExitCode,                                  Is.Zero);
            Assert.That(String.Join("\n", own.Output),                 Does.Contain("Shutdown requested"));

        }

    }

}
