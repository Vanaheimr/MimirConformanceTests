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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.Cli.Tests
{

    /// <summary>
    /// Mimir phase 5: what is taken away counts at once, for sessions over SSH
    /// that are already open - a removed key, a login taken out of @admins, a
    /// removed login. A new password deliberately does not end a session that
    /// signed in with a key. Each test changes the world, so each gets a
    /// target of its own; the changes are made at the command line over SSH,
    /// as an administrator makes them.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSsh))]
    public sealed class SshRevocationTests(String TargetName)
    {

        private MimirCliTarget Target = null!;

        /// <summary>
        /// How long to wait for what has to happen: waiting ends when it has,
        /// so the time only counts on a machine under load. "At once" is what
        /// the tests tell from "at the next sign-in", not a number of seconds.
        /// </summary>
        private static readonly TimeSpan Soon = MimirCliTarget.Patience;

        private const String SignedIn  = "signed in as 'admin'";
        private const String Ended     = "This session was ended";

        [SetUp]
        public async Task StartTarget()
            => Target = (MimirCliTarget) await MimirTargets.Start(TargetName);

        [TearDown]
        public async Task StopTarget()
        {
            if (Target is not null)
                await Target.DisposeAsync();
        }


        /// <summary>
        /// The administrator's command line, open with the second key ("the laptop").
        /// </summary>
        private async Task<SshTerminalSession> OpenLaptopSession()
        {

            var session = SshTerminalSession.Open([ .. OpenSsh.Arguments(Target.SshPort, Scenario.Admin.Login, Target.SecondKeyFileOf(Scenario.Admin.Login), Target.KnownHostsFile),
                                                    "127.0.0.1" ]);

            Assert.That(await session.WaitForAsync(SignedIn, Soon), Is.True, "the session is open:\n" + session.Screen);

            return session;

        }

        private async Task<String> FingerprintOf(String KeyFile)
        {
            // "256 SHA256:... comment (ED25519)"
            var (_, stdout, _) = await OpenSsh.RunAsync(OpenSsh.SshKeygen, [ "-l", "-f", KeyFile + ".pub" ]);
            return stdout.Split(' ')[1];
        }

        /// <summary>
        /// Try to sign in to the command line with the key: 'quit' if it greets,
        /// and what ssh ended with and the terminal showed - stderr included.
        /// </summary>
        private async Task<(Int32? ExitCode, String Screen)> SignInWith(String KeyFile)
        {

            await using var session = SshTerminalSession.Open([ .. OpenSsh.Arguments(Target.SshPort, Scenario.Admin.Login, KeyFile, Target.KnownHostsFile),
                                                                "127.0.0.1" ]);

            // Returns early when ssh ends without the greeting - a refusal.
            if (await session.WaitForAsync(SignedIn, Soon))
                await session.SendAsync("quit\r");

            Assert.That(await session.WaitForExitAsync(Soon), Is.True, "ssh ended:\n" + session.Screen);

            return (session.ExitCode, session.Screen);

        }


        [Test(Description = "MimirCLI 'user keys <login> remove <fingerprint>': 'a session over SSH it signed in with that key is ended' - at once, and the key lets nobody in again; the login's other key still does.")]
        public async Task RemovedKey_EndsTheSessionItSignedInWith()
        {

            await using var laptop = await OpenLaptopSession();

            var fingerprint = await FingerprintOf(Target.SecondKeyFileOf(Scenario.Admin.Login)!);
            var answer      = await Target.CommandLineAsync($"user keys {Scenario.Admin.Login} remove {fingerprint}");

            Assert.That(answer,                                 Does.Contain($"Took {fingerprint}"));
            Assert.That(await laptop.WaitForAsync(Ended, Soon), Is.True, laptop.Screen);
            Assert.That(await laptop.WaitForExitAsync(Soon),    Is.True, "the laptop's ssh ended:\n" + laptop.Screen);

            var (exitCode, screen) = await SignInWith(Target.SecondKeyFileOf(Scenario.Admin.Login)!);
            Assert.That(exitCode, Is.EqualTo(255),             "the removed key is refused:\n" + screen);
            Assert.That(screen,   Does.Not.Contain(SignedIn));

            Assert.That(await Target.CommandLineAsync("who"), Does.Contain(SignedIn), "the other key still signs in");

        }

        [Test(Description = "Mimir phase 5: a login taken out of @admins loses its command line at once - the open session ends, and the key that is still accepted leads to no command line.")]
        public async Task LeavingAdmins_EndsTheCommandLine()
        {

            await using var laptop = await OpenLaptopSession();

            // The session that types this is ended as well - by the same change.
            await Target.CommandLineAsync($"user groups {Scenario.Admin.Login} family");

            Assert.That(await laptop.WaitForAsync(Ended, Soon), Is.True, laptop.Screen);
            Assert.That(await laptop.WaitForExitAsync(Soon),    Is.True, "the laptop's ssh ended:\n" + laptop.Screen);

            var (exitCode, screen) = await SignInWith(Target.KeyFileOf(Scenario.Admin.Login)!);
            Assert.That(screen,   Does.Not.Contain(SignedIn));
            Assert.That(exitCode, Is.Not.Zero, screen);

        }

        [Test(Description = "MimirCLI 'user remove': the login is 'signed out everywhere' - its open session over SSH ends at once, and its keys are gone with it.")]
        public async Task RemovedLogin_EndsTheSession_AndItsKeys()
        {

            await using var laptop = await OpenLaptopSession();

            await Target.CommandLineAsync($"user remove {Scenario.Admin.Login}");

            Assert.That(await laptop.WaitForAsync(Ended, Soon), Is.True, laptop.Screen);
            Assert.That(await laptop.WaitForExitAsync(Soon),    Is.True, "the laptop's ssh ended:\n" + laptop.Screen);

            var (exitCode, screen) = await SignInWith(Target.KeyFileOf(Scenario.Admin.Login)!);
            Assert.That(exitCode, Is.EqualTo(255), "refused:\n" + screen);
            Assert.That(screen,   Does.Not.Contain(SignedIn));

            Assert.That(File.Exists(Path.Combine(Target.ConfigDirectory, "ssh", "authorized", Scenario.Admin.Login)) &&
                        File.ReadAllText(Path.Combine(Target.ConfigDirectory, "ssh", "authorized", Scenario.Admin.Login)).Trim().Length > 0,
                        Is.False, "no key of the removed login is left in config/ssh/authorized");

        }

        [Test(Description = "MimirCLI 'user passwd': 'Every browser it was signed in with is signed out; sessions over SSH, signed in with a key, go on.'")]
        public async Task NewPassword_LeavesTheKeySessionRunning()
        {

            await using var laptop = await OpenLaptopSession();

            Assert.That(await Target.CommandLineAsync($"user passwd {Scenario.Admin.Login} \"admin-has-a-new-one\""),
                        Does.Contain("sessions over SSH, signed in with a key, go on"));

            Assert.That(await laptop.WaitForAsync(Ended, TimeSpan.FromSeconds(2)), Is.False, laptop.Screen);
            Assert.That(laptop.ExitCode,                                           Is.Null,  "still running");

            await laptop.SendAsync("quit\r");

            Assert.That(await laptop.WaitForExitAsync(Soon), Is.True, laptop.Screen);
            Assert.That(laptop.ExitCode,                     Is.Zero, laptop.Screen);

        }

        [Test(Description = "MimirCLI 'who': the sessions over SSH, with the key each signed in with.")]
        public async Task Who_ListsTheSessionsOverSsh_WithTheirKeys()
        {

            await using var laptop = await OpenLaptopSession();

            var screen = await Target.CommandLineAsync("who");

            Assert.That(screen, Does.Contain("2 session(s) over SSH"));
            Assert.That(screen, Does.Contain(await FingerprintOf(Target.SecondKeyFileOf(Scenario.Admin.Login)!)));
            Assert.That(screen, Does.Contain(await FingerprintOf(Target.KeyFileOf      (Scenario.Admin.Login)!)));

        }

        [Test(Description = "MimirCLI 'sessions end <login>': signs the login out of its browsers - the cookie of a browser session counts no more, at once.")]
        public async Task SessionsEnd_SignsTheBrowserOut()
        {

            var cookies = new CookieContainer();
            using var browser = Target.CreateClient(cookies);

            using (var signIn = await browser.PostJson(MimirApi.Session, new { login = Scenario.Bob.Login, password = Scenario.Bob.Password }))
                Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using (var before = await browser.GetAsync(MimirApi.List("/")))
                Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(await Target.CommandLineAsync($"sessions end {Scenario.Bob.Login}"),
                        Does.Contain($"'{Scenario.Bob.Login}' is signed out of 1 browser(s)"));

            using var after = await browser.GetAsync(MimirApi.List("/"));
            Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        }

    }

}
