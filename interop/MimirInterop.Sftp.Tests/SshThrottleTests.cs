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

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// The brake on guessing, over SSH (Mimir README, "The HTTP API"; MimirCLI
    /// README, "What the server does by itself"): wrong one-time passwords and
    /// wrong passwords over HTTP are counted together, per address; five cost
    /// nothing, then the address waits, and SSH turns it away until then.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed partial class SshThrottleTests(String TargetName) : SshSignInFixture(TargetName)
    {

        private String secret = "";

        [OneTimeSetUp]
        public async Task GiveAliceASecret()
            => secret = await Target.Administration!.NewTotpSecret(Alice.Login);

        /// <summary>
        /// GET session over HTTP from that address, with that password: the status,
        /// and how long to wait where it is 429.
        /// </summary>
        private async Task<(Int32 Status, Int32 RetryAfter)> OverHttp(String From, String Password)
        {

            var answer = await RawHttp.Exchange(Target,
                                                RawHttp.Head(Target, "GET", "/" + MimirApi.List("/"),
                                                             "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Alice.Login}:{Password}")),
                                                             "Connection: close"),
                                                From: IPAddress.Parse(From));

            return (answer.StatusCode, Int32.Parse(answer.Header("Retry-After") ?? "0", CultureInfo.InvariantCulture));

        }


        [Test(Description = "Mimir README: 'the same brake counts wrong one-time passwords over SSH, and an address that has to wait gets no SSH connection until then' - five over SSH, and the sixth secret, over HTTP, is the last one before a wait of 2 s; while it waits, neither the right one-time password nor the key gets in, nor the right password over HTTP. Another address is not kept waiting, and the wait ends.")]
        [Category(TestCategories.Slow)]
        public async Task GuessesOverSshAndHttp_AreCountedTogether_AndTurnTheAddressAway()
        {

            var from = NewAddress();

            // In one connection, so that the wait after the fifth does not come between them.
            var guesses = await Answering(Alice, from, Wrong, Wrong, Wrong, Wrong, Wrong);
            AssertRefused(guesses, "five wrong ones");
            Assert.That(guesses.Asked, Has.Count.EqualTo(5), guesses.ToString());

            // Each further one doubles the wait: 2, 4, 8, 16 s after the sixth to
            // the ninth. Were those over SSH not counted, the sixth would cost nothing.
            for (var wait = 2; wait <= 16; wait *= 2)
            {

                await Task.Delay(TimeSpan.FromMilliseconds(wait * 500 + 300));

                Assert.That((await OverHttp(from, "wrong-password")).Status, Is.EqualTo(401), $"a guess after the wait, before one of {wait} s");

                var blocked = await OverHttp(from, Alice.Password);

                Assert.That(blocked.Status,     Is.EqualTo(429), $"the right password, {wait} s to wait");
                Assert.That(blocked.RetryAfter, Is.InRange(1, wait));

                if (wait > 2)
                    Assert.That(blocked.RetryAfter, Is.GreaterThan(wait / 2), "the wait doubles");

            }

            var since   = Stopwatch.StartNew();
            var oneTime = await Answering(Alice, from, OneTimePassword.Of(secret));
            var key     = await WithKey  (Alice, from);

            if (since.Elapsed > TimeSpan.FromSeconds(13))
                Assert.Inconclusive($"The address waits 16 s, and this machine took {since.Elapsed.TotalSeconds:0} s for two connections.");

            AssertRefused(oneTime, "the right one-time password, while the address waits");
            AssertRefused(key,     "the key, while the address waits");
            Assert.That(oneTime.Asked, Is.Empty, "no connection, so no question");

            AssertSignedIn(await Answering(Alice, NewAddress(), OneTimePassword.Of(secret)), "from another address");

            await Task.Delay(TimeSpan.FromSeconds(16.5) - TimeSpan.FromTicks(Math.Min(since.Elapsed.Ticks, TimeSpan.FromSeconds(16).Ticks)));

            AssertSignedIn(await Answering(Alice, from, OneTimePassword.Of(secret)), "once it has waited");

        }

        [Test(Description = "MimirCLI README: 'after them the address waits 1 second for its next attempt, then 2, 4 and so on' - also within connections that are open already: three of them at once have no eighteen guesses (FINDINGS S-8).")]
        [Category(TestCategories.KnownIssue)]
        public async Task TheBrake_HoldsInConnectionsThatAreOpen()
        {

            var from  = NewAddress();
            var since = Stopwatch.StartNew();

            var runs  = await Task.WhenAll(Enumerable.Range(1, 3).Select(_ => Answering(Alice, from, Wrong, Wrong, Wrong, Wrong, Wrong, Wrong)));

            since.Stop();

            // Five, and one more after each wait: 1 + 2 + 4 + ... s.
            var allowed = 5 + (Int32) Math.Floor(Math.Log2(since.Elapsed.TotalSeconds + 1)) + 1;
            var made    = runs.Sum(run => run.Asked.Count);

            Assert.That(made, Is.LessThanOrEqualTo(allowed), $"{made} guesses in {since.Elapsed.TotalSeconds:0.0} s, each of them answered");

        }

        [Test(Description = "MimirCLI README: 'A key that an SSH client merely tries is no warning: a client tries every key it has' - six that are not taken, and five wrong passwords still cost nothing.")]
        public async Task KeysThatAreNotTaken_CountForNothing()
        {

            var from = NewAddress();

            for (var i = 0; i < 6; i++)
                AssertRefused(await WithKey(Alice, from, Target.UnknownKeyFile), "a key nobody has");

            for (var i = 1; i <= 5; i++)
                Assert.That((await OverHttp(from, "wrong-password")).Status, Is.EqualTo(401), $"wrong password #{i}");

        }

        // The first line of the filter in MimirCLI's README, with fail2ban's <ADDR> as it stands for an IPv4 address.
        [GeneratedRegex(@"^\S+ \[WRN\] (?:Sign-in(?: over SSH| with an SSH key| with a passkey)?|HTTP Basic|A one-time password) as '.*' from (?<address>[0-9.]+) failed: [^']*$")]
        private static partial Regex Fail2Ban();

        [Test(Description = "MimirCLI README, 'fail2ban': 'Every one the server counts is a warning that names the address it came from' - one line for each wrong one-time password, which the README's filter finds; none for a key that is not taken.")]
        public async Task EachGuess_IsAWarning_ThatFail2BanFinds()
        {

            Require(TargetFeatures.Program);

            var guessing = NewAddress();
            var trying   = NewAddress();

            await Answering(Alice, guessing, Wrong, Wrong, Wrong);
            await WithKey  (Alice, trying,   Target.UnknownKeyFile);

            String[] Found(String Address) => [ .. Target.Output.Where(line => Fail2Ban().Match(line) is { Success: true } match && match.Groups["address"].Value == Address) ];

            for (var i = 0; i < 50 && Found(guessing).Length < 3; i++)
                await Task.Delay(100);

            Assert.That(Found(guessing), Has.Length.EqualTo(3), String.Join('\n', Target.Output.TakeLast(20)));
            Assert.That(Found(trying),   Is.Empty);

        }

    }

}
