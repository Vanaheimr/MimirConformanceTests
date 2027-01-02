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
    /// What the tests of signing in over SSH have in common: OpenSSH's sftp,
    /// with a key or with somebody to answer when it is asked, from a loopback
    /// address of the test's own - wrong one-time passwords are counted per
    /// address, and the tests must not count for each other.
    /// </summary>
    public abstract class SshSignInFixture(String TargetName) : SftpClientFixture(TargetName)
    {

        private static Int32 lastAddress;

        /// <summary>A loopback address nobody has come from yet.</summary>
        protected static String NewAddress()
        {
            var number = Interlocked.Increment(ref lastAddress);
            return $"127.0.{1 + number / 250}.{1 + number % 250}";
        }

        /// <summary>How a sign-in went, and what was asked along the way.</summary>
        protected sealed record SignInRun(Run Sftp, IReadOnlyList<String> Asked)
        {
            public override String ToString()
                => $"{Sftp}\n--- asked ---\n{String.Join("\n", Asked)}";
        }

        /// <summary>
        /// Sign in and list "/": with the key, or - where there is none - with these
        /// answers at keyboard-interactive, as many attempts as there are answers.
        /// </summary>
        protected async Task<SignInRun> SignIn(String Login, String From, String? KeyFile, params String[] Answers)
        {

            using var askPass = new SshAskPass(Answers);

            var batch = Local($"batch-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(batch, "ls -1 /\n");

            var arguments = OpenSsh.TransferArguments(Target.SshPort, Login, KeyFile, Target.KnownHostsFile, KeyFile is null ? Answers.Length : 0, From);

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(OpenSsh.Sftp, [ .. arguments, "-b", batch, "127.0.0.1" ],
                                                                    Timeout:     TimeSpan.FromMinutes(1),
                                                                    Environment: askPass.Environment);

            var run = new SignInRun(new Run("sftp", exitCode, stdout.Replace("\r", ""), stderr.Replace("\r", "")), askPass.Asked);

            TestContext.Out.WriteLine($"--- {Login} from {From} ---\n{run}");

            return run;

        }

        protected Task<SignInRun> Answering(ScenarioLogin Login, String From, params String[] Answers)
            => SignIn(Login.Login, From, null, Answers);

        protected Task<SignInRun> WithKey(ScenarioLogin Login, String From, String? KeyFile = null)
            => SignIn(Login.Login, From, KeyFile ?? Target.KeyFileOf(Login.Login));

        protected static void AssertSignedIn(SignInRun Run, String What)
        {
            Assert.That(Run.Sftp.Succeeded, Is.True,                 $"{What}\n{Run}");
            Assert.That(Run.Sftp.StdOut,    Does.Contain("shared"),  $"{What}\n{Run}");
        }

        protected static void AssertRefused(SignInRun Run, String What)
        {
            Assert.That(Run.Sftp.Succeeded, Is.False,                   $"{What}\n{Run}");
            Assert.That(Run.Sftp.StdOut,    Does.Not.Contain("shared"), $"{What}\n{Run}");
        }

        /// <summary>Twelve characters of the right kind that are no one-time password of anybody.</summary>
        protected const String Wrong = "AAAAAAAAAAAA";

    }

}
