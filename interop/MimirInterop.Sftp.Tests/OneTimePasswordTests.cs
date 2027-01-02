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

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// Mimir README, "SSH": one-time passwords at keyboard-interactive, with
    /// OpenSSH's own client and its SSH_ASKPASS - and that a login's password
    /// is taken over SSH never.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class OneTimePasswordTests(String TargetName) : SshSignInFixture(TargetName)
    {

        private String aliceSecret = "";

        /// <summary>Alice has a secret; the administrator's comes and goes, and bob has none.</summary>
        [OneTimeSetUp]
        public async Task GiveThemSecrets()
            => aliceSecret = await Target.Administration!.NewTotpSecret(Alice.Login);


        [Test(Description = "Mimir README, 'SSH': one-time passwords are 'asked for with keyboard-interactive (OpenSSH's ssh types them, or takes them from ... its SSH_ASKPASS)' - asked once, and alice has the same files as with her key.")]
        public async Task TheRightOne_SignsIn_AndHasTheSameFiles()
        {

            var oneTime = await Answering(Alice, NewAddress(), OneTimePassword.Of(aliceSecret));

            AssertSignedIn(oneTime, "with the current one-time password");
            Assert.That(oneTime.Asked, Has.Count.EqualTo(1), oneTime.ToString());

            var key = await WithKey(Alice, NewAddress());

            Assert.That(oneTime.Sftp.StdOut, Is.EqualTo(key.Sftp.StdOut), "'/' with a one-time password and with the key");

        }

        [TestCase(-30,  true,  TestName = "{m}(the one before counts)")]
        [TestCase( 30,  true,  TestName = "{m}(the one after counts)")]
        [TestCase(-120, false, TestName = "{m}(two minutes old)")]
        [TestCase( 120, false, TestName = "{m}(two minutes early)")]
        [Description("Mimir README, 'Signing in without a password': 'A token is good a slot before and after its own, for a minute and a half at most.'")]
        public async Task ASlotBeforeAndAfter_Counts_AndNoMore(Int32 SecondsLater, Boolean Good)
        {

            await OneTimePassword.SlotLasts(AtLeast: TimeSpan.FromSeconds(15));

            var run = await Answering(Alice, NewAddress(), OneTimePassword.Of(aliceSecret, TimeSpan.FromSeconds(SecondsLater)));

            if (Good)
                AssertSignedIn(run, $"{SecondsLater} s off");
            else
                AssertRefused (run, $"{SecondsLater} s off");

            Assert.That(run.Asked, Has.Count.EqualTo(1), run.ToString());

        }

        [Test(Description = "Mimir README, 'SSH': 'Passwords are taken over SSH never' - alice's password is no answer to the question for her one-time password, and bob, who has no secret, does not get in with his either.")]
        public async Task TheLoginsPassword_IsNoAnswer()
        {

            AssertRefused(await Answering(Alice, NewAddress(), Alice.Password), "alice, who has a secret");
            AssertRefused(await Answering(Bob,   NewAddress(), Bob.  Password), "bob, who has none");

            // It is her password: over HTTP it is taken.
            Assert.That(await ApiNames(Alice, "/"), Does.Contain("shared"));

        }

        [Test(Description = "A one-time password is its login's: alice's does not let the administrator in, nor bob.")]
        public async Task AnotherLoginsOneTimePassword_IsRefused()
        {

            await Target.Administration!.NewTotpSecret(Carol.Login);

            AssertRefused(await Answering(Carol, NewAddress(), OneTimePassword.Of(aliceSecret)), "carol, who has a secret of her own");
            AssertRefused(await Answering(Bob,   NewAddress(), OneTimePassword.Of(aliceSecret)), "bob, who has none");

        }

        [Test(Description = "RFC 4256 §3.1: a server SHOULD NOT answer a user name it does not take with a failure, but ask as it asks the others - so that nobody finds out which logins there are. What is asked of alice, who has a secret, is asked of bob, who has none, and of a name that is no login (FINDINGS S-5).")]
        [Category(TestCategories.KnownIssue)]
        public async Task WhatIsAsked_DoesNotTell_WhichLoginsThereAre()
        {

            var alice  = await SignIn(Alice.Login, NewAddress(), null, Wrong);
            var bob    = await SignIn(Bob.  Login, NewAddress(), null, Wrong);
            var nobody = await SignIn("nobody",    NewAddress(), null, Wrong);

            // ssh puts "(login@host)" before the question.
            static String Question(SignInRun Run) => String.Join(" | ", Run.Asked.Select(asked => asked[(asked.IndexOf(')') + 1)..].Trim()));

            Assert.That(alice.Asked, Has.Count.EqualTo(1), alice.ToString());

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Question(bob),    Is.EqualTo(Question(alice)), "bob, a login without a secret");
                Assert.That(Question(nobody), Is.EqualTo(Question(alice)), "a name that is no login");
            }

        }

        [Test(Description = "Mimir README, 'SSH': 'Taking the secret away ends what signed in with it, as for a key' - and a key's sessions end at once. A session signed in with the key goes on (FINDINGS S-6).")]
        [Category(TestCategories.KnownIssue)]
        public async Task TheSecretTakenAway_EndsItsSessions_AndNoOthers()
        {

            var secret = await Target.Administration!.NewTotpSecret(Admin.Login);

            using var askPass = new SshAskPass(OneTimePassword.Of(secret));

            await using var oneTime = await RawSftp.Connect(Target, Admin.Login, askPass, NewAddress());
            await using var key     = await RawSftp.Connect(Target, Admin.Login, From: NewAddress());

            Assert.That((await oneTime.Attributes("/shared")).Status, Is.EqualTo(SftpStatus.Ok));

            await Target.Administration!.RemoveTotpSecret(Admin.Login);

            using (Assert.EnterMultipleScope())
            {
                var ended = await oneTime.HasEnded(TimeSpan.FromSeconds(10));
                Assert.That(ended, Is.True, "the session signed in with a one-time password" + (ended ? "" : $"; asked for /shared after that: {(await oneTime.Attributes("/shared")).Status}"));
                Assert.That((await key.Attributes("/shared")).Status, Is.EqualTo(SftpStatus.Ok), "the session signed in with the key");
            }

        }

        [Test(Description = "The secret taken away, its one-time passwords sign nobody in any more; nor do those of the old one once there is a new one (MimirCLI: 'what signed in with that does not any more').")]
        public async Task AnOldSecret_SignsNobodyIn()
        {

            var old  = await Target.Administration!.NewTotpSecret(Admin.Login);
            AssertSignedIn(await Answering(Admin, NewAddress(), OneTimePassword.Of(old)),     "while it is the login's");

            var @new = await Target.Administration!.NewTotpSecret(Admin.Login);
            AssertRefused (await Answering(Admin, NewAddress(), OneTimePassword.Of(old)),     "the old one, once there is a new one");
            AssertSignedIn(await Answering(Admin, NewAddress(), OneTimePassword.Of(@new)),    "the new one");

            await Target.Administration!.RemoveTotpSecret(Admin.Login);
            AssertRefused (await Answering(Admin, NewAddress(), OneTimePassword.Of(@new)),    "the new one, taken away");

        }

        [Test(Description = "MimirCLI README: 'the command line takes @admins with a key only' - and 'It is for the logins of @admins, and only with a key' (FINDINGS S-7).")]
        [Category(TestCategories.KnownIssue)]
        public async Task TheCommandLine_IsNotForAOneTimePassword()
        {

            Require(TargetFeatures.SshCommandLine);

            var secret = await Target.Administration!.NewTotpSecret(Admin.Login);

            using var askPass = new SshAskPass(OneTimePassword.Of(secret));

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(OpenSsh.Ssh,
                                                                    [ .. OpenSsh.Arguments(Target.SshPort, Admin.Login, null, Target.KnownHostsFile, 1, NewAddress()), "-tt", "127.0.0.1" ],
                                                                    Input:       "quit\r",
                                                                    Timeout:     TimeSpan.FromMinutes(1),
                                                                    Environment: askPass.Environment);

            Assert.That(askPass.Asked,                  Has.Count.EqualTo(1), stderr);
            Assert.That(OpenSsh.WithoutEscapes(stdout), Does.Not.Contain("signed in as '"), $"exit {exitCode}\n{stderr}");

        }

        private static ScenarioLogin Admin => Scenario.Admin;

    }

}
